using System.Text;
using System.Windows;

namespace PisaDeck;

public partial class App : Application
{
    Mutex? single;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args is ["--plugin-debug",var path,var mode] && int.TryParse(mode,out var scenario))
        {
            using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
            output.WriteLine(Extension.DebugRun(path,scenario));
            Shutdown();return;
        }
        single=new Mutex(true,@"Local\PisaDeck-Desktop-v2",out bool first);
        if(!first){ MessageBox.Show("PisaDeck 正在运行，请从系统托盘打开。更新前请先退出。","PisaDeck");Shutdown();return; }
        try
        {
            Directory.CreateDirectory(Settings.Home);
            ShutdownMode=ShutdownMode.OnMainWindowClose;
            var options=Settings.Load();
            if(Install.IsSetup && options.Installed && Directory.Exists(options.Location))
            {
                if(MessageBox.Show("将 PisaDeck 更新到 "+Release.Current+"？已有设置、插件和战绩将保留。",
                    "PisaDeck",MessageBoxButton.OKCancel)!=MessageBoxResult.OK){Shutdown();return;}
                Install.Copy(options.Location,false);
            }
            MainWindow=new MainWindow(options);
            MainWindow.Show();
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"PisaDeck 启动失败");Shutdown(1);}
    }
}
