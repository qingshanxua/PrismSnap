using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Collections.Generic;
using static PrismSnap.Kit;
using Forms = System.Windows.Forms;

namespace PrismSnap;

internal sealed partial class Palette : Window
{
    readonly App app;
    readonly System.Windows.Threading.DispatcherTimer foldTimer = new() { Interval = TimeSpan.FromMilliseconds(1100) };
    bool folded;
    Preferences P => app.P;
    internal Palette(App app)
    {
        this.app = app; Title = "棱镜截图  ·  PrismSnap"; Icon = App.Mark;
        AllowDrop = true;
        Drop += (_, e) => e.Handled=OpenDrop(e.Data,Desk.KeepWorkspace(e.KeyStates));
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; ShowInTaskbar = false; ShowActivated = false;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"); UseLayoutRounding = true;
        Loaded += (_, _) =>
        {
            if (P.DockScreen.Length>0&&Forms.Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==P.DockScreen) is {} selected&&
                DisplayArea.Relocate(this,selected,new Point(P.Across,P.Down)))return;
            if (P.X > -80000 && Forms.Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(
                new System.Drawing.Rectangle((int)(P.X * VisualTreeHelper.GetDpi(this).DpiScaleX), (int)(P.Y * VisualTreeHelper.GetDpi(this).DpiScaleY), 60, 50))))
            {
                Left = P.X; Top = P.Y;
            }
            else Center();
        };
        Closing += (_, e) => { if (!app.quitting && !App.Testing) { e.Cancel = true; CloseBar(()=>Dispatcher.BeginInvoke(app.Quit)); } };
        EnableFold();PreviewKeyDown+=(_,e)=>{if(e.Key==Key.F1){e.Handled=true;app.Help(this);}};
        foldTimer.Tick += (_, _) =>
        {
            if (!P.AutoFold || folded || !IsVisible || IsMouseOver || Mouse.LeftButton == MouseButtonState.Pressed || OwnedWindows.Count > 0) return;
            if (Top < Area.Top - 16 || Top > Area.Top + 8) return;
            FoldNow();
        };
        IsVisibleChanged += (_, _) => { if (IsVisible && P.AutoFold) foldTimer.Start(); else foldTimer.Stop(); };
        PreviewMouseRightButtonUp += (_, _) => Popup(this, Menu());
        Build();
    }
    Rect Area=>DisplayArea.For(this);
    void RememberPosition(){
        P.X=Left;P.Y=Top;
        var hwnd=new WindowInteropHelper(this).Handle;
        if(hwnd!=IntPtr.Zero){
            var screen=Forms.Screen.FromHandle(hwnd);
            var pos=PointToScreen(new Point());var dpi=VisualTreeHelper.GetDpi(this);
            var fraction=DisplayArea.Fraction(DisplayArea.FromPixels(screen.WorkingArea,1),
                new Size(ActualWidth*dpi.DpiScaleX,ActualHeight*dpi.DpiScaleY),pos);
            P.DockScreen=screen.DeviceName;P.Across=fraction.X;P.Down=fraction.Y;
        }
        P.Save();
    }
    void Center() { var area=Area;Left = area.Left + Math.Max(0, (area.Width - ActualWidth) / 2); Top = area.Top + 28; }
    internal void CloseBar(Action quit)
    {
        if(P.BarAction=="quit")quit();else Hide();
    }
    internal bool OpenDrop(IDataObject data,bool? keepCurrent=null)
    {
        if(data.GetData(DataFormats.FileDrop) is not string[] paths||paths.Length==0)return false;
        if(P.DropAction==2){
            foreach(var f in paths){
                try{app.Pin(f.EndsWith(".prism",StringComparison.OrdinalIgnoreCase)?Artboard.LoadProject(f).Render():Images.Load(f));}
                catch(Exception ex){Warn(System.IO.Path.GetFileName(f)+"\n"+ex.GetBaseException().Message);}
            }
        }else{
            var editor=app.Editor();int before=editor.Docs.Count;
            editor.OpenPaths(paths,keepCurrent);if(P.DropAction==1&&editor.Docs.Count>before)editor.Preview();
        }
        return true;
    }
    internal bool IsRetracted=>folded;
    public void Reveal() { Unfold(); Show(); if (new WindowInteropHelper(this).Handle != IntPtr.Zero && !DesktopIntersects()) Center(); }
    bool DesktopIntersects()
    {
        var pt = PointToScreen(new Point(35, 32)); return Forms.Screen.AllScreens.Any(s => s.WorkingArea.Contains((int)pt.X, (int)pt.Y));
    }
    internal void Build()
    {
        Unfold(); Topmost = P.KeepTop;
        if (P.AutoFold && IsVisible) foldTimer.Start(); else foldTimer.Stop();
        var ink=new BarInk(P.BarColor);
        var brand = Row(Logo(22), T(P.Language=="zh-CN"?"棱镜截图":"PrismSnap", 13, ink.Label, true).Space(7));
        var title = new DockPanel();
        void Right(UIElement c) { DockPanel.SetDock(c, Dock.Right); title.Children.Add(c); }
        Right(Btn(Glyph("min", 16, ink.Auxiliary), Hide, "flat", "隐藏到托盘").Space(3));
        if(P.BarAction=="quit")Right(Btn(Glyph("close",14,ink.Auxiliary),app.Quit,"flat","退出"));
        Right(Dropdown(Glyph("settings", 17, ink.Auxiliary), Menu, "flat", "设置和退出"));
        Right(Dropdown(Row(Glyph("timer", 15, ink.Auxiliary), T(P.Delay == 0 ? P.L("delay","无延迟") : P.Delay + (P.Language=="zh-CN"?" 秒":" s"), 12, ink.Auxiliary).Space(5)), () => app.DelayItems(), "flat", "设置截图延迟"));
        Right(Dropdown(Row(T(P.L("output","输出到"), 12, ink.Auxiliary), T(P.L(P.Destination,App.Dest[P.Destination]), 12, ink.Accent, true).Space(6), Glyph("down", 14, ink.Accent).Space(3)), app.OutputItems, "flat", "选择截图去向"));
        brand.Cursor = Cursors.SizeAll;
        var drag = Box(brand.Space(8), "Transparent", 0, 0, false); drag.Cursor = Cursors.SizeAll;
        drag.MouseLeftButtonDown += (_, e) =>
        {
            if(e.ClickCount==2){if(P.FoldOnDoubleClick)FoldNow();else app.Start("editor");}
            else
            {
                DragMove(); if (P.AutoFold && Math.Abs(Top - Area.Top) < 22) Top = Area.Top - 10;
                RememberPosition();
            }
        };
        title.Children.Add(drag);
        var main = Row();
        var actions=new List<FrameworkElement>{main};
        var utility=Row();
        var start = Btn(P.Compact ? Glyph("rect", 21, "White") : Label("rect", P.L("rect","区域截图"), "White", 20), () => app.Start("rect"), "primary", P.L("rect","矩形区域")+"  " + app.KeyOf("rect"));
        start.Name="RegionCapture";start.Padding = new Thickness(10, 9, 9, 9);
        var more = Dropdown(Glyph("down", 15, "White"), app.CaptureItems, "primary", "所有截取方式"); more.Name="MoreCaptures";more.Padding = new Thickness(3, 9, 4, 9);
        start.Height = more.Height = P.Compact ? 36 : 49;
        main.Children.Add(start); main.Children.Add(more.Space(2, 0, 4));
        var names = new Dictionary<string, string> { { "window", "窗口" }, { "full", "全屏" }, { "monitor", "单屏" }, { "workarea", "去任务栏" }, { "free", "手绘" }, { "fixed", "定宽" }, { "multi", "多窗" }, { "active", "活动" }, { "scroll", "长截图" }, { "ocr", "识文字" }, { "pin", "贴图" }, { "rec", "录屏" }, { "tools", "工具" }, { "editor", "编辑器" }, { "last", "重复" } };
        foreach(var kv in new Dictionary<string,string>{{"open","打开"},{"new","新建"},{"paste","粘贴"},{"interval","定时"},{"picker","取色"},{"ruler","标尺"},{"angle","量角器"},{"magnifier","放大镜"},{"crosshair","十字线"},{"focus","聚焦"},{"scan","扫描"},{"pdf","PDF"},{"stitch","拼图"},{"lastfolder","目录"},{"video","剪辑"}})names[kv.Key]=kv.Value;
        foreach (string cmd in P.Actions.Where(names.ContainsKey).Append("tools").Append("editor").Distinct())
        {
            string color = ink.Icon(cmd);
            var icon = Glyph(cmd, 21, color); icon.HorizontalAlignment = HorizontalAlignment.Center;
            var label = T(P.L(cmd,names[cmd]), 11.5, ink.Label); label.HorizontalAlignment = HorizontalAlignment.Center;
            UIElement face = P.Compact ? icon : Col(icon, label.Space(0, 3));
            label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            string tip = P.L(cmd,App.Names.GetValueOrDefault(cmd, "更多工具")) + "  " + app.KeyOf(cmd);
            if(cmd=="full"&&P.ActiveScreen)tip=P.Caption(app.CaptureTitle(cmd))+"  "+app.KeyOf(cmd);
            var b = cmd == "tools" ? Dropdown(face, app.ToolItems, "flat", tip) : Btn(face, () => app.Start(cmd), "flat", tip);
            b.Width = P.Compact ? 39 : Math.Max(52,Math.Ceiling(label.DesiredSize.Width+15)); b.Height = P.Compact ? 36 : 51; b.Padding = new Thickness(2);
            b.Name="Capture_"+cmd;
            if(cmd is "tools" or "editor"){
                if(cmd=="tools"&&!P.Compact){var divider=Rule(29);divider.Background=B(ink.Rule);utility.Children.Add(divider);}
                utility.Children.Add(b);
            }else actions.Add(b);
        }
        actions.Add(utility);
        double scale=Math.Clamp(P.BarScale,70,200)/100.0;
        var rows=ButtonRows(actions,Math.Max(320,Area.Width-28)/scale-34);
        var card = Box(Col(title, rows.Space(2, 6, 2, 3)), ink.Surface, 14, 9);
        card.Name="CaptureCard";
        if(ink.Dark)card.BorderBrush=B(ink.Rule);
        card.LayoutTransform=new ScaleTransform(scale,scale);
        if(P.BarShade)card.Effect = new DropShadowEffect { ShadowDepth = 3, Direction = 270, Color = Color.FromRgb(9, 42, 48), BlurRadius = 16, Opacity = .23 };
        var view = new Viewbox { StretchDirection = StretchDirection.DownOnly, MaxWidth = Math.Max(320, Area.Width - 28), Child = card };
        Content = view.Space(13, 11, 13, 15);
    }
}
internal sealed partial class App
{
    internal void OpenFolder()
    {
        System.IO.Directory.CreateDirectory(P.OutputFolder);
        Explore(P.OutputFolder);
    }
    internal MenuItem DelayMenu()
    {
        var item=new MenuItem{Header="截图延迟",InputGestureText=P.Delay==0?P.L("delay","无延迟"):P.Delay+" s"};
        foreach(var choice in DelayItems())item.Items.Add(choice);
        return item;
    }
    internal object[] CaptureItems()=>CaptureItems(false);
    internal object[] EditorCaptureItems()=>CaptureItems(true);
    object[] CaptureItems(bool inDesk) => P.Localize((P.ActiveScreen?Captures.Append("desktop-all"):Captures).Select(c => (object)Item(c == "fixed" ? $"固定区域   {P.Width} × {P.Height}" : CaptureTitle(c), () => {if(inDesk)EditorCapture(c);else Start(c);}, inDesk?(c=="rect"?"Q":""):KeyOf(c)))
        .Concat(new object[] { "", DelayMenu(), Item("连续定时截图…", () => Start("interval")), Item("管理固定尺寸…",()=>FixedChoice(new System.Drawing.Size(P.Width,P.Height))),Item("固定尺寸和延迟…", () => Settings(DockBar)),ExtraMenu(inDesk?"editor":null) }).ToArray());
    internal object[] DelayItems() => new[] {0,1,2,3,4,5,6,7,8,9,10,15,30}.Select(d => (object)Item(d == 0 ? P.L("delay","无延迟") : d + (P.Language=="zh-CN"?" 秒":" s"), () => { P.Delay = d; P.Save(); DockBar.Build(); }, "", P.Delay == d)).Append(Item("捕捉后清零",()=>{P.ResetDelay=!P.ResetDelay;P.Save();},"",P.ResetDelay)).ToArray();
    internal object[] ToolItems() => P.Localize(Tools.Select(t => (object)Item(Names[t], () => Start(t), KeyOf(t))).Concat(new object[]{"",
        Item("连续定时截图…",()=>Start("interval")),Item("视频剪辑与转换…",()=>Start("video")),Item("扫描仪获取…",()=>Start("scan")),
        Item("图片拼接与 PDF…",()=>Start("stitch")),Item("从剪贴板贴图",PastePin),Item("贴图选项…",PinOptions),Item("排列所有贴图",()=>Pinned.ArrangePins()),Item("恢复所有贴图",Pinned.RestorePins),"",Item("设置与快捷键",()=>Settings(DockBar)),Item("使用帮助",()=>Help(Desk?.IsVisible==true?Desk:DockBar),"F1"),Item("保存离线教程…",()=>ExportGuide(Desk?.IsVisible==true?Desk:DockBar)),Item("关于棱镜截图",()=>About(Desk?.IsVisible==true?Desk:DockBar))}).ToArray());
    internal object[] OutputItems() => P.Localize(Dest.Select(d => (object)Item(d.Value, () => UseDestination(d.Key), "", P.Destination == d.Key))
        .Concat(new object[] { "", ExtraMenu(), Item("输出设置…", () => Settings(DockBar)) }).ToArray());
}

