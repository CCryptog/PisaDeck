using Microsoft.Web.WebView2.Wpf;
using PisaDeck;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PisaDeck.Plugin;

static class DesktopChecks
{
    static async Task CheckPages(WebView2 web)
    {
        var result=await web.ExecuteScriptAsync("""
            (() => {
              const errors=[];
              const check=(name, selector)=>{
                const container=document.querySelector(selector);
                if (!container) {errors.push(name+" missing");return}
                for (const e of [container,...container.querySelectorAll('.panel,.row,.cell,.plugin,.deck,.console,.buttons,.cardrow,button')])
                  if(e.scrollWidth>e.clientWidth+2) errors.push(name+" overflow "+e.className);
                if(document.documentElement.scrollWidth>innerWidth)errors.push(name+" window");
                if(container.open){
                  const r=container.getBoundingClientRect();
                  if(r.top<0||r.bottom>innerHeight+1)errors.push(name+" dialog bounds");
                  container.scrollTop=container.scrollHeight;
                  for(const b of container.querySelectorAll('.buttons button,.deck-actions button'))
                    if(b.getBoundingClientRect().bottom>r.bottom+1)errors.push(name+" actions");
                }
              };
              if (!document.querySelector('.logo svg') || document.querySelector('aside').scrollWidth>document.querySelector('aside').clientWidth+1)
                errors.push('navigation');
              const long='ExampleLongName'.repeat(11);
              const restore={decks,rows,lists,extensions,available,debugLog,debugName,detected,tab,notes,stageName,refuse};
              try {
                page=1;
                populate(Array.from({length:14},(_,i)=>({started:date(0)+'T00:00:00',mine:'法师',mode:'标准',
                  deckName:i===0?long:'测试套牌 '+i, result:'胜利',
                  cards:Array.from({length:35},(_,j)=>({name:j===1?long:'示例牌 '+j,count:1,cost:j%10}))})));
                check('decks','.grid');
                const columns=document.querySelector('.grid').getBoundingClientRect().width/document.querySelector('.deck').offsetWidth;
                if(innerWidth>=1900 && columns<4)errors.push('wide grid');
                deckDetail(0);check('deck detail','#modal');dismiss();
                extensions=Array.from({length:6},(_,i)=>({name:i===0?long:'测试插件 '+i,author:'pisa',version:'1.0',error:i===0?long:''}));
                available=[long,'TestTwo','TestThree'];
                page=3;tab=0;render();check('installed','.plugin-list');
                if (!$('content').innerText.includes('从 ZIP 安装'))errors.push('offline install');
                tab=1;render();check('catalog','.plugin-list');
                if (!$('content').innerText.includes('插件发布页'))errors.push('release fallback');
                debugLog=(long+'\n').repeat(60);debugName=long;
                page=4;render();check('debug','.workspace');
                const log=document.querySelector('.workspace .console');
                if(log.scrollHeight<=log.clientHeight||log.clientHeight>=innerHeight)errors.push('console scroll');
                guide();check('manifest','#modal');dismiss();
                detected=long;notes=debugLog;
                for (const action of [installPath,connectGame,()=>dataChoice(true),preferences,showRelease]){
                  action();check(stageName,'#setup');
                }
              } finally {
                wizard.close();dismiss();
                ({decks,rows,lists,extensions,available,debugLog,debugName,detected,tab,notes,stageName,refuse}=restore);
                page=0;render();
              }
              return errors;
            })()
            """);
        Checks.Expect(result=="[]","responsive pages "+result);
    }

    static void CheckOverlays()
    {
        var windows=Application.Current.Windows.OfType<Overlay>().ToArray();
        Checks.Expect(windows.Length==2 && windows.All(w=>!w.IsVisible),"both overlays initially hidden");
        var mine=windows.Single(w=>!w.IsOpponent);
        var other=windows.Single(w=>w.IsOpponent);
        Checks.Expect(mine.Left>=other.Left+other.Width,"opposite default positions");
        var settings=Settings.Load() with {Left=60,Top=80,OpponentLeft=360,OpponentTop=100,Pin=false};
        settings.Save();
        var state=Snapshot.Empty with {
            Phase="playing",LocalPlayer=2,Remaining=2,
            Cards=[new(Cards.Get("EX1_144"),2)], Bottom=[new(Cards.Get("EX1_144"),1)],
            Friendly=[new(Cards.Get("TSC_908"),1)],Opponent=[new(Cards.Get("GAME_005"),1)]
        };
        foreach(var w in windows)
        {
            w.Place(Settings.Load());
            Checks.Expect(w.Left==(w.IsOpponent?360:60)&&w.Top==(w.IsOpponent?100:80),"restore independent positions");
            w.Left=w.Top=-10000;
            w.Display(state,[new Mark(Area.Opponent,"GAME_005","标记"),new Mark(Area.Status,"GDB_142","预计 23 费")]);
            w.Show();
            w.UpdateLayout();
            Checks.Expect(w.IsVisible&&w.ActualHeight>60,"overlay layout");
        }
        static IEnumerable<string> Labels(DependencyObject parent)
        {
            if(parent is TextBlock t)yield return t.Text;
            foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
                foreach(var text in Labels(child))yield return text;
        }
        var a=string.Join(" ",Labels(mine));
        var b=string.Join(" ",Labels(other));
        Checks.Expect(a.Contains("已知牌底  1")&&a.Contains("我方牌库  2")&&a.Contains("我方已用")&&!a.Contains("对手已用"),"my sections");
        Checks.Expect(b.Contains("对手已用  1")&&b.Contains("标记")&&!b.Contains("牌底")&&!b.Contains("我方"),"opponent only");
        Checks.Expect(a.Contains("无界空宇") && a.Contains("预计 23 费") && !b.Contains("无界空宇"),"status on friendly overlay only");
        mine.Display(state);
        Checks.Expect(Labels(mine).Contains("预计 23 费"),"stable status between plugin snapshots");
        mine.Display(state with {GameId="new"});
        Checks.Expect(!Labels(mine).Contains("无界空宇"),"no status carried over");
        mine.Display(state with { Bottom=[] },[]);
        Checks.Expect(!Labels(mine).Any(l=>l.Contains("牌底")),"hide empty bottom");
        foreach(var w in windows)w.Hide();
        Console.WriteLine("Dual overlay checks passed");
    }

