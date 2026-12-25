global using System.IO;

namespace PisaDeck;

public record Card(int DbfId, string Id, int? Cost, string Name);
public static class Cards
{
    static readonly Dictionary<int, Card> Numbers = [];
    static readonly Dictionary<string, Card> Ids = [];

    static Cards()
    {
        using var reader = new StreamReader(typeof(Cards).Assembly.GetManifestResourceStream("PisaDeck.cards.tsv")!);
        while (reader.ReadLine() is { } line)
        {
            var a = line.Split('\t');
            var card = new Card(int.Parse(a[0]), a[1], int.TryParse(a[2], out var n) ? n : null, a[3]);
            Numbers[card.DbfId] = Ids[card.Id] = card;
        }
    }

    public static Card Get(string id, string name = "") => Ids.TryGetValue(id, out var c) ? c :
        new(0, id, null, name != "" ? name : id == "" ? "未公开" : id);
    public static Card Get(int dbf) => Numbers.TryGetValue(dbf, out var c) ? c :
        new(dbf, $"dbf:{dbf}", null, $"未知卡牌 #{dbf}");
}

public record Deck(string Name, Card[] Main, string Code = "", int Format = 0)
{
    // Deckstrings group main-deck cards by multiplicity. Sideboards follow the last group.
    public static Deck? Decode(string code, string name = "手动套牌")
    {
        if (code.Length > 8192) return null;
        try
        {
            var data = Convert.FromBase64String(code);
            int i = 0;
            int Read()
            {
                int value = 0;
                for (int shift = 0; shift <= 28 && i < data.Length; shift += 7)
                {
                    byte b = data[i++];
                    if (shift == 28 && b > 7) break;
                    value |= (b & 127) << shift;
                    if (b < 128) return value;
                }
                throw new FormatException();
            }
            if (Read() != 0 || Read() != 1) return null;
            int format = Read();
            int heroes = Read();
            if (heroes is < 1 or > 10) return null;
            for (int h = 0; h < heroes; h++) Read();
            List<Card> cards = [];
            for (int group = 1; group <= 3; group++)
            {
                int count = Read();
                if (count > 200) return null;
                for (int j = 0; j < count; j++)
                {
                    var card = Cards.Get(Read());
                    int copies = group == 3 ? Read() : group;
                    if (copies < 1 || copies > 200 - cards.Count) return null;
                    cards.AddRange(Enumerable.Repeat(card, copies));
                }
            }
            return cards.Count == 0 ? null : new(name, cards.ToArray(), code, format);
        }
        catch (FormatException) { return null; }
    }
}

public sealed class DeckLog
{
    readonly List<(TimeSpan Time, Deck? Deck)> entries = [];
    public static TimeSpan Time(string line) => TimeSpan.TryParse(line.Split(' ', 3).ElementAtOrDefault(1), out var t) ? t : default;

    public DeckLog(IEnumerable<string> lines)
    {
        bool waiting = false;
        string name = "";
        foreach (var line in lines)
        {
            var s = line.Split(' ', 3).Last().Trim();
            if (s.StartsWith("Finding Game With Deck"))
            {
                entries.Add((Time(line), null));
                name = "匹配套牌";
                waiting = true;
            }
            else if (waiting && s.StartsWith("### ")) name = s[4..];
            else if (waiting && !s.StartsWith('#') && s.Length > 0)
            {
                entries[^1] = (entries[^1].Time, Deck.Decode(s, name));
                waiting = false;
            }
        }
    }

    static TimeSpan Age(TimeSpan start, TimeSpan time)
    {
        var delay = start - time;
        return delay.TotalHours < -12 ? delay + TimeSpan.FromDays(1) : delay;
    }

    public Deck? At(TimeSpan start, TimeSpan? previous)
    {
        // Several queues can be cancelled. Match timestamps, not the ordinal game number.
        foreach (var entry in entries.AsEnumerable().Reverse())
        {
            var delay = Age(start, entry.Time);
            if (delay < TimeSpan.Zero || delay.TotalMinutes >= 60) continue;
            if (previous != null && delay >= Age(start, previous.Value)) return null;
            return entry.Deck;
        }
        return null;
    }
}
