using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using static PrismSnap.Kit;

namespace PrismSnap;

internal sealed partial class Preferences
{
    public bool BarShade {get;set;}=true;
    public bool HideWhileRecording {get;set;}=true;
    public bool FoldOnDoubleClick {get;set;}
    public bool MatchWidth {get;set;}=true;
    public int HandleWidth {get;set;}=102;
    public int HandleHeight {get;set;}=6;
    public int RevealDelay {get;set;}=135;
    public string HandleColor {get;set;}="#187668";
    public bool MinForLocation {get;set;}
    public bool HideCaptureButton {get;set;}
    public bool HighlightTab {get;set;}=true;
    public bool RightDrag {get;set;}=true;
    public bool ConfirmClose {get;set;}=true;
    public bool AltCloseSilent {get;set;}
    public bool MoveRequiresAlt {get;set;}=true;
    public int GripCount {get;set;}=8;
    public int WorkspaceCount {get;set;}=10;
    public bool ShowCanvasHandles {get;set;}=true;
    public bool UseTiny {get;set;}=true;
    public string LastDirectory {get;set;}="";
    public string OutputFolder=>FilePattern.DirectoryName(Folder,DateTime.Now,Space);
    internal IEnumerable<string> VisibleSpaces=>Spaces.Keys.Where((name,index)=>index<WorkspaceCount||name==Space);
}

internal sealed partial class Palette
{
    object? normalSurface;
    double normalLeft;
    readonly DispatcherTimer revealTimer=new();
    void EnableFold()
    {
        revealTimer.Tick+=(_,_)=>{revealTimer.Stop();if(folded&&IsMouseOver)Unfold();};
        MouseEnter+=(_,_)=>{if(folded){revealTimer.Interval=TimeSpan.FromMilliseconds(Math.Clamp(P.RevealDelay,1,5000));revealTimer.Start();}};
        MouseLeave+=(_,_)=>revealTimer.Stop();
    }
    internal void FoldNow()
    {
        if(folded)return;
        var work=Area;
        var width=P.MatchWidth?Math.Max(80,ActualWidth-26):P.HandleWidth;
        var mark=Box(T(""),P.HandleColor,Math.Min(6,P.HandleHeight/2d),0,false);
        mark.Width=Math.Clamp(width,35,Math.Max(35,work.Width));mark.Height=Math.Clamp(P.HandleHeight,3,36);mark.Cursor=Cursors.Hand;
        mark.ToolTip="显示棱镜截图";mark.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;Unfold();};
        folded=true;normalSurface=Content;normalLeft=Left;
        Left=Math.Clamp(Left+(ActualWidth-mark.Width)/2,work.Left,Math.Max(work.Left,work.Right-mark.Width));Top=work.Top;
        Content=mark;
    }
    internal void Unfold()
    {
        revealTimer.Stop();
        if(!folded)return;
        folded=false;Content=normalSurface;normalSurface=null;Left=normalLeft;Top=Area.Top-10;
    }
    internal static Point Anchor(Rect area,Size size,int side)
    {
        double x=side switch{0 or 2=>area.Left,1 or 3=>Math.Max(area.Left,area.Right-size.Width),_=>area.Left+Math.Max(0,(area.Width-size.Width)*.5)};
        return new Point(x,side is 2 or 3?Math.Max(area.Top,area.Bottom-size.Height):area.Top);
    }
    internal void PlaceAt(int side)
    {
        Unfold();UpdateLayout();
        var pt=Anchor(Area,new Size(ActualWidth,ActualHeight),side);
        Left=pt.X;Top=pt.Y;RememberPosition();
    }
    MenuItem PositionMenu()
    {
        var menu=new MenuItem{Header="悬浮栏位置"};
        int i=0;foreach(string text in new[]{"左上角","右上角","左下角","右下角","顶部居中"}){
            int side=i++;menu.Items.Add(Item(text,()=>PlaceAt(side)));
        }
        if(System.Windows.Forms.Screen.AllScreens.Length>1){
            menu.Items.Add(new Separator());
            int index=0;
            foreach(var screen in System.Windows.Forms.Screen.AllScreens){
                string text=$"移到显示器 {++index}    {screen.Bounds.Width} × {screen.Bounds.Height}";
                menu.Items.Add(Item(text,()=>{Unfold();DisplayArea.Relocate(this,screen,new Point(.5,0));RememberPosition();}));
            }
        }
        menu.Items.Add(Item("恢复初始位置",()=>{Unfold();UpdateLayout();Center();RememberPosition();}));
        menu.Items.Add(Item("靠近顶部自动收起",()=>{P.AutoFold=!P.AutoFold;Build();P.Save();},"",P.AutoFold));
        menu.Items.Add(Item("立即收起到顶部",FoldNow));return menu;
    }
    MenuItem SkinMenu()
    {
        var menu=new MenuItem{Header="悬浮栏配色"};
        foreach(var (name,color) in Surfaces)
            menu.Items.Add(Item(name,()=>{P.Theme=name;P.BarColor=color;Build();P.Save();},"",P.Theme==name));
        menu.Items.Add(Item("自选颜色…",()=>{
            var chosen=SelectColor(P.BarColor);
            if(chosen==null)return;
            P.Theme="自选颜色";P.BarColor=chosen;Build();P.Save();
        },"",P.Theme=="自选颜色"));return menu;
    }
    internal object[] Menu()=>P.Localize(new object[]{
        Item("打开图片编辑器",()=>app.Start("editor"),app.KeyOf("editor")),Item("新建图片…",()=>app.Editor().New()),
        Item("打开文件…",()=>app.Editor().OpenFiles()),Item("从剪贴板导入",()=>app.Start("paste"),app.KeyOf("paste")),app.RecentMenu(),
        Item("打开上次使用的目录",app.LastFolder),Item("打开保存目录",app.OpenFolder),"",
        Item("录屏与剪辑",()=>app.Start("rec"),app.KeyOf("rec")),Item("扫描仪获取…",()=>app.Editor().Scan()),Item("生成多页 PDF…",()=>app.Editor().Batch(2)),Item("拼接图片…",()=>app.Editor().Batch(0)),"",
        Item("保持置顶",()=>{P.KeepTop=!P.KeepTop;Build();P.Save();},"",P.KeepTop),Item("紧凑模式",()=>{P.Compact=!P.Compact;Build();P.Save();},"",P.Compact),
        PositionMenu(),SkinMenu(),LanguageList(),Item("设置与快捷键…",()=>app.Settings(this)),"",
        Item("使用帮助",()=>app.Help(this),"F1"),Item("保存离线教程…",()=>app.ExportGuide(this)),Item("关于棱镜截图",()=>app.About(this)),Item("隐藏到托盘",Hide),Item("退出棱镜截图",app.Quit)});
}

