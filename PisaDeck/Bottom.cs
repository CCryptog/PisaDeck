using System.Text.RegularExpressions;

namespace PisaDeck;

public sealed partial class Tracker
{
    // A nested trigger has its own effect, even when it fires during a swap.
    readonly Stack<string> blocks = new();
    static string BaseId(string id) => id.StartsWith("CORE_") ? id[5..] : id;

    void PushBlock(string s)
    {
        string id = "";
        if (s.StartsWith("BLOCK_START BlockType=POWER ") || s.StartsWith("BLOCK_START BlockType=TRIGGER ")
            || s.StartsWith("BLOCK_START BlockType=PLAY "))
        {
            var src = Source.Match(s);
            id = src.Groups["id"].Value;
            if (id == "" && int.TryParse(src.Groups["n"].Value, out var n) && entities.TryGetValue(n, out var source))
                id = source.Id;
        }
        blocks.Push(BaseId(id));
    }

    bool SentToBottom(Entity card)
    {
        if (!blocks.TryPeek(out var effect)) return false;
        return effect switch
        {
            "TSC_908" => card.Zone == "HAND" && card.Owner == local, // Sir Finley
            "TSC_933" or "TID_920" => card.Zone == "PLAY",
            // Effects that explicitly put generated cards on the bottom.
            "TSC_039" or "TSC_057" or "TSC_067" or "TSC_644" or "TSC_653" or "TSC_772" or
            "TSC_775" or "TSC_776" or "TSC_912" or "TSC_913" or "TSC_919" or "TSC_927" or
            "TSC_945" or "WW_041" or "WW_043" or "EDR_978" or "JAIL_399" or "TIME_730" => true,
            _ => false
        };
    }

    void Shuffle(string s)
    {
        var match = Regex.Match(s, @"\bPlayerID=(\d+)");
        if (int.TryParse(match.Groups[1].Value, out var owner) && owner > 0 && owner != local) return;
        choice = null;
        foreach (var e in entities.Values) e.Bottom = false;
    }

    sealed class BottomChoice(int id)
    {
        public readonly int Id = id;
        public bool Active, Resolving;
        public readonly Dictionary<int, Entity> Options = [];
    }
    BottomChoice? choice;

    static bool IsDredge(string id) => id is
        "NX2_018" or "TID_003" or "TID_099" or "TID_700" or "TID_703" or "TID_714" or
        "TSC_030" or "TSC_070" or "TSC_083" or "TSC_086" or "TSC_210" or "TSC_637" or
        "TSC_642" or "TSC_654" or "TSC_753" or "TSC_909" or "TSC_911" or "TSC_915" or
        "TSC_916" or "TSC_925" or "TSC_940" or "TSC_942";

    void ReadChoice(string line)
    {
        const string offered = "GameState.DebugPrintEntityChoices() - ";
        const string chosen = "GameState.DebugPrintEntitiesChosen() - ";
        int pos = line.IndexOf(offered, StringComparison.Ordinal);
        bool resolving = pos < 0;
        if (resolving) pos = line.IndexOf(chosen, StringComparison.Ordinal);
        if (pos < 0) return;
        string s = line[(pos + (resolving ? chosen : offered).Length)..].Trim();
        if (s.StartsWith("id="))
        {
            if (!int.TryParse(s.Split(' ')[0].AsSpan(3), out int id)) { choice = null; return; }
            if (!resolving)
                choice = s.Contains("ChoiceType=GENERAL") ? new(id) : null;
            else if (choice?.Id == id)
                choice.Resolving = s.Contains("EntitiesCount=1");
            else choice = null;
            return;
        }
        if (choice == null || choice.Resolving != resolving) return;
        bool source = s.StartsWith("Source=");
        if (!source && !s.StartsWith("Entities[")) return;
        var src = Source.Match("Entity=" + s[(s.IndexOf('=') + 1)..]);
        if (!int.TryParse(src.Groups["n"].Value, out int n)) return;
        if (resolving)
        {
            if (!choice.Active || source) return;
            // Each option is a temporary SETASIDE copy, not a new deck card.
            // Only commit after the matching response. A dredged card can stay in DECK on top.
            bool confirmed = choice.Options.TryGetValue(n, out var selected);
            foreach (var card in choice.Options.Values)
                if (card.Owner == local && card.Zone == "DECK") card.Bottom = confirmed && card != selected;
            choice = null;
            return;
        }

        entities.TryGetValue(n, out var item);
        int owner = int.TryParse(src.Groups["owner"].Value, out var who) ? who : item?.Owner ?? 0;
        if (owner != local) return;
        var idText = src.Groups["id"].Value;
        if (idText == "") idText = item?.Id ?? "";
        if (source)
        {
            // 波涛形塑 also puts the unchosen cards on the bottom.
            choice.Active = item?.Dredge == true || IsDredge(BaseId(idText)) || BaseId(idText) == "TIME_701";
            return;
        }
        if (!choice.Active || item == null || idText == "") return;
        int linked = item.Zone == "DECK" ? n : item.Linked > 0 ? item.Linked : item.CopiedFrom;
        if (!entities.TryGetValue(linked, out var original) || original.Owner != local || original.Zone != "DECK") return;
        if (original.Id == "") original.Reveal(idText, src.Groups["name"].Value);
        choice.Options[n] = original;
    }
}
