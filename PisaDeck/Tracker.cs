using System.Text.RegularExpressions;
using PisaDeck.Plugin;

namespace PisaDeck;

public record Slot(Card Card, int Count);
public record Snapshot(string GameId, string Phase, int? LocalPlayer, string DeckName,
    int? Remaining, Slot[] Cards, int Unknown, string Note, Slot[] Friendly, Slot[] Opponent)
{
    public Slot[] Bottom { get; init; } = [];
    public MatchStats Stats { get; init; } = new(0,0,0,Array.Empty<HandCard>());
    public static readonly Snapshot Empty = new("", "waiting", null, "", null, [], 0, "", [], []);
}

public sealed partial class Tracker(DeckLog decks, Deck? manual = null, int? perspective = null)
{
    sealed class Entity
    {
        public int Owner, OriginalOwner;
        public int Linked, CopiedFrom;
        public bool Bottom, Dredge;
        public string Type = "";
        public int? Cost;
        public bool Destroyed;
        public string Zone = "", Id = "", Original = "", Name = "";
        public void SetOwner(int owner)
        {
            if (Owner != 0 && Owner != owner) Bottom = false;
            Owner = owner;
        }
        public void Reveal(string id, string name = "")
        {
            if (id.Length == 0) return;
            if (id != Id)
            {
                if (Id != "") { Dredge = false; Type = ""; Cost = null; }
                Name = "";
            }
            Id = id;
            if (name.Length > 0 && !name.StartsWith("UNKNOWN")) Name = name;
            if (OriginalOwner > 0 && Original == "") Original = id;
        }
    }

    public MatchInfo Match { get; private set; } = new();
    public event Action<MatchInfo>? Recorded;
    readonly Dictionary<int, Entity> entities = [];
    readonly Dictionary<(int Owner, Card Card), int> counts = [];
    readonly Dictionary<int, int> hiddenPlays = [];
    readonly Dictionary<(string Player,string Tag),int> counters = [];
    int drawn, played, destroyed;
    static readonly Regex Counter = new(@"^TAG_CHANGE Entity=(.+) tag=(NUM_CARDS_DRAWN_THIS_TURN|NUM_CARDS_PLAYED_THIS_TURN|NUM_FRIENDLY_MINIONS_THAT_DIED_THIS_GAME) value=(\d+)$", RegexOptions.Compiled);
    // Parse the source entity only. Targets may have separate IDs, zones and owners.
    static readonly Regex Source = new(@"Entity=(?:(?<n>\d+)\b|\[entityName=(?<name>.*?) id=(?<n>\d+) zone=(?<zone>\w+) zonePos=-?\d+ cardId=(?<id>\S*) player=(?<owner>\d+)\])", RegexOptions.Compiled);
    static readonly Regex Create = new(@"Creating ID=(\d+) CardID=(\S*)", RegexOptions.Compiled);
    static readonly Regex Tag = new(@"tag=(ZONE|CONTROLLER|TURN|STATE|DREDGE|LINKED_ENTITY|COPIED_FROM_ENTITY_ID|CARDTYPE|COST|TAG_LAST_KNOWN_COST_IN_HAND) value=(\w+)", RegexOptions.Compiled);
    Entity? current;
    int? local;
    bool opening;
    string gameId = "";
    string? upgradedCoin;
    static bool IsUpgradedCoin(string id) => id is "JAIL_504t" or "JAIL_504t2" or "JAIL_504t3";
    bool finished, initial;
    bool spectating;
    Deck? deck;
    TimeSpan started;
    TimeSpan? previous;
    public void UpdateDecks(DeckLog updated)
    {
        decks = updated;
        if (deck == null && gameId != "") deck = decks.At(started, previous);
    }
    public int Games { get; private set; }

    Entity Get(int n)
    {
        if (!entities.TryGetValue(n, out var e)) entities.Add(n, e = new());
        return e;
    }

