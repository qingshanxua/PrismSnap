using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
namespace PrismSnap;

internal sealed class CardDesigner:Window
{
    readonly Image preview=new(){Height=252,Stretch=Stretch.Uniform};
    readonly TabControl tabs=new(){Background=Brushes.White,Margin=new Thickness(0,12,0,0)};
    readonly TextBox bg=Edit("",95);
    readonly CheckBox gradient=Option("渐变",false);
    readonly TextBlock state=Label("",12);
    readonly DispatcherTimer change=new(){Interval=TimeSpan.FromMilliseconds(90)};
    readonly Sheet[] parts;
    readonly int sampleHeight;
    internal CardStyle Accepted{get;private set;}
    internal string Main=>parts[1].Content.Text;
    internal string Sub=>parts[2].Content.Text;
    static TextBox Edit(string s,double w=double.NaN)=>new(){Text=s,Width=w,MinHeight=32,VerticalContentAlignment=VerticalAlignment.Center};
    static TextBlock Label(string name,double size=13)=>new(){Text=name,FontSize=size,Foreground=new SolidColorBrush(Color.FromRgb(50,73,88)),VerticalAlignment=VerticalAlignment.Center};
    static Button ActionButton(string title,Action hit){
        var b=new Button{Content=title,Padding=new Thickness(10,6,10,6)};
        b.Click+=(_,_)=>hit();return b;
    }
    static CheckBox Option(string s,bool value)=>new(){Content=s,IsChecked=value,VerticalContentAlignment=VerticalAlignment.Center};
    static Button Picker(TextBox field)=>ActionButton("选色",()=>{
        using var dialog=new Forms.ColorDialog{FullOpen=true};
        if(dialog.ShowDialog()==Forms.DialogResult.OK)field.Text=$"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
    });
    static Button Eyedropper(TextBox field)=>ActionButton("取色",()=>{if(Studio.ScreenColor?.Invoke() is {} value)field.Text=value;});
    static WrapPanel Row(params FrameworkElement[] c)
    {
        var panel=new WrapPanel{Margin=new Thickness(0,6,0,0)};
        foreach(var el in c){el.Margin=new Thickness(0,1,10,1);el.VerticalAlignment=VerticalAlignment.Center;panel.Children.Add(el);}
        return panel;
    }
    sealed class Sheet
    {
        internal readonly TextBox Content;
        readonly TextBox size,ink,fill;
        readonly CheckBox bold,italic,shadow;
        readonly ComboBox font,align;
        internal TextStyle Read()
        {
            if(!double.TryParse(size.Text,out double n)&&!double.TryParse(size.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out n))throw new ArgumentException("请输入数字字号。");
            if(n<4||n>220||!double.IsFinite(n))throw new ArgumentException("字号范围为 4 至 220。");
            string name=font.Text;
            return new(name,n,bold.IsChecked==true,italic.IsChecked==true,shadow.IsChecked==true,align.SelectedIndex==1,ink.Text,fill.Text);
        }
        internal Sheet(CardDesigner root,string title,string text,TextStyle face,string[] families)
        {
            var body=new StackPanel{Margin=new Thickness(16,10,11,14)};
            Content=Edit(text);Content.MaxLength=2400;Content.AcceptsReturn=true;Content.Height=56;
            Content.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;Content.TextWrapping=TextWrapping.Wrap;
            body.Children.Add(Content);
            void Insert(string value){
                int pos=Content.SelectionStart;Content.SelectedText=value;Content.CaretIndex=pos+value.Length;Content.Focus();
            }
            body.Children.Add(Row(ActionButton("日期时间",()=>Insert(DateTime.Now.ToString("yyyy-MM-dd HH:mm"))),
                ActionButton("计算机名",()=>Insert(Environment.MachineName)),ActionButton("用户名",()=>Insert(Environment.UserName)),ActionButton("清空文字",Content.Clear)));
            font=new ComboBox{ItemsSource=families,IsEditable=true,IsTextSearchEnabled=true,Text=face.Font,Width=229,MinHeight=31};
            size=Edit(MovieTools.N(face.Size),58);
            bold=Option("粗体",face.Bold);italic=Option("斜体",face.Italic);shadow=Option("阴影",face.Shadow);
            align=new ComboBox{Width=92,ItemsSource=new[]{"居中","左对齐"},SelectedIndex=face.Left?1:0};
            body.Children.Add(Row(Label("字体"),font,Label("字号"),size,bold,italic,shadow,align));
            ink=Edit(face.Ink,102);fill=Edit(face.Fill,103);
            body.Children.Add(Row(Label("文字"),ink,Picker(ink),Eyedropper(ink),Label("背景"),fill,Picker(fill),Eyedropper(fill),
                ActionButton("透明",()=>fill.Text="Transparent"),ActionButton("反向",()=>{
                    if(fill.Text.Equals("Transparent",StringComparison.OrdinalIgnoreCase))(ink.Text,root.bg.Text)=(root.bg.Text,ink.Text);
                    else (ink.Text,fill.Text)=(fill.Text,ink.Text);
                })));
            foreach(var t in new[]{Content,size,ink,fill})t.TextChanged+=(_,_)=>root.Later();
            foreach(var item in new[]{bold,italic,shadow})item.Click+=(_,_)=>root.Later();
            font.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>root.Later()));
            align.SelectionChanged+=(_,_)=>root.Later();
            root.tabs.Items.Add(new TabItem{Header=title,Padding=new Thickness(14,7,14,7),Content=body});
        }
    }
    internal CardDesigner(Window? owner,CardStyle initial,string main,string detail,int width=1280,int height=720)
    {
        Accepted=initial;Title="设计标题页   ·   棱镜截图";
        if(owner?.IsVisible==true)Owner=owner;
        WindowStartupLocation=Owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(243,247,249));FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=13;
        Width=Math.Min(804,SystemParameters.WorkArea.Width);Height=Math.Min(735,SystemParameters.WorkArea.Height);
        MinHeight=Math.Min(400,Height);MinWidth=Math.Min(544,Width);
        sampleHeight=Math.Clamp((int)Math.Round(640d*Math.Max(1,height)/Math.Max(1,width)),48,1120);
        var layout=new DockPanel{Margin=new Thickness(21,17,21,17)};
        var footer=new DockPanel{Margin=new Thickness(0,11,0,0)};DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);
        var apply=ActionButton("应用到标题页",()=>{if(Render()){DialogResult=true;}});apply.Tag="primary";apply.Margin=new Thickness(8,0,0,0);
        var close=ActionButton("取消",Close);close.IsCancel=true;
        foreach(var button in new[]{apply,close}){DockPanel.SetDock(button,Dock.Right);footer.Children.Add(button);}
        state.TextWrapping=TextWrapping.Wrap;footer.Children.Add(state);
        var panel=new StackPanel();layout.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var heading=Label("设计标题页",20);heading.FontWeight=FontWeights.Bold;heading.Margin=new Thickness(0,0,0,13);
        panel.Children.Add(heading);
        panel.Children.Add(new Border{Child=preview,Padding=new Thickness(9),CornerRadius=new CornerRadius(10),Background=new SolidColorBrush(Color.FromRgb(22,39,51))});
        bg.Text=initial.Background;gradient.IsChecked=initial.Gradient;
        panel.Children.Add(Row(Label("画布底色"),bg,Picker(bg),Eyedropper(bg),gradient,ActionButton("刷新预览",()=>Render())));
        var families=Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(n=>n).ToArray();
        parts=new[]{new Sheet(this,"页眉",initial.Header,initial.Top,families),new Sheet(this,"主标题",main,initial.Main,families),
                    new Sheet(this,"描述",detail,initial.Bottom,families)};
        tabs.SelectedIndex=1;panel.Children.Add(tabs);
        bg.TextChanged+=(_,_)=>Later();gradient.Click+=(_,_)=>Later();
        change.Tick+=(_,_)=>Render();Closed+=(_,_)=>change.Stop();
        Content=layout;Render();
    }
    void Later(){change.Stop();change.Start();}
    bool Render()
    {
        change.Stop();
        try{
            var face=parts[1].Read();
            var style=new CardStyle(parts[0].Content.Text,face.Font,face.Size,face.Bold,face.Italic,face.Shadow,face.Left,face.Ink,bg.Text,
                gradient.IsChecked==true,parts[0].Read(),parts[2].Read(),face.Fill);
            preview.Source=TimelineWindow.DesignCard(640,sampleHeight,new(Main,Sub,0,1,style));
            Accepted=style;
            state.Text="页眉、主标题和描述分别设置，画布底色对整页生效。";
            state.Foreground=new SolidColorBrush(Color.FromRgb(72,91,107));return true;
        }catch(Exception ex){state.Foreground=Brushes.Firebrick;state.Text=ex.GetBaseException().Message;return false;}
    }
    internal void Prove(Action<string,bool,string> check)
    {
        check("preview",preview.Source is BitmapSource pic&&pic.PixelWidth==640&&pic.PixelHeight==360,"实际标题页预览为 16∶9");
        var snap=Accepted;parts[1].Content.Text="";
        check("empty",!Render()&&Accepted==snap,"空标题不会取代最近一次有效预览");
        parts[1].Content.Text="素材整理";check("read",Render()&&Accepted.Top.Ink!=Accepted.Bottom.Ink&&Accepted.Main.Bold&&Accepted.Bottom.Italic,"标题三处分别保留字体、颜色和样式");
    }
}