internal sealed partial class App
{
    internal void LastFolder()
    {
        if(!Directory.Exists(P.LastDirectory)){OpenFolder();return;}
        Explore(P.LastDirectory);
    }
    internal MenuItem RecentMenu()
    {
        var menu=new MenuItem{Header="最近打开的文件"};
        foreach(var file in P.Recent.Where(File.Exists)){
            var item=Item(Path.GetFileName(file),()=>Editor().OpenPaths(new[]{file}));item.ToolTip=file;menu.Items.Add(item);
        }
        menu.IsEnabled=menu.Items.Count>0;
        if(menu.IsEnabled){menu.Items.Add(new Separator());menu.Items.Add(Item("全部打开",()=>Editor().OpenPaths(P.Recent.Where(File.Exists).ToArray())));
            menu.Items.Add(Item("清空记录",()=>{P.Recent.Clear();P.Save();Desk?.ApplyProfile();}));}
        return menu;
    }
    internal static bool CanEditFirst(string? target)=>target is not (null or "editor" or "draw" or "pin" or "ocr");
    MenuItem EditFirstItem(string target)
    {
        bool enabled=CanEditFirst(target);
        var entry=Item("先编辑后输出",()=>{if(enabled){P.EditFirst=!P.EditFirst;P.Save();}},"",enabled&&P.EditFirst);
        entry.IsEnabled=enabled;return entry;
    }
    internal object[] Extras(string? destination=null)=>new object[]{
        Item("包含鼠标指针",()=>{P.Cursor=!P.Cursor;P.Save();},"",P.Cursor),
        Item("同时复制",()=>{P.Copy=!P.Copy;P.Save();},"",P.Copy),Item("同时保存",()=>{P.AutoSave=!P.AutoSave;P.Save();},"",P.AutoSave),
        Item("自动添加图外标题",()=>{P.Heading.Auto=!P.Heading.Auto;P.Save();},"",P.Heading.Auto),
        Item("自动处理边缘与水印",()=>{P.Trim.Auto=!P.Trim.Auto;P.Save();},"",P.Trim.Auto),
        Item("自动加日期时间",()=>{P.Date=!P.Date;P.Save();},"",P.Date),Item("输出前预览",()=>{P.AskBeforeOutput=!P.AskBeforeOutput;P.Save();},"",P.AskBeforeOutput),
        EditFirstItem(destination??P.Destination),"",
        Item("设置图外标题…",()=>DecorationOptions(DockBar,true)),Item("设置边缘与水印…",()=>DecorationOptions(DockBar,false)),Item("输出设置…",()=>Settings(DockBar))
    };
    internal MenuItem ExtraMenu(string? destination=null)
    {
        var menu=new MenuItem{Header="捕捉与输出选项"};
        foreach(var item in Extras(destination))menu.Items.Add(item is string?new Separator():item);return menu;
    }
    internal void About(Window owner)
    {
        var info=Col(Row(Logo(44),Col(T("棱镜截图",22,Ink,true),T("PrismSnap    2.0    /    Windows x64",13,Muted)).Space(16)),
            T("屏幕捕捉、图片标注与视频制作",15,Teal,true).Space(0,22),
            T("图像处理使用 Magick.NET，音频使用 NAudio。\n视频转换使用本机 FFmpeg。",13,Muted).Space(0,11)).Space(24,22,24,19);
        var d=Dialog(owner,"关于",488,info);
        var actions=new WrapPanel();
        actions.Children.Add(Btn("使用帮助",()=>Help(d)));
        actions.Children.Add(Btn("组件检查",()=>new ComponentPanel(this,d).View.ShowDialog()).Space(5));
        actions.Children.Add(Btn("打开程序目录",()=>Explore(AppContext.BaseDirectory)).Space(5));
        actions.Children.Add(Btn("关闭",d.Close,"primary").Space(8));
        info.Children.Add(actions.Space(0,20));d.ShowDialog();
    }
    Func<Action?> DesktopPanel(Action<string,UIElement> add,Dictionary<string,Action> resets)
    {
        var shade=Toggle("显示阴影",P.BarShade);var record=Toggle("打开录屏时隐藏悬浮栏",P.HideWhileRecording);
        var dbl=Toggle("双击标志收起到顶部",P.FoldOnDoubleClick);var match=Toggle("与悬浮栏同宽",P.MatchWidth);
        var width=Field(P.HandleWidth);var height=Field(P.HandleHeight);var delay=Field(P.RevealDelay);
        var color=Field(P.HandleColor,102);width.IsEnabled=!P.MatchWidth;match.Click+=(_,_)=>width.IsEnabled=!IsOn(match);
        var location=Toggle("按 W 打开文件位置后最小化",P.MinForLocation);
        var cap=Toggle("在菜单栏显示截图按钮",!P.HideCaptureButton);
        var highlight=Toggle("突出显示当前标签",P.HighlightTab);
        var move=Toggle("拖动选区图像，Alt 仅移框",P.MoveRequiresAlt);
        var right=Toggle("允许右键拖动标签到工作区",P.RightDrag);
        var prompt=Toggle("关闭时提示保存更改",P.ConfirmClose);
        var silent=Toggle("Alt 关闭标签时丢弃未存更改",P.AltCloseSilent);
        var handles=Choice(new[]{"仅限四角","四角及四边"},P.GripCount==4?0:1);
        var grip=Toggle("图像边缘显示画布手柄",P.ShowCanvasHandles);
        var tiny=Toggle("允许 5 × 5 像素及更小的选区",P.UseTiny);
        var wcount=Choice(Enumerable.Range(1,10).Select(i=>i+" 个").ToArray(),Math.Clamp(P.WorkspaceCount-1,0,9));
        void Demo(){
            if(!Range(width,35,2500,out var w)||!Range(height,3,36,out var h))return;
            try{
                var view=Box(T(""),color.Text,3,0,false);view.Width=IsOn(match)?350:Math.Min(410,w);view.Height=h;
                var panel=Col(T("将鼠标移至色条上方以重新展开。",14,Ink,true),view.Space(0,17,0,6)).Space(16,20,16,20);
                var win=Dialog(Window.GetWindow(color),"隐藏后的提示条",468,panel);
                panel.Children.Add(Btn("关闭",win.Close).Space(0,10));win.ShowDialog();
            }catch{Warn("请检查提示条颜色。");}
        }
        var restore=Btn("重置提示条",()=>{width.Text="102";height.Text="6";delay.Text="135";color.Text="#187668";match.IsChecked=true;width.IsEnabled=false;});
        add("交互",Col(T("悬浮栏与收起提示条",15,Ink,true),Row(shade,record),dbl,Setting("宽度",width,match.Space(12)),Setting("高度",height,T("px").Space(12)),
            Setting("展开延迟",delay,T("毫秒").Space(12)),Setting("提示条颜色",ChooseColorField(color)),Row(Btn("预览",Demo),restore),
            T("工作区与选择",15,Ink,true).Space(0,12,0,6),Setting("常用工作区",wcount),right,Row(cap,highlight),location,Setting("选区手柄",handles),Row(move,grip),tiny,
            T("关闭标签",15,Ink,true).Space(0,13,0,5),prompt,silent,
            T("关闭保存提示会直接丢弃未保存的更改。",12,"#A34C2E")));
        resets["交互"]=()=>{
            var d=new Preferences();
            shade.IsChecked=d.BarShade;record.IsChecked=d.HideWhileRecording;dbl.IsChecked=d.FoldOnDoubleClick;match.IsChecked=d.MatchWidth;
            width.IsEnabled=!d.MatchWidth;width.Text=d.HandleWidth.ToString();height.Text=d.HandleHeight.ToString();delay.Text=d.RevealDelay.ToString();color.Text=d.HandleColor;
            location.IsChecked=d.MinForLocation;cap.IsChecked=!d.HideCaptureButton;highlight.IsChecked=d.HighlightTab;move.IsChecked=d.MoveRequiresAlt;right.IsChecked=d.RightDrag;
            prompt.IsChecked=d.ConfirmClose;silent.IsChecked=d.AltCloseSilent;handles.SelectedIndex=d.GripCount==4?0:1;grip.IsChecked=d.ShowCanvasHandles;
            tiny.IsChecked=d.UseTiny;wcount.SelectedIndex=d.WorkspaceCount-1;
        };
        return ()=>{
            if(!Range(width,35,2500,out int w)||!Range(height,3,36,out int h)||!Range(delay,0,5000,out int ms))return null;
            try{_=B(color.Text);}catch{Warn("请检查提示条颜色。");return null;}
            return ()=>{
            P.WorkspaceCount=wcount.SelectedIndex+1;P.ShowCanvasHandles=IsOn(grip);P.GripCount=handles.SelectedIndex==0?4:8;P.UseTiny=IsOn(tiny);
            P.MoveRequiresAlt=IsOn(move);P.MinForLocation=IsOn(location);P.RightDrag=IsOn(right);P.HideCaptureButton=!IsOn(cap);
            P.AltCloseSilent=IsOn(silent);P.ConfirmClose=IsOn(prompt);P.HighlightTab=IsOn(highlight);
            P.HandleWidth=w;P.HandleHeight=h;P.RevealDelay=ms;P.HandleColor=color.Text;P.BarShade=IsOn(shade);P.HideWhileRecording=IsOn(record);P.FoldOnDoubleClick=IsOn(dbl);P.MatchWidth=IsOn(match);};
        };
    }
}