    void LockInitialDeck()
    {
        if (!initial) return;
        initial = false;
        foreach (var e in entities.Values.Where(e => e.Zone == "DECK"))
        {
            e.OriginalOwner = e.Owner;
            e.Original = e.Id;
        }
    }

    void ReadCounter(System.Text.RegularExpressions.Match counter)
    {
        string player=counter.Groups[1].Value, key=counter.Groups[2].Value;
        if (!int.TryParse(counter.Groups[3].Value,out int value)) return;
        // Per-turn counters explicitly reset to zero. A swap can move many
        // cards from DECK to HAND without incrementing the draw counter.
        int previous=counters.GetValueOrDefault((player,key));
        counters[(player,key)]=value;
        int delta=Math.Max(0,value-previous);
        switch(key)
        {
            case "NUM_CARDS_DRAWN_THIS_TURN": drawn+=delta; break;
            case "NUM_CARDS_PLAYED_THIS_TURN": played+=delta; break;
            case "NUM_FRIENDLY_MINIONS_THAT_DIED_THIS_GAME": destroyed+=delta; break;
        }
    }

    void SetTag(Entity e, string key, string value)
    {
        if (key == "CARDTYPE") e.Type = value;
        if (key is "COST" or "TAG_LAST_KNOWN_COST_IN_HAND" && int.TryParse(value,out int cost)) e.Cost = cost;
        if (key == "CONTROLLER" && int.TryParse(value, out var owner)) e.SetOwner(owner);
        if (key == "LINKED_ENTITY") int.TryParse(value, out e.Linked);
        if (key == "COPIED_FROM_ENTITY_ID") int.TryParse(value, out e.CopiedFrom);
        if (key == "DREDGE") e.Dredge = value == "1";
        if (key != "ZONE") return;
        // Minions use the player counter above. Spells resolving into the
        // graveyard are plays, not extra destruction events.
        if (value == "PLAY") e.Destroyed=false;
        if (value == "GRAVEYARD" && e.Zone == "PLAY" && e.Type is "WEAPON" or "LOCATION" && !e.Destroyed)
        {
            destroyed++;
            e.Destroyed=true;
        }
        if (value != "HAND") e.Cost=null;
        // A visible opening draw from the player's own deck determines our side.
        if (value == "HAND" && e.Zone == "DECK" && e.Id.Length > 0 && e.Owner > 0 && opening)
            local ??= e.Owner;
        if (value != "DECK") e.Bottom = false;
        else if (e.Zone != "DECK") e.Bottom = SentToBottom(e);
        e.Zone = value;
    }

