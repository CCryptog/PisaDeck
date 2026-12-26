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
        Expect(!(update with {Tag="v0.2.0"}).Newer, "ignore pre-reset release");
        if (Release.Current == "v0.1.0")
        {
            Expect(Install.CanReplace(new(0,2,0)) && Install.CanReplace(new(0,2,6)), "legacy migration");
            Expect(!Install.CanReplace(new(0,2,7)) && !Install.CanReplace(new(0,1,1)), "reject later versions");
            Expect((update with {Tag="v0.1.1"}).Newer, "updates after reset");
        }
        const string zip = "PisaDeck.Plugin.CeaselessCost.zip";
        const string path = "/releases/download/v1.1.0/" + zip;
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
        BottomChecks();
        CounterChecks();
        HistoryChecks();
        FileChecks(code);
        Console.WriteLine("All fixture checks passed");
    }

    static void CounterChecks()
    {
        var tracker=new Tracker(new DeckLog([]));
        void PowerLines(params string[] data) {foreach(var line in data)tracker.Read(Prefix+line);}
        foreach(var line in Opening.Split('\n'))tracker.Read(line);
        Expect(tracker.State().Stats.Drawn==0,"opening hand is not a draw");
        PowerLines("TAG_CHANGE Entity=Alice tag=NUM_CARDS_DRAWN_THIS_TURN value=1",
            "TAG_CHANGE Entity=Alice tag=NUM_CARDS_DRAWN_THIS_TURN value=1",
            "TAG_CHANGE Entity=Bob tag=NUM_CARDS_DRAWN_THIS_TURN value=2",
            "TAG_CHANGE Entity=Bob tag=NUM_CARDS_DRAWN_THIS_TURN value=0",
            "TAG_CHANGE Entity=Bob tag=NUM_CARDS_DRAWN_THIS_TURN value=1");
        tracker.Read("PowerTaskList.DebugPrintPower() - TAG_CHANGE Entity=Bob tag=NUM_CARDS_DRAWN_THIS_TURN value=2");
        Expect(tracker.State().Stats.Drawn==4,"both players, deltas, resets and duplicate feeds");
        foreach(var (id,number) in new[]{("TSC_908",1),("SCH_305",2)})
        {
            PowerLines($"BLOCK_START BlockType=PLAY Entity=[entityName=Effect id={60+number} zone=HAND zonePos=2 cardId={id} player=2]",
                $"TAG_CHANGE Entity=Alice tag=NUM_CARDS_PLAYED_THIS_TURN value={number}",
                $"BLOCK_START BlockType=POWER Entity={60+number}",
                "TAG_CHANGE Entity=4 tag=ZONE value=SETASIDE","TAG_CHANGE Entity=5 tag=ZONE value=HAND",
                "TAG_CHANGE Entity=5 tag=ZONE value=DECK","TAG_CHANGE Entity=4 tag=ZONE value=HAND",
                "BLOCK_END","BLOCK_END");
            Expect(tracker.State().Stats is {Drawn:4} stats && stats.Played==number,"swap only discounts the play");
        }
        PowerLines("TAG_CHANGE Entity=Alice tag=NUM_CARDS_DRAWN_THIS_TURN value=2",
            "TAG_CHANGE Entity=Bob tag=NUM_CARDS_PLAYED_THIS_TURN value=1",
            "TAG_CHANGE Entity=Alice tag=NUM_FRIENDLY_MINIONS_THAT_DIED_THIS_GAME value=2",
            "TAG_CHANGE Entity=Bob tag=NUM_FRIENDLY_MINIONS_THAT_DIED_THIS_GAME value=1");
        int n=100;
        foreach(string type in new[]{"MINION","SPELL","LOCATION","WEAPON"})
        {
            PowerLines($"FULL_ENTITY - Creating ID={n} CardID=TEST","tag=CARDTYPE value="+type,
                "tag=ZONE value=PLAY",$"TAG_CHANGE Entity={n} tag=ZONE value=GRAVEYARD",
                $"HIDE_ENTITY - Entity={n} tag=ZONE value=GRAVEYARD");
            n++;
        }
        Expect(tracker.State().Stats is {Drawn:5, Played:3, Destroyed:5},"normal draw after swaps and destruction");
        PowerLines("FULL_ENTITY - Creating ID=186 CardID=GDB_142","tag=CONTROLLER value=2","tag=ZONE value=SETASIDE",
            "TAG_CHANGE Entity=186 tag=ZONE value=HAND",
            "TAG_CHANGE Entity=[entityName=无界空宇 id=186 zone=SETASIDE zonePos=0 cardId=GDB_142 player=2] tag=COST value=23");
        Expect(tracker.State().Stats.Hand.Any(c=>c is {Id:"GDB_142",Cost:23}),"reported hand cost");
        PowerLines("TAG_CHANGE Entity=186 tag=ZONE value=DECK");
        Expect(!tracker.State().Stats.Hand.Any(c=>c.Id=="GDB_142"),"cost not carried back from hand");
        foreach(var line in Opening.Split('\n'))tracker.Read(line);
        Expect(tracker.State().Stats is {Drawn:0,Played:0,Destroyed:0},"new game counters");
    }

    static void HistoryChecks()
    {
        var root=Directory.CreateTempSubdirectory("pisa-history-");
        try
        {
            var path=Path.Combine(root.FullName,"test.db");
            var history=new History(path);
            using var db=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
            db.Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE name='opening_ranks'";
            Expect((long)cmd.ExecuteScalar()! == 0,"new database stores only game summaries");
            cmd.CommandText="""
                CREATE TABLE opening_ranks(id TEXT PRIMARY KEY, rank TEXT NOT NULL);
                INSERT INTO opening_ranks VALUES ('old','钻石 2');
                """;
            cmd.ExecuteNonQuery();
            history=new History(path);
            var game=new Game("old",DateTime.Today,"狂野","战士","法师","先手","胜利","测试","");
            history.Save(game);
            history.Save(game with {Id="new",Result="失败"});
            Expect(history.All().Length==2,"history compatible with older databases");
            cmd.CommandText="SELECT id || rank FROM opening_ranks";
            using var reader=cmd.ExecuteReader();
            Expect(reader.Read() && reader.GetString(0)=="old钻石 2" && !reader.Read(),"legacy ranks untouched");
        }
        finally {root.Delete(true);}
    }

    static void BottomChecks()
    {
        var tracker = new Tracker(new DeckLog([]), perspective:2);
        void Send(params string[] data) { foreach (var s in data) tracker.Read(Prefix+s); }
        void Create(int n,string card,string zone) => Send($"FULL_ENTITY - Creating ID={n} CardID={card}",
            "tag=CONTROLLER value=2","tag=ZONE value="+zone);
        string Ref(int n,string id,string zone="SETASIDE",int owner=2) =>
            $"[entityName=Card id={n} zone={zone} zonePos=0 cardId={id} player={owner}]";
        void Offer(string src,int owner=2)
        {
            void Show(string s) => tracker.Read("GameState.DebugPrintEntityChoices() -   "+s);
            Show("id=4 TaskList=148 ChoiceType=GENERAL CountMin=1 CountMax=1");
            Show("Source="+Ref(57,src,"PLAY",owner));
            for(int i=0;i<3;i++) Show($"Entities[{i}]="+Ref(103+i,i==0?"GAME_005":"EX1_144"));
        }
        void Choose(int n,int choice=4)
        {
            const string prefix="GameState.DebugPrintEntitiesChosen() - ";
            tracker.Read(prefix+$"id={choice} EntitiesCount=1");
            tracker.Read(prefix+"  Entities[0]="+Ref(n,n==103?"GAME_005":"EX1_144"));
        }

        Send("CREATE_GAME");
        for(int i=0;i<3;i++) Create(4+i,"","DECK");
        Send("TAG_CHANGE Entity=1 tag=TURN value=2");
        for(int i=0;i<3;i++)
        {
            Create(103+i,i==0?"GAME_005":"EX1_144","SETASIDE");
            var link=i==0?"COPIED_FROM_ENTITY_ID":"LINKED_ENTITY";
            Send($"TAG_CHANGE Entity={103+i} tag={link} value={4+i}");
        }
        Offer("TSC_916",1); Choose(103);
        Offer("OTHER"); Choose(103);
        Expect(tracker.State() is {Bottom:[],Unknown:3},"other discoveries and enemy choices");
        Offer("TSC_916"); Choose(103,5);
        Expect(tracker.State().Bottom.Length==0,"response must match");
        Offer("TSC_916"); Choose(103);
        Expect(tracker.State() is {Remaining:3,Unknown:0,Bottom:[{Card.Id:"EX1_144",Count:2}]},
            "two identical unchosen cards, chosen card still on top");
        Offer("TSC_654"); Choose(104);
        Expect(tracker.State().Bottom is [{Count:1},{Count:1}],"repeat dredge removes the selected copy");
        Send("TAG_CHANGE Entity=5 tag=ZONE value=HAND","SHUFFLE_DECK PlayerID=1");
        Expect(tracker.State().Bottom.Length==2,"other shuffle and draw of non-bottom copy");
        Send("SHOW_ENTITY - Updating Entity=6 CardID=EX1_144","tag=ZONE value=HAND");
        Expect(tracker.State().Bottom is [{Card.Id:"GAME_005"}],"bottom draw");
        Send("SHUFFLE_DECK PlayerID=2");
        Expect(tracker.State() is {Bottom:[],Remaining:1,Unknown:0},"shuffle keeps identity only");

        Create(71,"TSC_908","HAND");
        Create(72,"GAME_005","HAND");
        Send("BLOCK_START BlockType=PLAY Entity="+Ref(71,"TSC_908","HAND"),
            "TAG_CHANGE Entity=71 tag=ZONE value=PLAY","BLOCK_START BlockType=POWER Entity=71",
            "HIDE_ENTITY - Entity=5 tag=ZONE value=DECK","TAG_CHANGE Entity=5 tag=ZONE value=DECK",
            "BLOCK_START BlockType=TRIGGER Entity=90","TAG_CHANGE Entity=72 tag=ZONE value=DECK","BLOCK_END",
            "TAG_CHANGE Entity=6 tag=ZONE value=DECK","TAG_CHANGE Entity=4 tag=ZONE value=HAND",
            "BLOCK_END","BLOCK_END","TAG_CHANGE Entity=4 tag=ZONE value=DECK");
        Expect(tracker.State() is {Bottom:[{Count:2,Card.Id:"EX1_144"}],Friendly:[{Card.Id:"TSC_908"}],Remaining:4},
            "Finley hand swap only, ignore nested trigger, duplicates and later returns");
        Send("TAG_CHANGE Entity=5 tag=ZONE value=GRAVEYARD","TAG_CHANGE Entity=6 tag=CONTROLLER value=1");
        Expect(tracker.State().Bottom.Length==0,"destroyed or stolen");
        Send("BLOCK_START BlockType=POWER Entity="+Ref(91,"TSC_067","PLAY"));
        Create(92,"GAME_005","DECK");
        Send("BLOCK_END");
        Expect(tracker.State().Bottom is [{Card.Id:"GAME_005"}],"explicit bottom generation");
        Send("CREATE_GAME","TAG_CHANGE Entity=1 tag=TURN value=1");
        Expect(tracker.State().Bottom.Length==0,"reset bottom");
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
