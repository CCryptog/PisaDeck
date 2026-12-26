using PisaDeck.Plugin;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PisaDeck;

public sealed class Overlay : Window
{
    static Brush Color(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    readonly StackPanel root = new();
    readonly StackPanel statusRows = new();
    string statusGame="";
    readonly HashSet<string> folded = ["我方已用"];
    public bool IsOpponent { get; }
    public event Action? Moved;
    public Overlay(bool opponent)
    {
        IsOpponent=opponent;
        Title=opponent?"PisaDeck · 对手":"PisaDeck · 我方";
        Width=268;
        SizeToContent=SizeToContent.Height;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        ShowActivated=false;
        ShowInTaskbar=false;
        Background=Color("#111821");
        Foreground=Brushes.White;
        FontFamily=new FontFamily("Microsoft YaHei UI");
        FontSize=13;
        var layout=new DockPanel{Margin=new Thickness(9,4,9,5)};
        var grip=Text(opponent?"≡   对手     ·     PisaDeck":"≡   我方     ·     PisaDeck",opponent?"#FFB6A1":"#73E2C2");
        grip.Cursor=Cursors.SizeAll;
        grip.FontSize=12;
        grip.Height=24;
        grip.Background=Brushes.Transparent;
        grip.MouseLeftButtonDown+=(_,_)=>{
            DragMove();
            Moved?.Invoke();
        };
        DockPanel.SetDock(grip,Dock.Top);
        layout.Children.Add(grip);
        DockPanel.SetDock(statusRows,Dock.Top);
        layout.Children.Add(statusRows);
        layout.Children.Add(new ScrollViewer {Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        Content=layout;
        Resources.Source=new Uri("/PisaDeck;component/Theme.xaml",UriKind.Relative);
    }

    public void Place(Settings s)
    {
        var a=SystemParameters.WorkArea;
        var right=a.Right-Width-18;
        var left=a.Left+18;
        var otherDefault=(s.Left??right)<left+Width ? right : left;
        Left=Math.Clamp(IsOpponent?s.OpponentLeft??otherDefault:s.Left??right,a.Left,Math.Max(a.Left,a.Right-Width));
        Top=Math.Clamp((IsOpponent?s.OpponentTop:s.Top)??a.Top+64,a.Top,Math.Max(a.Top,a.Bottom-230));
        MaxHeight=a.Bottom-Top;
        Topmost=s.Pin;
    }

    static TextBlock Text(string value,string color="#EFF3FB") => new()
    {
        Text=value, Foreground=Color(color), VerticalAlignment=VerticalAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(6,0,6,0)
    };

    public void Display(Snapshot state, Mark[]? marks=null)
    {
        root.Children.Clear();
        if(IsOpponent)
        {
            Table(Area.Opponent,"对手已用",state.Opponent);
            return;
        }
        // A new game clears the prior status immediately. During this game keep
        // it in place while the background plugins evaluate the latest snapshot.
        if(marks!=null || statusGame!=state.GameId)statusRows.Children.Clear();
        statusGame=state.GameId;
        foreach(var status in (marks??[]).Where(m=>m.Area==Area.Status).Take(3))
        {
            var name=Cards.Get(status.Id).Name;
            var row=new DockPanel{Height=34,ToolTip=name+" · "+status.Label};
            var value=Text(status.Label,"#73E2C2");
            value.FontWeight=FontWeights.Bold;
            value.MaxWidth=144;
            DockPanel.SetDock(value,Dock.Right);
            row.Children.Add(value);
            row.Children.Add(Text(name));
            statusRows.Children.Add(new Border{Child=row,Background=Color("#193539"),
                CornerRadius=new CornerRadius(5),Margin=new Thickness(0,3,0,4)});
        }
        if(state.Bottom.Length>0)Table(Area.Deck,"已知牌底",state.Bottom);
        var deck=state.Cards.ToList();
        if(state.Unknown>0) deck.Add(new(Cards.Get("","未知卡牌"),state.Unknown));
        Table(Area.Deck,"我方牌库",deck,state.Note);
        Table(Area.Friendly,"我方已用",state.Friendly);

        void Table(Area area,string title,IEnumerable<Slot> list,string note="")
        {
            var body=new StackPanel();
            var head=new DockPanel{Height=32,Background=Brushes.Transparent,Cursor=Cursors.Hand};
            if(title=="已知牌底")head.ToolTip="已计入我方牌库，按费用排列，不代表抽取顺序。";
            var label=Text("",title=="已知牌底"?"#FFD47A":"#EFF3FB");
            var count=list.Sum(s=>s.Count);
            label.FontWeight=FontWeights.Bold;
            var order=Text("费用 ↑","#9AB1CB");
            order.FontSize=11;
            DockPanel.SetDock(order,Dock.Right);
            head.Children.Add(order);
            head.Children.Add(label);
            void Refresh(){
                bool open=!folded.Contains(title);
                label.Text=(open?"▾  ":"▸  ")+title+"  "+count;
                body.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            }
            head.MouseLeftButtonUp+=(_,_)=>{if(!folded.Add(title))folded.Remove(title);Refresh();};
            Refresh();
            root.Children.Add(head);
            root.Children.Add(body);
            if(note!=""||!list.Any())
            {
                var hint=Text(note!=""?note:area==Area.Deck?"牌库已空":"暂无出牌","#9AB1CB");
                hint.TextWrapping=TextWrapping.Wrap;
                body.Children.Add(hint);
            }
            foreach(var s in list)
            {
                var mark=marks?.FirstOrDefault(m=>m.Area==area&&m.Id==s.Card.Id);
                var row=new DockPanel{Height=30,ToolTip=s.Card.Name};
                var cost=Text(s.Card.Cost?.ToString()??"?","#A4D3FF");
                cost.TextAlignment=TextAlignment.Center;
                row.Children.Add(new Border{Width=32,Background=Color("#233E5B"),Child=cost});
                var qty=Text("×"+s.Count,"#73E2C2");
                DockPanel.SetDock(qty,Dock.Right);row.Children.Add(qty);
                if(mark!=null)
                {
                    var tag=Text(mark.Label,"#FFD47A");
                    tag.MaxWidth=48;
                    tag.FontSize=11;
                    DockPanel.SetDock(tag,Dock.Right);row.Children.Add(tag);
                }
                row.Children.Add(Text(s.Card.Name));
                body.Children.Add(new Border{Child=row,Background=Color(mark==null?"#1A2534":"#453B28"),
                    CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,0,3)});
            }
        }
    }
}
