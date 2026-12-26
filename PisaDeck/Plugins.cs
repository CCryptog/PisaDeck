using PisaDeck.Plugin;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace PisaDeck;

public record Manifest(string Id, string Name, string Author, string Version, int ContractVersion,
    string Assembly, string EntryType);
public record Extension(string Folder, Manifest Info, string Fingerprint, string? Error = null)
{
    public static string Root => Path.Combine(Settings.Home,"Plugins");

    public static Extension Inspect(string path)
    {
        var info = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(path,"plugin.json")),JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("缺少清单");
        if (!Regex.IsMatch(info.Id ?? "",@"^[a-z0-9][a-z0-9_-]*(\.[a-z0-9_-]+)*$") ||
            !Version.TryParse(info.Version,out _) || info.ContractVersion is not (1 or 2) ||
            string.IsNullOrWhiteSpace(info.Name) || string.IsNullOrWhiteSpace(info.EntryType) ||
            !Regex.IsMatch(info.Assembly ?? "",@"^[\w.-]+\.dll$") || !File.Exists(Path.Combine(path,info.Assembly!)))
            throw new InvalidDataException("入口 DLL 缺失、清单无效或契约版本不兼容");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.EnumerateFiles(path).OrderBy(Path.GetFileName,StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetFileName(file)));
            using var input = File.OpenRead(file);
            hash.AppendData(SHA256.HashData(input));
        }
        return new(path,info,Convert.ToHexString(hash.GetHashAndReset()));
    }

    public static List<Extension> Scan()
    {
        Directory.CreateDirectory(Root);
        var all = new List<Extension>();
        foreach (var dir in Directory.GetDirectories(Root))
        {
            try { all.Add(Inspect(dir)); }
            catch(Exception e)
            {
                all.Add(new(dir,new("",Path.GetFileName(dir),"","",0,"",""),"",e.Message));
            }
        }
        return all.Select(x => x.Error==null && all.Count(y=>y.Info.Id==x.Info.Id)>1
            ? x with { Error="插件 ID 重复" } : x).ToList();
    }

    public static Extension Install(byte[] bytes,string digest)
    {
        if (!string.Equals("sha256:"+Convert.ToHexString(SHA256.HashData(bytes)),digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("插件包校验失败");
        return Unpack(bytes);
    }

    public static Extension InstallLocal(string path)
    {
        using var file=File.OpenRead(path);
        if(file.Length is <=0 or >16*1024*1024)throw new InvalidDataException("请选择不超过 16 MB 的插件 ZIP。");
        var data=new byte[file.Length];
        file.ReadExactly(data);
        return Unpack(data);
    }

    static Extension Unpack(byte[] bytes)
    {
        var tmp = Directory.CreateDirectory(Path.Combine(Settings.Home,"download-"+Guid.NewGuid().ToString("N")));
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            if (zip.Entries.Count>50 || zip.Entries.Sum(e=>e.Length)>32*1024*1024) throw new InvalidDataException("插件过大");
            foreach (var item in zip.Entries)
            {
                if (!Regex.IsMatch(item.FullName,@"^[\w.-]+\.(dll|json)$"))
                    throw new InvalidDataException("插件包仅接受根目录中的 DLL 和 JSON");
                item.ExtractToFile(Path.Combine(tmp.FullName,item.FullName));
            }
            var ext=Inspect(tmp.FullName);
            if (Scan().Any(x=>x.Info.Id==ext.Info.Id)) throw new IOException("插件已安装，请先移除旧版本");
            string dest=Path.Combine(Root,ext.Info.Id);
            Directory.Move(tmp.FullName,dest);
            return ext with { Folder=dest };
        }
        finally { if (tmp.Exists && Directory.Exists(tmp.FullName)) tmp.Delete(true); }
    }

    sealed class PluginContext(string path) : AssemblyLoadContext(isCollectible:true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name==typeof(IPlugin).Assembly.GetName().Name) return typeof(IPlugin).Assembly;
            var dll=Path.Combine(path,name.Name+".dll");
            return File.Exists(dll)?LoadFromAssemblyPath(dll):null;
        }
    }

    public IPlugin Load(bool debug=false)
    {
        if(Error!=null || Inspect(Folder).Fingerprint!=Fingerprint) throw new InvalidDataException("插件已改变，请重新确认");
        var context = new PluginContext(Folder);
        var asm=context.LoadFromAssemblyPath(Path.Combine(Folder,Info.Assembly));
        var type=asm.GetType(Info.EntryType,true)!;
        if(!typeof(IPlugin).IsAssignableFrom(type)) throw new InvalidDataException("入口需实现 IPlugin");
        var plugin=(IPlugin)Activator.CreateInstance(type)!;
        if((plugin is IMatchPlugin)!=(Info.ContractVersion==2))
            throw new InvalidDataException("契约版本与插件入口不符，对局统计插件需要契约 v2");
        var settings=Path.Combine(Settings.Home,debug?"DebugSettings":"PluginSettings",Info.Id);
        Directory.CreateDirectory(settings);
        plugin.Initialize(settings);
        return plugin;
    }

    public static string DebugRun(string path,int scenario)
    {
        var log = new List<string> { $"调试宿主 PID {Environment.ProcessId}" };
        try
        {
            var ext=Inspect(path);
            log.Add($"清单通过 · {ext.Info.Name} {ext.Info.Version}");
            var plugin=ext.Load(true);
            plugin.OnStart();
            log.Add("OnStart");
            var list=new List<Row> {new(Area.Deck,"EX1_144","暗影步",0,2)};
            MatchStats stats=new(0,0,0,Array.Empty<HandCard>());
            void Emit()
            {
                var timer=Stopwatch.StartNew();
                var marks=PluginRunner.Evaluate(plugin,list.AsReadOnly(),stats);
                log.Add(plugin is IMatchPlugin
                    ? $"OnMatch · {timer.Elapsed.TotalMilliseconds:F2} ms · 抽牌 {stats.Drawn} · 使用 {stats.Played} · 摧毁 {stats.Destroyed}"
                    : $"OnChanged · {timer.Elapsed.TotalMilliseconds:F2} ms · {string.Join(", ",list.Select(r=>r.Name+" ×"+r.Count))}");
                foreach(var m in marks) log.Add($"  {m.Area} {m.Id} → {m.Label}");
            }
            Emit();
            switch(scenario)
            {
                case 0: list[0]=list[0] with {Count=1};stats=stats with {Drawn=1};break;
                case 4:
                    log.Add("双方累计抽 12 张、使用 10 张、摧毁 3 张");
                    stats=stats with {Drawn=12,Played=10,Destroyed=3};
                    Emit();
                    log.Add("使用海中向导芬利爵士，换入 6 张");
                    stats=stats with {Played=11};
                    Emit();
                    log.Add("使用秘密通道，换入 4 张");
                    stats=stats with {Played=12};
                    Emit();
                    log.Add("换回原手牌后正常抽 1 张");
                    stats=stats with {Drawn=13};
                    break;
                case 1: list.Add(new(Area.Friendly,"EX1_144","暗影步",0,1)); Emit(); list[1]=list[1] with {Count=2};break;
                case 2: list.Add(new(Area.Opponent,"","未公开",null,1)); Emit();list[1]=new(Area.Opponent,"EX1_295","寒冰屏障",3,1);break;
                default: list.Clear();break;
            }
            Emit();
            plugin.OnEnd();
            plugin.Shutdown();
            log.Add("OnEnd · 调试结束");
        }
        catch(Exception ex){log.Add(ex.ToString());}
        return string.Join("\n",log);
    }
}