    public static void Run()
    {
        string home=Directory.CreateTempSubdirectory("pisa-ui-").FullName;
        AppContext.SetData("PisaDeck.TestRoot",home);
        var app=new Application();
        var history=new History(Path.Combine(home,"history.db"));
        for(int i=0;i<60;i++)
            history.Save(new Game(i.ToString(),DateTime.Today.AddDays(-10).AddMinutes(-i),"狂野","死亡骑士","恶魔猎手","先手",
                i%2==0?"胜利":"失败","包含超长名称的套牌用于检查窄屏展示",""));
        var window=new MainWindow(new Settings(home,NextCheck:DateTime.UtcNow.AddDays(1)))
        {ShowActivated=false,ShowInTaskbar=false,Left=-10000,Top=-10000,WindowStartupLocation=WindowStartupLocation.Manual};
        var web=(WebView2)window.FindName("Web");
        window.Loaded+=async (_,_)=>{
            try
            {
                async Task Until(string expression)
                {
                    for(int i=0;i<80;i++)
                    {
                        if(web.CoreWebView2!=null && await web.ExecuteScriptAsync("Boolean("+expression+")")=="true")return;
                        await Task.Delay(150);
                    }
                    throw new Exception("Timeout: "+expression+" "+await web.ExecuteScriptAsync("[location.href.slice(0,80),document.body.innerText.slice(0,200),typeof stageName,typeof window.chrome.webview]"));
                }
                await Until("document.getElementById('nextStep')");
                await Until("document.querySelector('#setup header .row svg')");
                await web.ExecuteScriptAsync("$('nextStep').click(); $('toChoice').click()");
                await Until("!$('refuse').checked");
                await web.ExecuteScriptAsync("$('refuse').click()");
                await Until("$('accept').disabled");
                await web.ExecuteScriptAsync("$('localOnly').click()");
                await Until("!wizard.open && installed");
                Checks.Expect(window.Icon!=null,"application icon");
                var preferences=new Preferences(Settings.Load()){MaxHeight=330,ShowActivated=false,
                    ShowInTaskbar=false,Left=-10000,Top=-10000,WindowStartupLocation=WindowStartupLocation.Manual};
                preferences.Show();
                preferences.UpdateLayout();
                var settingsScroll=((DockPanel)preferences.Content).Children.OfType<ScrollViewer>().Single();
                Checks.Expect(settingsScroll.ScrollableHeight>0 && preferences.ActualHeight<=330,"small settings window");
                preferences.Close();
                Checks.Expect(Settings.Load().Consent=="local","local choice");
                CheckOverlays();
                await Until("rows.length===60 && document.querySelector('.records')");
                foreach(var (w,h) in new[]{(2560,1369),(1920,1017),(1291,770),(1264,830),(965,705),(810,600),(764,521)})
                {
                    await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                        System.Text.Json.JsonSerializer.Serialize(new{width=w,height=h,deviceScaleFactor=1,mobile=false}));
                    await Until($"innerWidth==={w} && innerHeight==={h}");
                    await Task.Delay(100);
                    var report=await web.ExecuteScriptAsync("""
                        (() => {
                          const box=document.querySelector('.records'), cells=box.querySelectorAll('tr:first-child td');
                          const clips=[...cells].filter((c,i)=>i!==5 && c.scrollWidth>c.clientWidth+1).map(c=>c.textContent);
                          const gap=innerHeight-document.querySelector('.page').getBoundingClientRect().bottom;
                          return {pageSize,gap,clips,passed:box.scrollWidth<=box.clientWidth && document.documentElement.scrollWidth<=innerWidth &&
                             gap>=0 && gap<90 && !clips.length && !box.querySelector('.badge') &&
                             cells.length===8 && cells[2].textContent==='死亡骑士' && cells[3].textContent==='恶魔猎手' &&
                             !box.innerText.includes('段位') && (innerWidth<2000 || pageSize>12)};
                        })()
                        """);
                    Console.WriteLine($"{w}x{h} {report}");
                    Checks.Expect(report.Contains("\"passed\":true"),"responsive history");
                    await CheckPages(web);
                }
                await web.ExecuteScriptAsync("match(1)");
                Console.WriteLine("Deck, plugin, developer and dialog layout checks passed");
                await Until("$('modal').innerText.includes('我方职业') && !$('modal').innerText.includes('段位')");
                await web.ExecuteScriptAsync("dismiss();document.querySelector('[aria-label=下一页]').click()");
                await Until("pg===2");
                await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
                await web.ExecuteScriptAsync("go(1);go(3);go(4)");
                await Until("document.querySelector('.console')");
                await web.ExecuteScriptAsync("preferences(); $('share').click(); $('accept').click()");
                await Until("$('revoke')");
                await web.ExecuteScriptAsync("$('revoke').click()");
                await Until("$('share')");
                Checks.Expect(Settings.Load().Consent=="local","revoke");
                Console.WriteLine("WebView2 UI checks passed");
            }
            catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
            finally{window.Close();app.Shutdown();}
        };
        app.Run(window);
    }
}
