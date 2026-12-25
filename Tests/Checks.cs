using PisaDeck;
using System.IO;
using System.Text;


static class Checks
{
    public static void Expect(bool value, string reason)
    {
        if (!value) throw new Exception(reason);
    }
    const string Prefix = "D 00:01:00.0010000 GameState.DebugPrintPower() - ";
    static string Power(params string[] data) => string.Concat(data.Select(s => Prefix+s+"\r\n"));
    static readonly string Opening = Power(
        "CREATE_GAME",
        "FULL_ENTITY - Creating ID=4 CardID=", "tag=ZONE value=DECK", "tag=CONTROLLER value=2",
        "FULL_ENTITY - Creating ID=5 CardID=", "tag=ZONE value=DECK", "tag=CONTROLLER value=2",
        "TAG_CHANGE Entity=1 tag=TURN value=1",
        "SHOW_ENTITY - Updating Entity=4 CardID=EX1_144", "tag=ZONE value=HAND");
    const string Play = "BLOCK_START BlockType=PLAY Entity=[entityName=暗影步 id=4 zone=HAND zonePos=2 cardId=EX1_144 player=2]";
    public static void Run()
    {
        var code = Convert.ToBase64String([0,1,1,1,7,0,1,237,2,0,0]);
        Expect(Deck.Decode(code)?.Main is [{ Id:"EX1_144" }, { Id:"EX1_144" }], "deckstring");
        Expect(Deck.Decode("???") == null && Deck.Decode("AAEB") == null, "invalid codes");
        var tracker = new Tracker(new DeckLog([]), Deck.Decode(code));
        void Read(string data) { foreach (var line in data.Split('\n')) tracker.Read(line); }
        Read(Opening);
        Expect(tracker.State() is { LocalPlayer:2, Remaining:1, Cards:[{ Count:1 }] }, "opening");
        Read(Power("HIDE_ENTITY - Entity=4 tag=ZONE value=DECK", "TAG_CHANGE Entity=4 tag=ZONE value=DECK"));
        Expect(tracker.State().Cards is [{ Count:2 }], "mulligan counted once");
        Read(Power("TAG_CHANGE Entity=4 tag=ZONE value=HAND", Play, "TAG_CHANGE Entity=4 tag=ZONE value=PLAY",
            Play.Replace("zone=HAND","zone=PLAY"), "CHANGE_ENTITY - Updating Entity=4 CardID=GAME_005", "tag=ZONE value=PLAY",
            "FULL_ENTITY - Creating ID=80 CardID=GAME_005","tag=ZONE value=DECK","tag=CONTROLLER value=2",
            "BLOCK_START BlockType=PLAY Entity=[entityName=UNKNOWN ENTITY [cardType=INVALID] id=20 zone=HAND zonePos=1 cardId= player=1]",
            "SHOW_ENTITY - Updating Entity=20 CardID=GAME_005", "tag=ZONE value=GRAVEYARD",
            "TAG_CHANGE Entity=GameEntity tag=STATE value=COMPLETE"));
        Read(Power(Play).Replace("GameState.", "PowerTaskList."));
        var s = tracker.State();
        Expect(s is { Phase:"complete", Remaining:2, Unknown:0, Friendly:[{Card.Id:"EX1_144"}],Opponent:[{Card.Id:"GAME_005"}] }, "transform, generation, duplicate, reveal");
        Read(Power("CREATE_GAME"));
        Expect(tracker.State() is { Friendly:[], LocalPlayer:null }, "reset");
        tracker = new Tracker(new DeckLog([]), new Deck("Coins", [Cards.Get("CFM_630"), Cards.Get("CFM_630")]), 2);
        Read(Opening.Split("SHOW_ENTITY")[0]);
        Read(Power("FULL_ENTITY - Creating ID=80 CardID=GAME_005","tag=ZONE value=HAND","tag=CONTROLLER value=2",
            "CHANGE_ENTITY - Updating Entity=80 CardID=JAIL_504t3","tag=ZONE value=HAND",
            "SHOW_ENTITY - Updating Entity=4 CardID=JAIL_504t3","tag=ZONE value=HAND"));
        Expect(tracker.State() is {Remaining:1, Unknown:0, Cards:[{Card.Id:"JAIL_504t3"}]}, "upgraded coins");
        tracker = new Tracker(new DeckLog([]));
        Read(Opening);
        Read(Power(Play,"TAG_CHANGE Entity=4 tag=ZONE value=PLAY","TAG_CHANGE Entity=4 tag=ZONE value=HAND",Play));
        Expect(tracker.State().Friendly is [{Count:2,Card.Id:"EX1_144"}], "play again after bounce");
        Read(Power("BLOCK_START BlockType=PLAY Entity=[entityName=UNKNOWN ENTITY [cardType=INVALID] id=25 zone=HAND zonePos=1 cardId= player=1]"));
        Expect(tracker.State().Opponent is [{Count:1,Card.Id:""}],"secret pending");
        Read(Power("SHOW_ENTITY - Updating Entity=25 CardID=EX1_295","tag=ZONE value=GRAVEYARD"));
        Expect(tracker.State().Opponent is [{Count:1,Card.Id:"EX1_295"}],"secret revealed once");
        var update = new Release("v0.10.0","",DateTime.UtcNow,false,false,[]);
        Expect(update.Newer && !update.Notify(new Settings(Skip:update.Tag)), "semantic version skip");
        Expect(!(update with {Prerelease=true}).Newer && !(update with {Draft=true}).Newer,"release filtering");
        const string zip = "PisaDeck.Plugin.CardHighlight.zip";
        const string path = "/releases/download/v1.0.0/" + zip;
        var plugin = new Asset(zip,"sha256:" + new string('0',64),1024,Release.PluginRepo+path);
        Expect(Release.IsCatalogAsset(plugin), "catalog package");
        Expect(!Release.IsCatalogAsset(plugin with { Url=Release.Repo+path }) &&
               !Release.IsCatalogAsset(plugin with { Digest=null }), "reject wrong repo or missing digest");
        Expect(new Settings().Consent=="unset" && new Settings().WithConsent(true).WithConsent(false).Consent=="local","privacy choices");
        var metadata=new MatchInfo { Local=2 };
        metadata.Header("GameState.DebugPrintGame() - PlayerID=2, PlayerName=Example");
        metadata.Header("GameState.DebugPrintGame() - FormatType=FT_STANDARD");
        metadata.Detail("Player EntityID=3 PlayerID=2",true);
        metadata.Detail("TAG_CHANGE Entity=3 tag=FIRST_PLAYER value=1",false);
        metadata.Detail("TAG_CHANGE Entity=Example tag=PLAYSTATE value=WON",false);
        Expect(metadata.Summary(DateTime.Today) is {Mode:"标准",Seat:"先手",Result:"胜利"},"result and seat");
        FileChecks(code);
        Console.WriteLine("All fixture checks passed");
    }

