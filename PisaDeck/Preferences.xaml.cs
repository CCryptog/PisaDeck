using System.Windows;
using Microsoft.Win32;

namespace PisaDeck;

public partial class Preferences : Window
{
    public Settings Result { get; private set; }

    public Preferences(Settings options)
    {
        InitializeComponent();
        MaxHeight=SystemParameters.WorkArea.Height;
        MaxWidth=SystemParameters.WorkArea.Width;
        Result = options;
        Folder.Text = options.Folder;
        Code.Text = options.Code;
        Player.SelectedIndex = options.Player ?? 0;
        Pin.IsChecked = options.Pin;
    }

    void Auto(object sender, RoutedEventArgs e) => Folder.Clear();
    void Browse(object sender, RoutedEventArgs e)
    {
        var pick = new OpenFolderDialog { Title = "选择炉石传说日志目录" };
        if (pick.ShowDialog(this) == true) Folder.Text = pick.FolderName;
    }

    void Apply(object sender, RoutedEventArgs e)
    {
        string path = Folder.Text.Trim().Trim('"');
        string code = Code.Text.Trim();
        if (path.Length > 0 && !Directory.Exists(path)) Error.Text = "找不到这个目录。";
        else if (code.Length > 0 && Deck.Decode(code) == null) Error.Text = "无法识别套牌代码，请只粘贴代码本身。";
        else
        {
            Result = Result with { Folder = path, Code = code, Player = Player.SelectedIndex > 0 ? Player.SelectedIndex : null, Pin = Pin.IsChecked == true };
            DialogResult = true;
        }
    }
}