public sealed class PluginRunner
{
    public static Mark[] Evaluate(IPlugin plugin,IReadOnlyList<Row> rows,MatchStats stats) =>
        (plugin is IMatchPlugin match ? match.OnMatch(rows,stats) : plugin.OnChanged(rows))
            .Where(m=>m?.Label!=null && m.Id!=null).Take(100).ToArray();

    readonly Channel<Snapshot> input = Channel.CreateBounded<Snapshot>(new BoundedChannelOptions(1){FullMode=BoundedChannelFullMode.DropOldest});
    public void Send(Snapshot snapshot)=>input.Writer.TryWrite(snapshot);
    public void Close()=>input.Writer.TryComplete();

    public async Task Run(IEnumerable<Extension> enabled, Action<Snapshot,Mark[]> output, Action<string,string> error)
    {
        List<(string Key,IPlugin Plugin)> plugins=[];
        foreach(var ext in enabled)
        {
            try { plugins.Add((ext.Fingerprint,ext.Load())); }
            catch(Exception e){error(ext.Fingerprint,e.Message);}
        }
        string active="";
        bool hasPlugins=plugins.Count>0;
        await foreach(var state in input.Reader.ReadAllAsync())
        {
            List<Mark> marks=[];
            var rows=state.Cards.Select(s=>RowOf(s,Area.Deck))
                .Concat(state.Friendly.Select(s=>RowOf(s,Area.Friendly)))
                .Concat(state.Opponent.Select(s=>RowOf(s,Area.Opponent))).ToList().AsReadOnly();
            foreach(var pair in plugins.ToArray())
            {
                try
                {
                    if(active!=state.GameId)
                    {
                        if(active!="") pair.Plugin.OnEnd();
                        if(state.GameId!="") pair.Plugin.OnStart();
                    }
                    if(state.GameId!="") marks.AddRange(Evaluate(pair.Plugin,rows,state.Stats));
                }
                catch(Exception e){plugins.Remove(pair);error(pair.Key,e.Message);}
            }
            active=state.GameId;
            if(state.GameId!="" && hasPlugins) output(state,marks.ToArray());
        }
        foreach(var pair in plugins)
            try { if(active!="") pair.Plugin.OnEnd();pair.Plugin.Shutdown(); } catch(Exception e){error(pair.Key,e.Message);}
    }
    static Row RowOf(Slot s,Area area)=>new(area,s.Card.Id,s.Card.Name,s.Card.Cost,s.Count);
}
