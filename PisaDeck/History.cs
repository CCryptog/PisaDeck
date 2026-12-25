using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PisaDeck;

public record Game(string Id, DateTime Started, string Mode, string Mine, string Other,
    string Seat, string Result, string DeckName, string Code);

public sealed class MatchInfo
{
    public TimeSpan Start;
    public Deck? Deck;
    public int? Local;
    public bool Spectating;
    public bool IsPlayer => !Spectating && Local is 1 or 2;
    readonly Dictionary<string,int> players = [];
    readonly Dictionary<int,string> classes = [];
    readonly Dictionary<string,string> results = [];
    string first = "", format = "";
    int controller;
    bool hero;
    static readonly Regex player = new(@"Player EntityID=(\d+) PlayerID=(\d+)");
    static readonly Regex label = new(@"PlayerID=(\d+), PlayerName=(.+)");
    static readonly Regex change = new(@"^TAG_CHANGE Entity=(.+) tag=(FIRST_PLAYER|PLAYSTATE) value=(\w+)");

    public void Header(string line)
    {
        if (line.Contains("Begin Spectating") || line.Contains("Spectator=true")) Spectating = true;
        if (line.Contains("FormatType=")) format = line.Split("FormatType=").Last().Trim();
        if (line.Contains("GT_BATTLEGROUNDS") || line.Contains("GT_MERCENARIES")) Spectating = true;
        if (label.Match(line) is { Success:true } m && int.TryParse(m.Groups[1].Value, out var p))
        {
            var name = m.Groups[2].Value.Trim();
            if (!name.StartsWith("UNKNOWN")) players[name] = p;
        }
    }

    public void Detail(string s, bool initial)
    {
        if (s.Contains("tag=PLAYSTATE ") || s.Contains("tag=FIRST_PLAYER "))
        {
            var c = change.Match(s);
            if (!c.Success) return;
            var id = c.Groups[1].Value;
            if (c.Groups[2].Value == "FIRST_PLAYER") first = id;
            else results[id] = c.Groups[3].Value;
        }
        if (!initial) return;
        if (s.StartsWith("Player EntityID=") && player.Match(s) is { Success:true } m &&
            int.TryParse(m.Groups[2].Value, out var who)) players[m.Groups[1].Value] = who;
        if (s.StartsWith("FULL_ENTITY")) { hero = false; controller = 0; }
        if (s.StartsWith("tag=CONTROLLER value=")) int.TryParse(s.Split('=').Last(), out controller);
        if (s == "tag=CARDTYPE value=HERO") hero = true;
        if (hero && s.StartsWith("tag=CLASS value=") && controller > 0)
            classes.TryAdd(controller, s.Split('=').Last() switch {
                "WARRIOR"=>"战士","SHAMAN"=>"萨满祭司","ROGUE"=>"潜行者","PALADIN"=>"圣骑士",
                "HUNTER"=>"猎人","DRUID"=>"德鲁伊","WARLOCK"=>"术士","MAGE"=>"法师",
                "PRIEST"=>"牧师","DEMONHUNTER"=>"恶魔猎手","DEATHKNIGHT"=>"死亡骑士",_=>"未知"
            });
    }

    public Game Summary(DateTime session)
    {
        var started = session.Date + Start;
        if (started < session.AddHours(-12)) started = started.AddDays(1);
        var mode = format switch { "FT_STANDARD"=>"标准", "FT_WILD"=>"狂野","FT_TWIST"=>"幻变","FT_CLASSIC"=>"经典",
            _=> Deck?.Format switch {1=>"狂野",2=>"标准",3=>"经典",4=>"幻变",_=>"未知"} };
        int me = Local ?? 0;
        var seat = players.TryGetValue(first,out var f) ? me == f ? "先手" : "后手" : "未知";
        string result = "未知";
        foreach (var (id,state) in results)
        {
            if (!players.TryGetValue(id,out var p)) continue;
            bool mine = p == me;
            result = state switch { "WON"=> mine?"胜利":"失败","LOST" or "CONCEDED"=>mine?"失败":"胜利",
                "TIED"=>"平局",_=>result };
            if (mine && result != "未知") break;
        }
        return new(started.Ticks.ToString(CultureInfo.InvariantCulture), started, mode,
            classes.GetValueOrDefault(me,"未知"), classes.GetValueOrDefault(3-me,"未知"),
            seat,result,Deck?.Name ?? "未识别",Deck?.Code ?? "");
    }

    public static DateTime Session(FileInfo power) =>
        DateTime.TryParseExact(power.Directory?.Name,"'Hearthstone_'yyyy_MM_dd_HH_mm_ss",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var date) ? date : power.CreationTime;
}

public sealed class History
{
    readonly string connection;
    static History() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    public History(string path)
    {
        connection = new SqliteConnectionStringBuilder { DataSource=path, Pooling=false }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
          CREATE TABLE IF NOT EXISTS games (
            id TEXT PRIMARY KEY, started TEXT NOT NULL, mode TEXT, mine TEXT, other TEXT,
            seat TEXT, result TEXT, deck TEXT, code TEXT
          );
          """;
        cmd.ExecuteNonQuery();
    }

    SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        db.Open();
        return db;
    }

    public void Save(Game game)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO games VALUES ($id,$time,$mode,$me,$other,$seat,$result,$name,$code)
            ON CONFLICT(id) DO UPDATE SET
            result=CASE WHEN excluded.result='未知' THEN games.result ELSE excluded.result END,
            seat=CASE WHEN excluded.seat='未知' THEN games.seat ELSE excluded.seat END,
            deck=CASE WHEN games.code='' THEN excluded.deck ELSE games.deck END,
            code=CASE WHEN games.code='' THEN excluded.code ELSE games.code END;
            """;
        foreach (var (key,value) in new Dictionary<string,string> {
            ["$id"]=game.Id,["$time"]=game.Started.ToString("O"),["$mode"]=game.Mode,
            ["$me"]=game.Mine,["$other"]=game.Other,["$seat"]=game.Seat,["$result"]=game.Result,
            ["$name"]=game.DeckName,["$code"]=game.Code })
            cmd.Parameters.AddWithValue(key,value);
        cmd.ExecuteNonQuery();
    }

    public Game[] All()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT * FROM games ORDER BY started DESC";
        using var reader = cmd.ExecuteReader();
        var rows = new List<Game>();
        while (reader.Read()) rows.Add(new(reader.GetString(0),DateTime.Parse(reader.GetString(1),CultureInfo.InvariantCulture),
            reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5),
            reader.GetString(6),reader.GetString(7),reader.GetString(8)));
        return rows.ToArray();
    }

    public void Import(string root, CancellationToken token)
    {
        foreach (var dir in Directory.EnumerateDirectories(root,"Hearthstone_*").Prepend(root))
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(Path.Combine(dir,"Power.log"))) continue;
            var reader = new LogReader(new Settings(dir));
            reader.Recorded += Save;
            reader.Poll();
        }
    }
}
