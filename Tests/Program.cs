using PisaDeck;
using System.IO;
class Program
{
    static IEnumerable<string> Lines(string path)
    {
        using var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line) yield return line;
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--ui"]) { DesktopChecks.Run(); return; }
        if (args is ["--local-package",var zip]) { ReleaseChecks.LocalPackage(zip); return; }
        ReleaseChecks.Run().GetAwaiter().GetResult();
        Checks.Run();
        if (args.Length == 0) return;
        int games = 0, total = 0, unknown = 0, turns = 0, mismatch = 0, bottomTurns = 0, pending = 0;
        int costSamples = 0, aligned = 0;
        foreach (var p in Directory.GetFiles(args[0], "Power.log", SearchOption.AllDirectories).Order())
        {
            var d = Path.Combine(Path.GetDirectoryName(p)!, "Decks.log");
            var tracker = new Tracker(new DeckLog(File.Exists(d) ? Lines(d) : []));
            int plays = 0;
            void Report()
            {
                var s = tracker.State();
                if (s.Phase == "waiting") return;
                games++;
                total += plays;
                unknown += s.Unknown;
                Checks.Expect(s.Friendly.Concat(s.Opponent).Sum(x=>x.Count) == plays, "play count");
                Checks.Expect(s.LocalPlayer != null, "player identification");
                Checks.Expect(s.Remaining == s.Cards.Sum(x=>x.Count) + s.Unknown, "card count");
                var game = tracker.Match.Summary(MatchInfo.Session(new FileInfo(p)));
                Console.WriteLine($"{games} {game.Started} {game.Mode} {game.Mine} {game.Other} {game.Seat} {game.Result}");
                plays = 0;
            }
            Console.WriteLine(Path.GetFileName(Path.GetDirectoryName(p)));
            foreach (var line in Lines(p))
            {
                if (line.Contains("GameState.DebugPrintPower()"))
                {
                    if (line.Contains("TAG_CHANGE Entity=GameEntity tag=TURN "))
                    {
                        var current = tracker.State();
                        turns++;
                        if (current.Bottom.Length > 0) bottomTurns++;
                        foreach (var slot in current.Bottom)
                            Checks.Expect(current.Cards.Any(x=>x.Card.Id==slot.Card.Id && x.Count>=slot.Count), "bottom subset");
                        if (current.Note.Contains("不完全吻合"))
                        {
                            mismatch++;
                            Console.WriteLine($"Mismatch {tracker.Games} {line.Split(' ')[1]} Left={current.Remaining} Unknown={current.Unknown}");
                        }
                        Checks.Expect(current.Remaining == current.Cards.Sum(x=>x.Count) + current.Unknown, "mid-game deck size");
                    }
                    if (line.EndsWith("CREATE_GAME")) Report();
                    if (line.Contains("BlockType=PLAY ") && line.Split(" EffectCardId=")[0].Contains("zone=HAND ")) plays++;
                }
                tracker.Read(line);
                if(line.Contains("GameState.DebugPrintPower()") && line.Contains("cardId=GDB_142 ") &&
                    line.Contains(" tag=COST value=") && int.TryParse(line.Split("value=").Last(),out int cost))
                {
                    var stats=tracker.State().Stats;
                    if(!stats.Hand.Any(c=>c.Id=="GDB_142" && c.Cost==cost))continue;
                    costSamples++;
                    if(Math.Max(0,100-stats.Drawn-stats.Played-stats.Destroyed)==cost)aligned++;
                    else Console.WriteLine($"Hand cost {cost}, drawn {stats.Drawn}, played {stats.Played}, destroyed {stats.Destroyed}");
                }
            }
            if (tracker.State().Phase=="playing") pending++;
            Report();
        }
        Console.WriteLine($"Ceaseless base estimate matched {aligned}/{costSamples} reported hand costs");
        Console.WriteLine($"{games} games, {total} plays, {unknown} unknown, {turns} turn transitions, {mismatch} mismatches, {bottomTurns} turns with known bottom");
        var tmp = Directory.CreateTempSubdirectory("pisa-history-");
        try
        {
            var h = new History(Path.Combine(tmp.FullName,"test.db"));
            h.Import(args[0],default);
            h.Import(args[0],default);
            Checks.Expect(h.All().Length==games-pending,"import twice");
        }
        finally {tmp.Delete(true);}
    }
}
