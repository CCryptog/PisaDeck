using PisaDeck;
using System.IO;
class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--ui"]) { DesktopChecks.Run(); return; }
        Checks.Run();
        if (args.Length == 0) return;
        int games = 0, total = 0, unknown = 0, turns = 0, mismatch = 0;
        foreach (var p in Directory.GetFiles(args[0], "Power.log", SearchOption.AllDirectories).Order())
        {
            var d = Path.Combine(Path.GetDirectoryName(p)!, "Decks.log");
            var tracker = new Tracker(new DeckLog(File.Exists(d) ? File.ReadLines(d) : []));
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
            foreach (var line in File.ReadLines(p))
            {
                if (line.Contains("GameState.DebugPrintPower()"))
                {
                    if (line.Contains("TAG_CHANGE Entity=GameEntity tag=TURN "))
                    {
                        var current = tracker.State();
                        turns++;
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
            }
            Report();
        }
        Console.WriteLine($"{games} games, {total} plays, {unknown} unknown, {turns} turn transitions, {mismatch} mismatches");
        var tmp = Directory.CreateTempSubdirectory("pisa-history-");
        try
        {
            var h = new History(Path.Combine(tmp.FullName,"test.db"));
            h.Import(args[0],default);
            h.Import(args[0],default);
            Checks.Expect(h.All().Length==games,"import twice");
        }
        finally {tmp.Delete(true);}
    }
}
