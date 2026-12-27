using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;
using static PrismSnap.Kit;

namespace PrismSnap;

internal sealed partial class Preferences
{
    public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "棱镜截图");
    public string MediaToolsDirectory { get; set; } = "";
    public string Format { get; set; } = "png";
    public string Naming { get; set; } = "截图_{date}_{time}_{ms}";
    public int Quality { get; set; } = 95;
    public string Destination { get; set; } = "editor";
    public int Delay { get; set; }
    public int Width { get; set; } = 800;
    public int Height { get; set; } = 600;
    public int Interval { get; set; } = 5;
    public int Count { get; set; } = 10;
    public bool Cursor { get; set; }
    public bool Copy { get; set; }
    public bool AutoSave { get; set; }
    public bool AutoProject { get; set; }
    public string CompanionType { get; set; }="prism";
    public bool AutoFold { get; set; }
    public string BorderEffect { get; set; } = "";
    public bool Date { get; set; }
    public bool KeepTop { get; set; } = true;
    public bool StartHidden { get; set; }
    public bool Compact { get; set; }
    public string Watermark { get; set; } = "";
    public string[] Actions { get; set; } = { "window", "full", "scroll", "ocr", "pin", "rec" };
    public Dictionary<string, string> Keys { get; set; } = new()
    {
        ["rect"] = "Ctrl+Alt+A",
        ["window"] = "Ctrl+Alt+W",
        ["full"] = "Ctrl+Alt+F",
        ["scroll"] = "Ctrl+Alt+S",
        ["ocr"] = "Ctrl+Alt+T",
        ["pin"] = "Ctrl+Alt+P",
        ["last"] = "Ctrl+Alt+L",
        ["rec"] = "Ctrl+Alt+R",
        ["editor"] = "Ctrl+Alt+E",
        ["picker"] = "Ctrl+Alt+C",
        ["series-stop"]="Ctrl+Alt+End",
        ["series-pause"]="Ctrl+Alt+Home"
    };
    public double X { get; set; } = -99999;
    public double Y { get; set; } = -99999;
    public string DockScreen{get;set;}="";
    public double Across{get;set;}=.5;
    public double Down{get;set;}
    public List<string> Recent { get; set; } = new();
    public Dictionary<string, string> Spaces { get; set; } = Enumerable.Range(1,10).ToDictionary(i=>i==1?"默认工作区":"工作区 "+i,i=>"");
    public string Space { get; set; } = "默认工作区";
    public static Preferences Load()=>ProfileStore.Current.Load();
    public void Save()
    {
        if(!App.Testing)ProfileStore.Current.Save(this);
    }
    public string NewFile(string? folder=null,string? ext=null,int width=0,int height=0)
        =>Allocate(folder,ext,width,height,DateTime.Now);
}

