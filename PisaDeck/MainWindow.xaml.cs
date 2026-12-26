using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using Forms=System.Windows.Forms;

namespace PisaDeck;

public partial class MainWindow : Window
{
    Settings options;
    readonly History history=new(Path.Combine(Settings.Home,"history.db"));
    readonly Overlay[] overlays=[new(false),new(true)];
    readonly Forms.NotifyIcon tray=new();
    readonly PluginRunner runner=new();
    readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(25)};
    readonly ReleaseClient releases;
    readonly Dictionary<string,string> errors=[];
    readonly HashSet<string> loaded=[];
    List<Extension> plugins=[];
    CancellationTokenSource? active;
    Release? latest;
    Asset[] catalog=[];
    Snapshot current=Snapshot.Empty;
    string debugFolder="";
    bool inGame,restore,started,closed,checking;
    DateTime lastWrite, retryAfter;
    readonly System.Windows.Threading.DispatcherTimer heartbeat=new(){Interval=TimeSpan.FromSeconds(2)};

    public MainWindow(Settings settings)
    {
        options=settings;
        releases=new(http,Settings.Home);
        InitializeComponent();
        MinWidth=Math.Min(MinWidth,SystemParameters.WorkArea.Width);
        MinHeight=Math.Min(MinHeight,SystemParameters.WorkArea.Height);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        Loaded+=async (_,_)=>{
            try
            {
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Settings.Home,"Browser"));
                await Web.EnsureCoreWebView2Async(env);
                var core=Web.CoreWebView2;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.AreBrowserAcceleratorKeysEnabled=false;
                core.Settings.IsStatusBarEnabled=false;
                core.Settings.IsSwipeNavigationEnabled=false;
                core.Settings.AreHostObjectsAllowed=false;
                core.NewWindowRequested+=(_,e)=>e.Handled=true;
                bool initialNavigation=true;
                core.NavigationStarting+=(_,e)=>{
                    e.Cancel=!initialNavigation;
                    initialNavigation=false;
                };
                core.WebMessageReceived+=(_,e)=>{
                    var json=e.WebMessageAsJson;
                    if(e.Source=="about:blank")
                        Dispatcher.BeginInvoke(()=>Handle(json));
                };
                using var reader=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("PisaDeck.Desktop.html")!);
                using var logo=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("PisaDeck.Assets.PisaDeck.svg")!);
                Web.NavigateToString(reader.ReadToEnd().Replace("<!-- PisaDeck.svg -->",logo.ReadToEnd()));
            }
            catch(Exception e)
            {
                MessageBox.Show("无法加载管理主页。请检查 Microsoft Edge WebView2 Runtime。\n"+e.Message,"PisaDeck");
                Close();
            }
        };
        foreach(var overlay in overlays)
        {
            overlay.Moved+=()=>{
                options=options with {Left=overlays[0].Left,Top=overlays[0].Top,
                    OpponentLeft=overlays[1].Left,OpponentTop=overlays[1].Top};
                overlay.Place(options);
                Save();
            };
            overlay.Closing+=(_,e)=>{if(!closed){e.Cancel=true;overlay.Hide();}};
        }
        heartbeat.Tick+=(_,_)=>{
            if(inGame && !HasGame(lastWrite)) Display(Snapshot.Empty);
            if(!inGame && !checking && DateTime.UtcNow>=retryAfter && (options.NextCheck==null||options.NextCheck<=DateTime.UtcNow))
                _=Check(false);
        };
        Closed+=(_,_)=>{
            closed=true;
            active?.Cancel();
            heartbeat.Stop();
            runner.Close();
            http.Dispose();
            var icon=tray.Icon;
            tray.Dispose();
            icon?.Dispose();
            foreach(var overlay in overlays)overlay.Close();
            Web.Dispose();
        };
    }

    void Post(object message)
    {
        if(!closed) Web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message,JsonSerializerOptions.Web));
    }
    void Save()
    {
        try{options.Save();}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"无法保存设置");}
    }
    void Init()
    {
        Post(new {type="init",installed=options.Installed,version=Release.Current,consent=Consent(),
            folder=Install.DefaultFolder,logs=LogPaths.Resolve(options.Folder)??""});
        if(options.Installed&&!started) Start();
    }
    string Consent()=>options.Consent=="allowed-v1"?"allowed":options.Consent=="local"?"local":"unset";
    static void Open(string target)=>Process.Start(new ProcessStartInfo(target){UseShellExecute=true});

    async void Handle(string json)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var msg=doc.RootElement;
            string Get(string key)=>msg.GetProperty(key).GetString()??"";
            var action=Get("action");
            if(!options.Installed&&action is not ("ready" or "install" or "pickLogs" or "cancel"))return;
            switch(action)
            {
                case "ready":Init();if(started)RefreshHistory();break;
                case "cancel":if(!options.Installed)Close();break;
                case "pickLogs":
                    var pick=new Microsoft.Win32.OpenFolderDialog{Title="选择炉石传说或 Logs 目录"};
                    if(pick.ShowDialog(this)==true)Post(new {type="logs",path=LogPaths.Resolve(pick.FolderName)??pick.FolderName});
                    break;
                case "install" when !options.Installed:
                    string location=Install.IsSetup?Install.Copy(Get("folder"),msg.GetProperty("shortcut").GetBoolean()):"";
                    var saved=options.WithConsent(msg.GetProperty("yes").GetBoolean()) with {
                        Installed=true, Location=location,Folder=Get("logs")==""?options.Folder:Get("logs") };
                    saved.Save();
                    options=saved;
                    Init();
                    break;
                case "consent":
                    options=options.WithConsent(msg.GetProperty("yes").GetBoolean());Save();
                    Post(new{type="consent",value=Consent()});break;
                case "tray":Hide();break;
                case "copy":
                    if(Deck.Decode(Get("code"))!=null)Clipboard.SetText(Get("code"));break;
                case "settings":
                    var dialog=new Preferences(options){Owner=this};
                    if(dialog.ShowDialog()==true && dialog.Result!=options)
                    {
                        options=dialog.Result;Save();Watch();
                    }
                    break;
                case "check":await Check(true);break;
                case "sdkPage":Open(Release.SdkPage);break;
                case "pluginsPage":Open(Release.PluginRepo+"/releases/latest");break;
                case "updatesPage":Open(Release.Repo+"/releases/latest");break;
                case "releasePage":
                    Open(Release.Repo+"/releases/"+(latest?.Newer==true?"tag/"+Uri.EscapeDataString(latest.Tag):"latest"));break;
                case "skip" when latest!=null:
                    options=options with {Skip=latest.Tag};Save();break;
                case "later":
                    options=options with {NextCheck=DateTime.UtcNow.AddDays(1)};Save();break;
                case "scan":Scan();break;
                case "openPlugins":Open(Extension.Root);break;
                case "localPlugin":
                    var zip=new Microsoft.Win32.OpenFileDialog{Title="选择可信来源的插件 ZIP",Filter="PisaDeck 插件 (*.zip)|*.zip"};
                    if(zip.ShowDialog(this)!=true)break;
                    var imported=Extension.InstallLocal(zip.FileName);
                    if(options.Enabled?.Contains(imported.Fingerprint)==true)
                    {
                        options=options with {Enabled=options.Enabled.Where(x=>x!=imported.Fingerprint).ToArray()};
                        Save();
                    }
                    Scan();Post(new{type="downloaded"});break;
                case "toggle":Toggle(Get("fingerprint"));break;
                case "catalog":
                    try
                    {
                        var listing=await releases.Catalog();
                        catalog=listing?.Plugins.Where(Release.IsCatalogAsset).ToArray()??[];
                        Post(new{type="catalog",items=catalog.Select(x=>x.Name).ToArray(),text=catalog.Length==0?"当前发布没有可验证的插件附件。":""});
                    }
                    catch(Exception ex){Post(new{type="catalog",items=catalog.Select(x=>x.Name).ToArray(),
                        text=ex.Message+(catalog.Length>0?" 正在显示上次获取的列表。":" 可从本地 ZIP 安装。")});}
                    break;
                case "download":
                    try
                    {
                        var asset=catalog.FirstOrDefault(x=>x.Name==Get("name"))??throw new InvalidOperationException("请刷新插件目录。");
                        await releases.Download(asset);
                        Scan();Post(new{type="downloaded"});
                    }
                    catch(Exception ex){Post(new{type="catalog",items=catalog.Select(x=>x.Name).ToArray(),text=ex.Message});}
                    break;
                case "chooseDebug":
                    var choose=new Microsoft.Win32.OpenFolderDialog{Title="选择包含 plugin.json 的文件夹"};
                    if(choose.ShowDialog(this)==true)
                    {
                        var ext=Extension.Inspect(choose.FolderName);
                        debugFolder=ext.Folder;
                        DebugMessage("清单检查通过 · "+ext.Info.Name+" "+ext.Info.Version);
                    }
                    break;
                case "debug":await DebugPlugin(msg.GetProperty("scenario").GetInt32());break;
            }
        }
        catch(Exception ex)
        {
            if(!closed)MessageBox.Show(this,ex.Message,"PisaDeck");
        }
    }

    void DebugMessage(string text)=>Post(new{type="debug",name=Path.GetFileName(debugFolder),text});
    async Task DebugPlugin(int scenario)
    {
        if(debugFolder=="")throw new InvalidOperationException("请先选择已编译的插件目录。");
        if(!Trust(Extension.Inspect(debugFolder)))return;
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
        start.ArgumentList.Add("--plugin-debug");start.ArgumentList.Add(debugFolder);start.ArgumentList.Add(scenario.ToString());
        using var child=Process.Start(start)!;
        DebugMessage("正在调试 · PID "+child.Id);
        var text=child.StandardOutput.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(30000);
        try{await child.WaitForExitAsync(timeout.Token);DebugMessage(await text);}
        catch(OperationCanceledException){if(!child.HasExited)child.Kill();DebugMessage("调试超时，已结束独立宿主。");}
    }

    bool Trust(Extension plugin)=>MessageBox.Show(this,
        $"插件 {plugin.Info.Name}（{plugin.Info.Author}）将以当前用户权限运行，能够读写文件和访问网络。仅在信任来源时继续。\n{plugin.Folder}",
        "确认信任 DLL",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    void Toggle(string key)
    {
        var ext=plugins.Single(x=>x.Fingerprint==key&&x.Error==null);
        HashSet<string> enabled=new(options.Enabled??[]);
        if(!enabled.Remove(key))
        {
            if(!Trust(ext))return;
            enabled.Add(key);
        }
        options=options with {Enabled=enabled.ToArray()};
        Save();Scan();
    }
    void Scan()
    {
        plugins=Extension.Scan();
        Post(new{type="plugins",items=plugins.Select(p=>new{p.Info.Name,p.Info.Version,p.Info.Author,p.Fingerprint,
            invalid=p.Error!=null,error=p.Error??errors.GetValueOrDefault(p.Fingerprint),
            enabled=options.Enabled?.Contains(p.Fingerprint)==true,active=loaded.Contains(p.Fingerprint)})});
    }

    async Task Check(bool manual)
    {
        if(checking){Post(new{type="update",text="正在检查更新，请稍后重试。"});return;}
        checking=true;
        retryAfter=DateTime.UtcNow.AddHours(1);
        try
        {
            latest=await releases.Latest();
            options=options with {NextCheck=DateTime.UtcNow.AddDays(1)};
            Save();
            if(latest!=null && latest.Newer && (manual||latest.Notify(options)))
                Post(new{type="update",text="有新版本 "+latest.Tag,tag=latest.Tag,date=latest.Published.ToLocalTime().ToString("yyyy-MM-dd"),
                    notes=string.IsNullOrWhiteSpace(latest.Body)?"发布者未填写更新说明。":latest.Body,manual});
            else Post(new{type="update",text=latest==null?"尚无正式发布。":latest.Newer?"已跳过 "+latest.Tag:"已经是最新版本。"});
        }
        catch(Exception e){Post(new{type="update",text="更新检查失败 · "+e.Message});}
        finally{checking=false;}
    }

    void Start()
    {
        started=true;
        using(var stream=Application.GetResourceStream(new Uri("/PisaDeck;component/Assets/PisaDeck.ico",UriKind.Relative)).Stream)
            tray.Icon=new System.Drawing.Icon(stream,Forms.SystemInformation.SmallIconSize);
        tray.Text="PisaDeck";
        tray.ContextMenuStrip=new Forms.ContextMenuStrip();
        void Restore(){Show();WindowState=WindowState.Normal;Activate();}
        tray.ContextMenuStrip.Items.Add("打开 PisaDeck",null,(_,_)=>Restore());
        tray.ContextMenuStrip.Items.Add("退出",null,(_,_)=>Close());
        tray.DoubleClick+=(_,_)=>Restore();
        tray.Visible=true;
        Scan();
        var enabled=plugins.Where(p=>p.Error==null&&options.Enabled?.Contains(p.Fingerprint)==true).ToArray();
        loaded.UnionWith(enabled.Select(p=>p.Fingerprint));
        _=Task.Run(()=>runner.Run(enabled,
            (s,marks)=>Dispatcher.BeginInvoke(()=>{
                if(!closed&&inGame&&ReferenceEquals(current,s))
                    foreach(var overlay in overlays)overlay.Display(s,marks);
            }),
            (key,error)=>Dispatcher.BeginInvoke(()=>{errors[key]=error;loaded.Remove(key);Scan();})));
        Watch();
        heartbeat.Start();
        if(options.NextCheck==null||options.NextCheck<=DateTime.UtcNow)_=Check(false);
    }

    void RefreshHistory()
    {
        var lookup=new Dictionary<string,object[]>();
        object[] CardsFor(string code)
        {
            if(!lookup.TryGetValue(code,out var list))
                lookup[code]=list=Deck.Decode(code)?.Main.GroupBy(c=>c.Id).Select(x=>new{x.First().Name,x.First().Cost,Count=x.Count()})
                    .OrderBy(x=>x.Cost??999).ThenBy(x=>x.Name).Cast<object>().ToArray()??[];
            return list;
        }
        Post(new{type="history",games=history.All().Select(g=>new{g.Started,g.Mode,g.Mine,g.Other,g.Seat,g.Result,g.DeckName,g.Code,cards=CardsFor(g.Code)})});
    }

    void Watch()
    {
        active?.Cancel();
        active=new();
        var token=active.Token;
        var config=options;
        var reader=new LogReader(config);
        bool dirty=false;
        reader.Recorded+=g=>{history.Save(g);dirty=true;};
        foreach(var overlay in overlays)overlay.Place(config);
        void Ui(Action callback)=>Dispatcher.BeginInvoke(()=>{if(!token.IsCancellationRequested)callback();});
        _=Task.Run(async ()=>{
            try
            {
                var root=LogPaths.Resolve(config.Folder);
                if(root!=null)
                {
                    try{ history.Import(root,token); }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                    { Ui(()=>Post(new{type="status",text="部分历史文件不可读"})); }
                }
                Ui(RefreshHistory);
                await reader.Watch(u=>{
                    bool refresh=dirty;
                    dirty=false;
                    var time=File.Exists(u.Path)?File.GetLastWriteTime(u.Path):DateTime.MinValue;
                    Ui(()=>{
                        if(refresh)RefreshHistory();
                        lastWrite=time;
                        bool show=u.State.Phase=="playing" && u.State.LocalPlayer!=null && HasGame(time);
                        Post(new{type="status",text=show?"对局中":u.Status=="正在监听"?"等待对局":u.Status});
                        Display(show?u.State:Snapshot.Empty);
                    });
                },token);
            }
            catch(OperationCanceledException){}
            catch(Exception ex){Ui(()=>Post(new{type="status",text="读取异常 · "+ex.Message}));}
        },token);
    }

    static bool HasGame(DateTime time)
    {
        foreach(var p in Process.GetProcessesByName("Hearthstone"))
        {
            using(p)
            {
                try{if(!p.HasExited && time>=p.StartTime.AddSeconds(-5))return true;}
                catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){}
            }
        }
        return false;
    }

    void Display(Snapshot state)
    {
        current=state;
        runner.Send(state);
        if(state==Snapshot.Empty)
        {
            if(!inGame)return;
            foreach(var overlay in overlays)overlay.Hide();
            inGame=false;
            if(restore){ShowActivated=false;Show();}
            Post(new{type="status",text="等待对局"});
            return;
        }
        if(!inGame)
        {
            restore=IsVisible;
            Hide();
            inGame=true;
        }
        foreach(var overlay in overlays)
        {
            overlay.Display(state);
            if(!overlay.IsVisible)overlay.Show();
        }
    }
}
