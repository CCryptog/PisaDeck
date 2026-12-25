using Microsoft.Web.WebView2.Wpf;
using PisaDeck;
using System.IO;
using System.Windows;

static class DesktopChecks
{
    public static void Run()
    {
        string home=Directory.CreateTempSubdirectory("pisa-ui-").FullName;
        AppContext.SetData("PisaDeck.TestRoot",home);
        var app=new Application();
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
                await web.ExecuteScriptAsync("$('nextStep').click(); $('toChoice').click()");
                await Until("!$('refuse').checked");
                await web.ExecuteScriptAsync("$('refuse').click()");
                await Until("$('accept').disabled");
                await web.ExecuteScriptAsync("$('localOnly').click()");
                await Until("!wizard.open && installed");
                Checks.Expect(Settings.Load().Consent=="local","local choice");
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
