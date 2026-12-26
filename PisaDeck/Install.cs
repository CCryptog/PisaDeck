using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PisaDeck;

public static class Install
{
    public static bool CanReplace(Version installed)
    {
        var current = Version.Parse(Release.Current[1..]);
        // Only the renumbered installer may migrate the earlier 0.2.x builds.
        return installed <= current || (current == new Version(0,1,0)
            && installed >= new Version(0,2,0) && installed <= new Version(0,2,6));
    }

    public static string DefaultFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","PisaDeck");
    public static bool IsSetup=>Path.GetFileName(Environment.ProcessPath!).StartsWith("PisaDeck-Setup-",StringComparison.OrdinalIgnoreCase);
    public static string Copy(string folder, bool desktop)
    {
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\"))
            throw new InvalidDataException("请选择本机的完整目录。");
        folder=Path.GetFullPath(folder);
        var target=Path.Combine(folder,"PisaDeck.exe");
        Directory.CreateDirectory(folder);
        if (!target.Equals(Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))
        {
            if(File.Exists(target))
            {
                var old=FileVersionInfo.GetVersionInfo(target);
                if(old.ProductName!="PisaDeck") throw new IOException("目录中已有同名文件，请更换目录。");
                if(!CanReplace(new Version(old.FileMajorPart,old.FileMinorPart,old.FileBuildPart)))
                    throw new IOException("已安装更高版本。");
                var db=Path.Combine(Settings.Home,"history.db");
                if(File.Exists(db)) File.Copy(db,db+".bak",true);
                var cfg=Path.Combine(Settings.Home,"settings.json");
                if(File.Exists(cfg)) File.Copy(cfg,cfg+".bak",true);
            }
            var tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.Copy(Environment.ProcessPath!,tmp);
            if(File.Exists(target)) File.Replace(tmp,target,target+".bak");
            else File.Move(tmp,target);
        }
        void Link(Environment.SpecialFolder type)
        {
            string root=Environment.GetFolderPath(type);
            if(string.IsNullOrEmpty(root)) return;
            Directory.CreateDirectory(root);
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
            dynamic shortcut=shell.CreateShortcut(Path.Combine(root,"PisaDeck.lnk"));
            shortcut.TargetPath=target;
            shortcut.IconLocation=target+",0";
            shortcut.WorkingDirectory=folder;
            shortcut.Save();
        }
        Link(Environment.SpecialFolder.Programs);
        if(desktop) Link(Environment.SpecialFolder.DesktopDirectory);
        return folder;
    }
}