internal sealed partial class App : Application
{
    internal static bool Testing;
    internal static ImageSource Mark = null!;
    internal Preferences P = new();
    internal Palette DockBar = null!;
    internal Desk? Desk;
    Forms.NotifyIcon? icon;
    readonly Dictionary<int, string> hotkeys = new();
    internal readonly List<string> Failed = new();
    bool busy;
    internal bool quitting;
    CancellationTokenSource? series;
    internal static readonly Dictionary<string, string> Names = new()
    {
        ["rect"] = "矩形区域",
        ["window"] = "窗口 / 对象",
        ["active"] = "活动窗口",
        ["full"] = "全部屏幕",
        ["monitor"] = "当前屏幕",
        ["workarea"] = "当前屏幕（排除任务栏）",
        ["scroll"] = "滚动长截图",
        ["free"] = "自由手绘",
        ["fixed"] = "固定尺寸",
        ["multi"] = "多窗口 / 菜单",
        ["last"] = "上次区域",
        ["ocr"] = "提取文字",
        ["pin"] = "截图贴屏",
        ["rec"] = "屏幕录制",
        ["video"] = "视频编辑",
        ["editor"] = "图片编辑器",
        ["picker"] = "屏幕取色",
        ["magnifier"] = "放大镜",
        ["ruler"] = "标尺",
        ["angle"] = "量角器",
        ["crosshair"] = "十字线",
        ["focus"] = "屏幕聚焦",
        ["interval"] = "连续定时截图",
        ["series-stop"]="停止自动截图",
        ["series-pause"]="暂停或恢复自动截图",["bar"]="激活悬浮栏",["paste"]="从剪贴板导入",["open"]="打开图片",["new"]="新建图片",["scan"]="扫描仪获取",["pdf"]="生成 PDF",["stitch"]="拼接图片",["lastfolder"]="上次使用的目录"
    };
    internal static readonly Dictionary<string, string> Dest = new()
    {
        ["editor"] = "编辑器",
        ["draw"] = "绘图窗口",
        ["copy"] = "剪贴板",
        ["save"] = "自动保存",
        ["as"] = "另存为",
        ["pin"] = "贴到屏幕",
        ["ocr"] = "文字识别",
        ["print"] = "打印",
        ["word"] = "Word",
        ["excel"] = "Excel",
        ["powerpoint"] = "PowerPoint",
        ["onenote"] = "OneNote",
        ["email"] = "邮件草稿",
        ["ftp"] = "FTP 上传",
        ["external"] = "外部编辑器"
    };
    internal static readonly string[] Tools = { "picker", "magnifier", "ruler", "angle", "crosshair", "focus" };
    internal static readonly string[] Captures = Names.Keys.TakeWhile(c=>c!="ocr").ToArray();
    internal static readonly string[] QuickButtons = Captures.Skip(1).Concat(new[] { "ocr", "pin", "rec", "interval", "open","new","paste","scan","stitch","pdf","lastfolder","video" }).Concat(Tools).ToArray();
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mod, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    internal IntPtr RecentWindow;
    IntPtr handle;
    internal bool HiddenForEditor;
    private void TrackActiveWindow()
    {
        var fg=GetForegroundWindow();GetWindowThreadProcessId(fg,out var pid);
        if(pid!=Environment.ProcessId&&fg!=IntPtr.Zero)RecentWindow=fg;
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length>=3&&args[0]=="--proof-forward"&&Guid.TryParseExact(args[1],"N",out var proof))
            return FileRelay.Forward(FileRelay.Paths(args.Skip(2)),"PrismSnap2.Test."+proof.ToString("N")).GetAwaiter().GetResult()?0:3;
        Testing = args.Length == 2 && args[0] is "--self-test" or "--language-test" or "--interop-test" or "--route-test" or "--studio-test" or "--area-test" or "--rich-test" or "--ocr-test" or "--layout-test" or "--touch-test" or "--shell-test" or "--page-test" or "--key-test" or "--history-test" or "--idle-test" or "--guide-test" or "--difference-test" or "--codec-test" or "--components-test" or "--self-test-live";
        string[] requested;
        try{requested=Testing?Array.Empty<string>():FileRelay.Paths(args);}
        catch(InvalidDataException ex){MessageBox.Show(ex.Message,"PrismSnap");return 2;}
        using var mutex = new Mutex(true, Testing ? null : @"Local\PrismSnap_App_2Release"+ProfileStore.Current.Instance, out bool first);
        if (!first && !Testing)
        {
            if(requested.Length>0){
                if(FileRelay.Forward(requested).GetAwaiter().GetResult())return 0;
                MessageBox.Show("正在运行的棱镜截图暂未接收文件。请打开编辑器并拖入文件。","PrismSnap");
                return 1;
            }
            try { using var show=EventWaitHandle.OpenExisting(@"Local\PrismSnap_Show_2Release"+ProfileStore.Current.Instance);show.Set(); } catch { }
            return 0;
        }
        using var evt = new EventWaitHandle(false, EventResetMode.AutoReset, Testing ? null : @"Local\PrismSnap_Show_2Release"+ProfileStore.Current.Instance);
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/PrismSnap;component/Theme.xaml", UriKind.Relative) });
        using var image = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
        Mark = Imaging.CreateBitmapSourceFromHIcon(image.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        Mark.Freeze();
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true; if (Testing) { File.AppendAllText(Path.Combine(args[1], "errors.txt"), e.Exception + "\n"); app.Shutdown(2); }
            else Warn(e.Exception.GetBaseException().Message);
        };
        FileRelay? relay=null;
        app.Startup += async (_, _) =>
        {
            if (!Testing) {app.P = Preferences.Load();System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();}
            app.ApplyProfile();
            UiLanguage.Change(CaptureLocale.Codes.Contains(app.P.Language)?app.P.Language:app.P.Language="zh-CN");
            app.DockBar = new Palette(app); app.MainWindow = app.DockBar;
            if (Testing) { await app.Test(args[1],args[0]); return; }
            app.handle = new WindowInteropHelper(app.DockBar).EnsureHandle();
            HwndSource.FromHwnd(app.handle)?.AddHook(app.Hook);
            app.Tray(image); app.Bind();app.DockBar.Build();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            timer.Tick += (_, _) =>
            {
                app.TrackActiveWindow();
                if (evt.WaitOne(0)) app.DockBar.Reveal();
            }; timer.Start();
            if (OpenBarWhenStarting(args,app.P.StartHidden)) app.DockBar.Reveal();
            relay=new FileRelay(paths=>app.Dispatcher.BeginInvoke(()=>app.OpenRequested(paths)));
            if (requested.Length>0) app.OpenRequested(requested);
            if(ProfileStore.Current.Status.Length>0)app.Notify(ProfileStore.Current.Status);
            else if (app.Failed.Count > 0) app.Notify("以下快捷键已被占用或格式有误，请在设置中调整。\n" + string.Join(" · ", app.Failed));
            else if(app.alternate.Count>0)app.Notify($"有 {app.alternate.Count} 组快捷键被占用，本次运行临时追加 Shift。区域截图为 {app.KeyOf("rect")}。");
        };
        app.Exit += (_, _) => { relay?.Dispose(); if (!Testing) { app.Unbind(); app.icon?.ContextMenuStrip?.Dispose();app.icon?.Dispose(); try { app.P.Save(); } catch { } } };
        int result=app.Run();
        if(Testing)File.AppendAllText(Path.Combine(args[1],"checks.txt"),"EXIT    "+result+"\n");
        return result;
    }
    void Tray(System.Drawing.Icon logo)
    {
        icon = new Forms.NotifyIcon { Icon = logo, Text = "棱镜截图  ·  PrismSnap", Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(TogglePalette); };
        icon.ContextMenuStrip=TrayMenu();
    }
    internal Action<string>? TestNotice {get;set;}
    internal void Notify(string msg)
    {
        if(Testing){TestNotice?.Invoke(msg);return;}
        icon?.ShowBalloonTip(2200, UiLanguage.Text("棱镜截图"), UiLanguage.Text(msg), Forms.ToolTipIcon.Info);
    }
    internal void Quit()
    {
        if (quitting) return;
        foreach (var win in Windows.OfType<Window>().Where(w => w is RecorderWindow or TimelineWindow).ToArray())
        {
            win.Close(); if (Windows.Cast<Window>().Contains(win)) return;
        }
        if (!Pinned.CanExit() || Desk != null && !Desk.CanExit()) return;
        Pinned.ClosingApplication();
        quitting = true; series?.Cancel();Snip.CloseTools(); Shutdown();
    }
    readonly Dictionary<string,string> alternate=new();
    internal string KeyOf(string cmd) => alternate.GetValueOrDefault(cmd,P.Keys.GetValueOrDefault(cmd, ""));
    internal void Unbind() { foreach (var id in hotkeys.Keys) UnregisterHotKey(handle, id); hotkeys.Clear();alternate.Clear(); }
    internal void Bind()
    {
        Unbind(); Failed.Clear(); int id = 810;
        // A temporarily reassigned shortcut must never take priority over an explicit one.
        // "Shift+Ctrl+Alt+F23" and "Ctrl+Alt+Shift+F23" denote the same native gesture.
        var reserved = new HashSet<string>();
        foreach(var pair in P.Keys){
            if(!Names.ContainsKey(pair.Key)||string.IsNullOrWhiteSpace(pair.Value)) continue;
            try { reserved.Add(BindingId(pair.Value)); } catch { /* reported once when binding */ }
        }
        var requested=new HashSet<string>();
        foreach (var (action, str) in P.Keys)
        {
            if (string.IsNullOrWhiteSpace(str)) continue;
            try
            {
                if(!Names.ContainsKey(action)||!requested.Add(BindingId(str)))throw new ArgumentException(str);
                var gesture=ParseShortcut(str);
                if(!RegisterHotKey(handle, ++id, 0x4000 | (uint)gesture.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(gesture.Key))){
                    var mod=gesture.Modifiers|ModifierKeys.Shift;
                    var replacement=FormatShortcut(new KeyGesture(gesture.Key,mod));
                    if(mod==gesture.Modifiers||reserved.Contains(BindingId(replacement))||
                        !RegisterHotKey(handle,id,0x4000|(uint)mod,(uint)KeyInterop.VirtualKeyFromKey(gesture.Key))) throw new Exception();
                    alternate[action]=replacement;
                }
                hotkeys.Add(id, action);
            }
            catch { Failed.Add(str); }
        }
    }
    IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == 0x312 && hotkeys.TryGetValue((int)wp, out var key))
        {
            handled = true; Dispatcher.BeginInvoke(() => {
                if(Keyboard.FocusedElement is TextBox{Tag:"gesture"} field&&field.IsKeyboardFocusWithin){field.Text=KeyOf(key);return;}
                if(key=="series-stop"){series?.Cancel();return;}
                if(key=="series-pause"){if(series!=null)paused=!paused;return;}
                Start(key);
            });
        }
        return IntPtr.Zero;
    }
    internal Desk Editor()
    {
        Desk ??= new Desk(this);
        if (DockBar.IsVisible) { HiddenForEditor = true; DockBar.Hide(); }
        if (Testing) { Desk.ShowActivated = false; Desk.Opacity = 0; Desk.ShowInTaskbar = false; }
        Desk.Show();
        if (Desk.WindowState == WindowState.Minimized) Desk.WindowState = WindowState.Normal;
        if (!Testing) Desk.Activate(); return Desk;
    }
    internal void Pin(BitmapSource b)
    {
        var win=new Pinned(b, x=>Editor().Add(x), x=>SaveAs(x), Images.Copy);
        if(Testing){win.Opacity=0;win.ShowActivated=false;win.ShowInTaskbar=false;}
        win.Show();
    }
    internal Func<Microsoft.Win32.SaveFileDialog,bool>? ImagePath {get;set;}
    internal bool SaveAs(BitmapSource b, Window? owner = null,Action<string>? done=null)
    {
        if(P.AdvancedSave){
            var studio=new ExportStudio(owner,P,b,P.Format,P.NewFile());
            if(studio.ShowDialog()!=true||studio.Saved==null)return false;
            Remember(studio.Saved);done?.Invoke(studio.Saved);return true;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = ImageCodec.Filter,
            FilterIndex = Math.Max(1, Array.IndexOf(ImageCodec.Types, P.Format) + 1),
            FileName = Path.GetFileNameWithoutExtension(P.NewFile()),
            InitialDirectory = P.OutputFolder,
            AddExtension = true
        };
        if (!(ImagePath?.Invoke(dlg)??dlg.ShowDialog(owner)==true)) return false;
        ImageCodec.Save(dlg.FileName,b,P);Remember(dlg.FileName);done?.Invoke(dlg.FileName);return true;
    }
    internal void Remember(string path)
    {
        if(!P.RememberFiles)return;
        P.LastDirectory=Path.GetDirectoryName(path)??P.LastDirectory;
        P.Recent.RemoveAll(x => x.Equals(path, StringComparison.OrdinalIgnoreCase));
        P.Recent.Insert(0, path); P.Recent = P.Recent.Take(24).ToList(); P.Save();
    }
    internal Func<string,bool,int,int,BitmapSource?>? TakeCard;
    internal void Start(string cmd)=>StartCommand(cmd,null);
    internal void EditorCapture(string cmd="rect")=>StartCommand(cmd,"editor");
    async void StartCommand(string cmd,string? destination)
    {
        if(Testing && ObserveStart is {} observe) { observe(cmd);return; }
        if (busy) { if (cmd == "interval") series?.Cancel();else if(Tools.Contains(cmd))Snip.TriggerTool(cmd);return; }
        switch(cmd){
            case "bar": DockBar.Reveal();DockBar.Activate();return;
            case "editor": Editor();return;
            case "open": Editor().OpenFiles();return;
            case "new": Editor().New();return;
            case "paste": Editor().Paste();return;
            case "scan": Editor().Scan();return;
            case "pdf": Editor().Batch(2);return;
            case "stitch": Editor().Batch(0);return;
            case "lastfolder": LastFolder();return;
        }
        if (cmd is "rec" or "video")
        {
            var existing = Windows.OfType<Window>().FirstOrDefault(w => cmd == "rec" ? w is RecorderWindow : w is TimelineWindow);
            if(existing!=null){
                existing.Show();
                if(existing.WindowState==WindowState.Minimized)existing.WindowState=WindowState.Normal;
                if(!Testing)existing.Activate();
                return;
            }
            var priorEditor=cmd=="rec"&&Desk?.IsVisible==true?Desk:null;
            var priorState=priorEditor?.WindowState;
            if(priorEditor!=null&&priorState!=WindowState.Minimized)priorEditor.WindowState=WindowState.Minimized;
            bool returnBar=cmd=="rec"&&P.HideWhileRecording&&DockBar.IsVisible;
            var studio=Studio.Open(DockBar, P.OutputFolder, async () =>
            {
                var vis = DockBar.IsVisible; DockBar.Hide();
                try { await Task.Delay(180); return await Snip.Region(); } finally { if (vis) DockBar.Reveal(); }
            }, cmd=="video",Testing);
            if(returnBar)DockBar.Hide();
            if(cmd=="rec")studio.Closed+=(_,_)=>{
                if(quitting)return;
                if(priorEditor!=null&&Desk==priorEditor&&priorEditor.IsVisible&&priorState.HasValue&&
                   priorEditor.WindowState==WindowState.Minimized&&priorState!=WindowState.Minimized)
                    priorEditor.WindowState=priorState.Value;
                if(returnBar&&(Desk?.IsVisible!=true||Desk.WindowState==WindowState.Minimized))DockBar.Reveal();
            };
            return;
        }
        if (cmd is "interval" or "reload-plan") {
            if(!await PreparePlan(cmd=="reload-plan")||quitting)return;
            cmd="interval";
        }
        busy = true;
        bool wasVisible = DockBar.IsVisible;
        var desk = Desk; bool showDesk = desk?.IsVisible == true && desk.WindowState != WindowState.Minimized;
        var target = GetForegroundWindow(); GetWindowThreadProcessId(target, out var pid); if (pid == Environment.ProcessId) target = RecentWindow;
        BitmapSource? result = null;
        try
        {
            DockBar.Hide();
            if (showDesk && !Tools.Contains(cmd)) desk!.Hide();
            if (!Testing&&cmd == "active" && target != IntPtr.Zero) SetForegroundWindow(target);
            await Task.Delay(195);
            if (Tools.Contains(cmd)) { await Snip.Utility(cmd); return; }
            if (P.Delay > 0&&cmd!="interval")
            {
                if(!await DelayBeforeCapture(Testing?()=>false:null))return;
                if (cmd == "active") target = GetForegroundWindow();
            }
            if (cmd == "interval") { await BeginPlan(); return; }
            string mode=cmd == "ocr" ? "rect" : cmd=="full"&&P.ActiveScreen?"monitor":cmd=="desktop-all"?"full":cmd;
            result = Testing&&TakeCard!=null?TakeCard(mode,P.Cursor,P.Width,P.Height):await Snip.Take(mode,P.Cursor,P.Width,P.Height,target);
        }
        catch (Exception e) { Warn(e.GetBaseException().Message); }
        finally
        {
            if (showDesk && Desk == desk && !desk!.IsVisible) desk.Show();
            if (wasVisible) DockBar.Reveal();
            busy = false;
        }
        if (result == null) return;
        int? capturedDpi=null;
        if(P.NaturalDpi&&Snip.LastBounds is {} targetArea){
            var center=new System.Drawing.Point(targetArea.Left+targetArea.Width/2,targetArea.Top+targetArea.Height/2);
            capturedDpi=DisplayArea.ScaleAt(center,96);
        }
        await OutputTo(result,cmd is "ocr" or "pin" ? cmd : destination??P.Destination,capturedDpi);
    }
    internal Action PlayChime=()=>System.Media.SystemSounds.Asterisk.Play();
    internal async Task OutputTo(BitmapSource result,string destination,int? capturedDpi=null)
    {
        if(P.Chime)PlayChime();
        try
        {
            if (destination == "ocr") { await OcrStudio.Open(null, result); return; }
            result = Images.WithResolution(Decorate(result),P.NaturalDpi?(capturedDpi??96*VisualTreeHelper.GetDpi(DockBar).DpiScaleX):P.Dpi);
            if(P.AskBeforeOutput&&!Review(result,destination))return;
            if(P.EditFirst&&CanEditFirst(destination)){Editor().AddForOutput(result,destination);return;}
            DeliverExtras(result,destination);
            switch (destination)
            {
                case "editor": case "draw": var surface=Editor();surface.Add(result);if(destination=="draw"||P.DrawImmediately)surface.Draw();break;
                case "copy": Notify("截图已复制"); break;
                case "save": break;
                case "pin": Pin(result); break;
                case "as": if (!SaveAs(result)) Editor().Add(result); break;
                case "print": PrintDelivery(null,result);break;
                default: Send.To(null, destination, result); break;
            }
        }
        catch (Exception e) { Editor().Add(result); Warn("输出失败，截图已保留在编辑器中。\n" + e.GetBaseException().Message); }
    }
    BitmapSource Decorate(BitmapSource b)
    {
        if(P.CaptionText!="")b=OverlayText(b,P.CaptionText,P.CaptionSize,P.CaptionColor,P.CaptionPosition,P.CaptionShadow);
        if(P.Watermark!="")b=Images.Stamp(b,P.Watermark);
        if(P.Date)b=OverlayText(b,DateTime.Now.ToString(P.StampTemplate),P.StampSize,P.StampColor,P.StampPosition,P.StampShadow);
        if (P.BorderEffect != "") { var a = new Artboard(b); a.Run(P.BorderEffect); b = a.Render(); }
        if(P.Heading.Auto)
        {
            if(P.Heading.HeaderOnly||Testing)b=Artboard.AddTitle(b,P.Heading,DateTime.Now);
            else CaptureCaption(null,b,P.Heading,(changed,image)=>{P.Heading=changed;P.Save();b=image;}).ShowDialog();
        }
        if(P.Trim.Auto)b=Artboard.TrimImage(b,P.Trim);
        return b;
    }
    internal async Task<bool> DelayBeforeCapture(Func<bool>? cancelRequested=null)
    {
        if(P.Delay<=0)return true;
        bool ok=await Countdown(P.Delay,cancelRequested);
        if(P.ResetDelay&&ok){P.Delay=0;P.Save();DockBar.Build();}
        return ok;
    }
    async Task<bool> Countdown(int seconds,Func<bool>? cancelRequested)
    {
        var label = T("", 14, "White", true);
        var area = SystemParameters.WorkArea;
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Top = area.Top + 25,
            Left = area.Left + Math.Max(0, area.Width / 2 - 105)
        };
        bool cancel = false;
        var close = Btn(Glyph("close", 16, "White"), () => cancel = true, "flat", "取消截图");
        win.Content = Box(Row(label.Space(9, 0, 8), close), "#F0163237", 10, 6, false);
        try
        {
            if(Testing)win.Opacity=0;
            if(P.CountdownVisible)win.Show();
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < seconds)
            {
                label.Text = $"{Math.Ceiling(seconds - timer.Elapsed.TotalSeconds)} 秒后截图    ·    Esc 取消";
                if (cancel || (cancelRequested?.Invoke()??Desktop.GetAsyncKeyState(0x1B)<0) || P.CountdownVisible&&!win.IsVisible) return false;
                await Task.Delay(50);
            }
        }
        finally { win.Close(); }
        await Task.Delay(140); return true;
    }
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr handle, uint flag);
}