    static void FileChecks(string code)
    {
        var root = Directory.CreateTempSubdirectory("pisa-tests-");
        try
        {
            var watcher = new LogReader(new Settings(root.FullName));
            Expect(watcher.Poll()?.State == Snapshot.Empty, "no logs");
            var session = root.CreateSubdirectory("Hearthstone_session");
            var power = Path.Combine(session.FullName, "Power.log");
            File.WriteAllText(Path.Combine(session.FullName, "Decks.log"),
                $"I 23:59:01.0000000 Finding Game With Deck:\nI 23:59:01.0000000 ### Demo\nI 23:59:01.0000000 {code}\n");
            File.WriteAllText(power, Opening);
            var first = watcher.Poll()!.State;
            Expect(first is { Remaining:1, DeckName:"Demo", Unknown:0 }, "midnight match");
            using (var stream = new FileStream(power, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            {
                var bytes = Encoding.UTF8.GetBytes(Power(Play));
                int pos = Array.IndexOf(bytes,(byte)0xe6)+1;
                stream.Write(bytes,0,pos);
                stream.Flush();
                Expect(watcher.Poll()!.State.Friendly.Length == 0, "partial line");
                stream.Write(bytes,pos,bytes.Length-pos);
                stream.Flush();
                Expect(watcher.Poll()!.State is {Friendly.Length:1} next && next.GameId == first.GameId, "incremental append");
            }
            File.WriteAllText(power,Power("CREATE_GAME"));
            Expect(watcher.Poll()!.State.Friendly.Length == 0, "truncation");
            var newer = Path.Combine(root.CreateSubdirectory("Hearthstone_session2").FullName, "Power.log");
            File.WriteAllText(newer, Opening);
            File.SetLastWriteTimeUtc(newer,DateTime.UtcNow.AddSeconds(1));
            Expect(watcher.Poll()!.State is {Remaining:1,Unknown:1}, "rotation and missing deck");
        }
        finally { root.Delete(true); }
    }

}