    public void Read(string line)
    {
        if(line.Contains("Begin Spectating") || line.Contains("Start Spectator")) spectating = true;
        if(line.Contains("End Spectator") || line.Contains("End Spectating")) spectating = false;
        if (line.Contains("GameState.DebugPrintGame()") || line.Contains("Spectator"))
            Match.Header(line);
        const string prefix = "GameState.DebugPrintPower() - ";
        int pos = line.IndexOf(prefix, StringComparison.Ordinal);
        if (pos < 0)
        {
            if (local != null && !finished && line.Contains("GameState.DebugPrintEntit"))
                ReadChoice(line);
            return;
        }
        string s = line[(pos + prefix.Length)..].Trim();
        if (s == "CREATE_GAME")
        {
            if (Games != 0 && !finished) Commit();
            Games++;
            gameId = Guid.NewGuid().ToString("N");
            previous = Games == 1 ? null : started;
            started = DeckLog.Time(line);
            deck = manual ?? decks.At(started, previous);
            Match = new() { Start = started, Deck = deck, Spectating = spectating };
            current = null;
            upgradedCoin = null;
            local = perspective;
            initial = true;
            opening = true;
            finished = false;
            entities.Clear();
            counts.Clear();
            hiddenPlays.Clear();
            counters.Clear();
            drawn=played=destroyed=0;
            blocks.Clear();
            choice = null;
            return;
        }
        if (gameId == "" || finished) return;
        Match.Detail(s, initial);
        if (s.StartsWith("tag="))
        {
            if (current != null && Tag.Match(s) is { Success: true } field)
                SetTag(current, field.Groups[1].Value, field.Groups[2].Value);
            return;
        }
        current = null;
        if (s.Contains(" tag=NUM_") && Counter.Match(s) is { Success:true } counter)
        {
            ReadCounter(counter);
            return;
        }
        if (s.StartsWith("BLOCK_START ")) PushBlock(s);
        if (s == "BLOCK_END") { blocks.TryPop(out _); return; }
        if (s.StartsWith("SHUFFLE_DECK ")) { Shuffle(s); return; }

        if (s.StartsWith("FULL_ENTITY - Creating"))
        {
            var m = Create.Match(s);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var created))
            {
                current = Get(created);
                current.Reveal(m.Groups[2].Value);
            }
            return;
        }

        bool change = s.StartsWith("TAG_CHANGE ") || s.StartsWith("HIDE_ENTITY ");
        bool play = s.StartsWith("BLOCK_START BlockType=PLAY ");
        bool show = s.StartsWith("SHOW_ENTITY ") || s.StartsWith("CHANGE_ENTITY ") || s.StartsWith("FULL_ENTITY ");
        if (!change && !play && !show) return;

        var tag = change ? Tag.Match(s) : System.Text.RegularExpressions.Match.Empty;
        if (change && !tag.Success) return;
        string key = tag.Groups[1].Value, value = tag.Groups[2].Value;
        if (change && (s.StartsWith("TAG_CHANGE Entity=GameEntity ") || s.StartsWith("TAG_CHANGE Entity=1 ")))
        {
            if (key == "TURN" && int.TryParse(value, out var t))
            {
                LockInitialDeck();
                opening = t <= 1;
            }
            if (key == "STATE" && value == "COMPLETE") { finished = true; Commit(); }
            return;
        }
        if (change && key is "TURN" or "STATE") return;
        var src = Source.Match(s);
        if (!src.Success || !int.TryParse(src.Groups["n"].Value, out int n)) return;
        if (initial && (play || key == "ZONE" && value == "HAND" || show && Get(n).Zone == "DECK"))
            LockInitialDeck();
        var e = Get(n);
        // Cost notifications may still describe the entity's previous zone.
        if (change && key is "COST" or "TAG_LAST_KNOWN_COST_IN_HAND" or "CARDTYPE")
        {
            SetTag(e,key,value);
            return;
        }
        if (int.TryParse(src.Groups["owner"].Value, out int owner)) e.SetOwner(owner);
        string zone = src.Groups["zone"].Value;
        if (zone.Length > 0)
        {
            if (zone != "DECK") e.Bottom = false;
            e.Zone = zone;
        }
        e.Reveal(src.Groups["id"].Value, src.Groups["name"].Value);

        if (show)
        {
            string oldId = e.Id;
            int index = s.LastIndexOf(" CardID=", StringComparison.Ordinal);
            if (index >= 0) e.Reveal(s[(index + 8)..].Split(' ')[0]);
            // Aya offers three coin variants. Only an observed replacement confirms
            // the selected variant. Do not treat the offered choices as upgrades.
            if (e.Owner == local && IsUpgradedCoin(e.Id) &&
                (oldId is "GAME_005" or "CFM_630" || e.OriginalOwner == local && e.Zone == "DECK"))
                upgradedCoin = e.Id;
            current = e;
        }
        else if (change) SetTag(e, key, value);
        else if (play && e.Zone == "HAND")
        {
            bool hidden = zone.Length > 0 && src.Groups["id"].Value == "";
            var card = hidden ? Cards.Get("") : Cards.Get(e.Id, e.Name);
            if (card.Id == "") hiddenPlays[n] = e.Owner;
            Count(e.Owner, card, 1);
        }

        // Opponent plays often arrive before SHOW_ENTITY. Keep revealed plays immutable
        // even if the same entity transforms or returns to hand later in the game.
        if (!play && (show || src.Groups["id"].Value != "") && e.Id != "" && hiddenPlays.Remove(n, out var who))
        {
            Count(who, Cards.Get(""), -1);
            Count(who, Cards.Get(e.Id, e.Name), 1);
        }
    }

    void Commit()
    {
        Match.Local = local;
        Match.Deck = deck;
        if (Match.IsPlayer) Recorded?.Invoke(Match);
    }

    void Count(int owner, Card card, int change)
    {
        var key = (owner, card);
        counts[key] = counts.GetValueOrDefault(key) + change;
    }

    Slot[] Used(bool mine)
    {
        return counts.Where(x => x.Value > 0 && x.Key.Owner > 0 && (x.Key.Owner == local) == mine)
            .GroupBy(x => x.Key.Card.Id.StartsWith("CORE_") ? x.Key.Card.Id[5..] : x.Key.Card.Id)
            .Select(g => new Slot(g.First().Key.Card, g.Sum(x => x.Value)))
            .OrderBy(x => x.Card.Cost ?? 999).ThenBy(x => x.Card.Name).ToArray();
    }

    public Snapshot State()
    {
        if (gameId == "") return Snapshot.Empty;
        Match.Local = local;
        Match.Deck = deck;
        if (Match.Spectating) return Snapshot.Empty;
        var phase = finished ? "complete" : "playing";
        if (local == null || initial) return new(gameId, phase, null, deck?.Name ?? "",
            null, [], 0, "等待识别我方起手，可在设置中指定玩家。", [], []);

        var mine = entities.Values.Where(e => e.Owner == local && e.Zone == "DECK").ToList();
        Card InDeck(Card c) => upgradedCoin != null && c.Id == "CFM_630" ? Cards.Get(upgradedCoin) : c;
        var known = mine.Where(e => e.Id != "").Select(e => InDeck(Cards.Get(e.Id, e.Name))).ToList();
        int concealed = mine.Count(e => e.Id == "" && e.OriginalOwner == local);
        string note = "";
        if (deck == null) note = "未找到匹配套牌，可在设置中粘贴套牌代码。";
        else
        {
            // Reserve every identified original exactly once, including mulligans
            // shuffled back. Generated cards never deduct from the starting list.
            var pool = deck.Main.ToList();
            bool matches = true;
            foreach (var e in entities.Values.Where(e => e.OriginalOwner == local && e.Original != ""))
            {
                int i = pool.FindIndex(c => c.Id == e.Original);
                // When first revealed after the upgrade, an original deck entity
                // already carries its new ID. It still consumes a Counterfeit Coin.
                if (i < 0 && IsUpgradedCoin(e.Original)) i = pool.FindIndex(c => c.Id == "CFM_630");
                if (i < 0)
                {
                    var card = Cards.Get(e.Original);
                    i = pool.FindIndex(c => c.Name == card.Name);
                }
                if (i < 0) matches = false;
                else pool.RemoveAt(i);
            }
            if (concealed > 0 && matches && pool.Count == concealed) known.AddRange(pool.Select(InDeck));
            else if (concealed > 0) note = "牌表与日志不完全吻合，仅列出已确认的牌。";
        }
        static Slot[] Slots(IEnumerable<Card> cards) => cards.GroupBy(c => c.Id).Select(g => new Slot(g.First(), g.Count()))
            .OrderBy(x => x.Card.Cost ?? 999).ThenBy(x => x.Card.Name).ToArray();
        int unknown = mine.Count - known.Count;
        if (unknown > 0 && note == "") note = "部分洗入的牌尚未公开。";
        return new(gameId, phase, local, deck?.Name ?? "", mine.Count, Slots(known), unknown, note, Used(true), Used(false))
        {
            Bottom = Slots(mine.Where(e => e.Bottom && e.Id != "").Select(e => InDeck(Cards.Get(e.Id, e.Name)))),
            Stats = new(drawn,played,destroyed,entities.Values
                .Where(e=>e.Owner==local && e.Zone=="HAND" && e.Id!="")
                .Select(e=>new HandCard(e.Id,e.Cost)).ToList().AsReadOnly())
        };
    }
}
