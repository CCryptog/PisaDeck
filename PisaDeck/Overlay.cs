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
    readonly bool[] open = [true,false,false];
    public event Action<double,double>? Moved;
    public Overlay()
    {
        Title="PisaDeck · 局内记牌";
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
        Content=new ScrollViewer {Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(9,4,9,5)};
        Resources.Source=new Uri("/PisaDeck;component/Theme.xaml",UriKind.Relative);
    }

    public void Place(Settings s)
    {
        var a=SystemParameters.WorkArea;
        Left=Math.Clamp(s.Left??a.Right-Width-18,a.Left,Math.Max(a.Left,a.Right-Width));
        Top=Math.Clamp(s.Top??a.Top+64,a.Top,Math.Max(a.Top,a.Bottom-230));
        MaxHeight=a.Bottom-Top;
        Topmost=s.Pin;
    }

    static TextBlock Text(string value,string color="#EFF3FB") => new()
    {
        Text=value, Foreground=Color(color), VerticalAlignment=VerticalAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(6,0,6,0)
    };

    public void Display(Snapshot state, Mark[] marks)
    {
        root.Children.Clear();
        var grip=Text("≡　　 PisaDeck","#90a6c1");
        grip.Cursor=Cursors.SizeAll;
        grip.FontSize=11;
        grip.Height=21;
        grip.MouseLeftButtonDown+=(_,_)=>{
            DragMove();
            Moved?.Invoke(Left,Top);
        };
        root.Children.Add(grip);
        var deck=state.Cards.ToList();
        if(state.Unknown>0) deck.Add(new(Cards.Get("","未知卡牌"),state.Unknown));
        Table(Area.Deck,"我方牌库",deck,state.Note);
        Table(Area.Friendly,"我方已用",state.Friendly);
        Table(Area.Opponent,"对手已用",state.Opponent);

        void Table(Area area,string title,IEnumerable<Slot> list,string note="")
        {
            var body=new StackPanel();
            var head=new DockPanel{Height=32,Background=Brushes.Transparent,Cursor=Cursors.Hand};
            var label=Text("");
            label.FontWeight=FontWeights.Bold;
            var order=Text("费用 ↑","#9AB1CB");
            order.FontSize=11;
            DockPanel.SetDock(order,Dock.Right);
            head.Children.Add(order);
            head.Children.Add(label);
            void Refresh(){
                label.Text=(open[(int)area]?"▾  ":"▸  ")+title;
                body.Visibility=open[(int)area]?Visibility.Visible:Visibility.Collapsed;
            }
            head.MouseLeftButtonUp+=(_,_)=>{open[(int)area]=!open[(int)area];Refresh();};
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
                var mark=marks.FirstOrDefault(m=>m.Area==area&&m.Id==s.Card.Id);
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
