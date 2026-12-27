using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Forms = System.Windows.Forms;

namespace PrismSnap;

public static class Studio
{
    internal static Func<Window,MediaInfo,MediaInfo?>? ChooseCanvas{get;set;}
    internal static Func<Window,System.Windows.Media.Imaging.BitmapSource,string,string?>? ExportFrame{get;set;}
    internal static Func<string?>? ScreenColor{get;set;}
    internal static Func<string,int,int,Task<Rect?>>? SelectArea{get;set;}
    internal static RecordingPrefs Preferences=new();
    internal static Func<Window,System.Windows.Media.Imaging.BitmapSource,MovieOverlay?,MovieOverlay?>? EditDrawing{get;set;}
    internal static Action<RecordingPrefs>? Save{get;set;}
    internal static Action<Window,string>? Draft{get;set;}
    public static Window Open(Window? owner, string folder, Func<Task<Rect?>> selectRegion, bool edit = false, bool silent = false)
    {
        Window window = edit ? new TimelineWindow(folder) : new RecorderWindow(folder, selectRegion, owner);
        if(silent){window.ShowInTaskbar=false;window.Opacity=0;window.ShowActivated=false;}
        window.Show();
        if(!silent)window.Activate();return window;
    }
}

public partial class RecorderWindow : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr handle, int index, int value);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr handle, int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);

    readonly Func<Task<Rect?>> selector;
    readonly Window? parent;
    readonly List<Rect> screens = new();
    readonly Stopwatch timer = new();
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(50) };
    CancellationTokenSource? delay;
    CaptureEngine? engine;
    bool running, waiting, busy, paused, restore;
    int seconds, custom = -1;
    DateTime? stopAt;
    string last = "";
    Window? ring;
    long clickUntil;
    double oldX, oldY;
    IntPtr handle;

    internal RecorderWindow(string folder, Func<Task<Rect?>> selectRegion, Window? owner)
    {
        InitializeComponent();
        prefs.Zoom=Math.Clamp(prefs.Zoom,2,4);
        parent = owner; selector = selectRegion; Output.Text = folder;
        Setup.MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 65);
        Loaded += (_, _) =>
        {
            if (running || last != "") return;
            try
            {
                if (Recovery.Sessions(Output.Text).Length > 0)
                    Info.Text = "检测到临时录制片段，点击“恢复片段”可尝试导出。";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        };
        RefreshScreens(ScreenLayout.Current());
        Format.SelectionChanged += (_, _) =>
        {
            bool video = Format.SelectedIndex != 2;
            ExtraArea.IsEnabled=Screen.IsEnabled = Region.IsEnabled = Webcam.IsEnabled = Camera.IsEnabled = Pointer.IsEnabled = Halo.IsEnabled = Rate.IsEnabled = Quality.IsEnabled = video;
        };
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(HotKey);
        };
        Closing += (_, e) =>
        {
            if (running)
            {
                e.Cancel = true;
                if (waiting) delay?.Cancel();
                else if (!busy) _ = Toggle(false);
            }
        };
        Closed+=(_,_)=>{deviceRequest++;FreeRecordingKeys();};
        pulse.Tick += Tick;RestoreRecorder();
    }
    int deviceRequest;
    Func<Task<string[]>> VideoDevices{get;set;}=MovieTools.Devices;
    Task rescan=Task.CompletedTask;
    void Cameras(object sender,RoutedEventArgs e)=>rescan=RefreshCameras();
    async Task RefreshCameras()
    {
        int request=++deviceRequest;
        bool enabled=Webcam.IsChecked==true;
        CameraRow.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        if(!enabled){Camera.IsEnabled=true;return;}
        var previous=Camera.SelectedItem as string;
        Camera.IsEnabled=false;
        try{
            var available=await VideoDevices();
            if(request!=deviceRequest||Webcam.IsChecked!=true)return;
            if(available.Length==0)throw new InvalidOperationException("未检测到 DirectShow 摄像头。");
            Camera.ItemsSource=available;
            Camera.SelectedIndex=Math.Max(0,Array.IndexOf(available,previous));
            ShowKeys();
        }
        catch(Exception ex){
            if(request!=deviceRequest)return;
            Info.Text=ex.GetBaseException().Message;
            Camera.ItemsSource=null;Webcam.IsChecked=false;
        }finally{if(deviceRequest==request)Camera.IsEnabled=Format.SelectedIndex!=2;}
    }
    sealed record Endpoint(string Name, string? Id)
    {
        public override string ToString() => Name;
    }
    void ChooseSound(object sender,RoutedEventArgs e)
    {
        try{SoundDialog().ShowDialog();}catch(Exception ex){Info.Text=ex.GetBaseException().Message;}
    }
    async void Select(object sender, RoutedEventArgs e)
    {
        Hide();
        try
        {
            var area = await selector();
            if (area == null) return;
            SetArea(area.Value);
        }
        catch (Exception ex) { Info.Text = ex.Message; }
        finally { Show(); if(ShowActivated)Activate(); }
    }
    void Browse(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "保存录制文件", InitialDirectory = Output.Text };
        if (d.ShowDialog(this) == true) Output.Text = d.FolderName;
    }
    void ShowFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = Directory.CreateDirectory(Output.Text).FullName;
            using var launched=Process.Start(ShellTarget.Folder(dir));
        }
        catch (Exception ex) { Info.Text = ex.Message; }
    }
    void Edit(object sender, RoutedEventArgs e) => new TimelineWindow(Output.Text).Show();
    void EditLast(object sender, RoutedEventArgs e) => new TimelineWindow(Output.Text, last).Show();
    async void Rescue(object sender, RoutedEventArgs e)
    {
        try
        {
            var items = Recovery.Sessions(Output.Text);
            if (items.Length == 0) { Info.Text = "当前输出目录中未检测到中断的录制。"; return; }
            var picker = new Microsoft.Win32.OpenFolderDialog
            {
                InitialDirectory = Output.Text,
                FolderName = items[0],
                Title = "选择 .prismsnap- 开头的临时录制目录，默认为最新一项"
            };
            if (picker.ShowDialog(this) != true) return;
            if (!items.Contains(picker.FolderName, StringComparer.OrdinalIgnoreCase))
                throw new IOException("请选择当前输出目录内包含录制片段的 .prismsnap- 临时目录。");
            Setup.IsEnabled = false; Info.Text = "尝试逐段恢复，原片段将保留…";
            var result = await Recovery.Save(picker.FolderName);
            last = result.Files[0]; Last.Visibility = Visibility.Visible;
            Info.Text = $"已恢复 {result.Files.Count} 段，跳过 {result.Skipped} 段，保留原始临时文件。目录  " + Path.GetDirectoryName(last);
            if(result.Incomplete>0)Info.Text="部分音轨或画面损坏，已保留可用内容。\n"+Info.Text;
        }
        catch (Exception ex) { Info.Text = ex.Message; }
        finally { Setup.IsEnabled = true; }
    }
    IntPtr HotKey(IntPtr hwnd, int msg, IntPtr id, IntPtr lParam, ref bool handled)
    {
        if(msg==0x007e){
            _=Dispatcher.BeginInvoke(new Action(()=>{if(IsLoaded)MonitorUpdate(ScreenLayout.Current());}));
        }
        if (msg == 0x312 && running && (id == 801 || id == 802||id==803)&&recordingKeys.Contains((int)id))
        {
            handled = true;
            if (waiting && id == 802) delay?.Cancel();
            else if(!busy&&id==803)ZoomClick(this,new RoutedEventArgs());
            else if (!busy) _ = Toggle(id == 801);
        }
        return IntPtr.Zero;
    }
    void SetBusy(string label)
    {
        ClearFocus();Title=recordingTitle;
        busy = true; CameraSwitch.IsEnabled=ZoomToggle.IsEnabled=Sketch.IsEnabled=Pause.IsEnabled = Stop.IsEnabled = false;
        Elapsed.Text = label;
    }
    void SetLive()
    {
        paused = false; busy = false;
        Pause.IsEnabled = Stop.IsEnabled = true;
        Sketch.IsEnabled=true;CameraSwitch.IsEnabled=true;
        ShowZoomStatus();
        Pause.Content = "暂停";
        Stop.Content = "停止";
        timer.Start();
        pulse.Start();
    }
    internal static (int Seconds, DateTime? ClockTime) ParseWhen(string input, DateTime basis)
    {
        if (int.TryParse(input, out var seconds) && seconds is >= 0 and <= 86400) return (seconds, null);
        if (TimeOnly.TryParseExact(input.Trim(), new[] { "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss" },
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time))
        {
            var at = basis.Date.Add(time.ToTimeSpan());
            if (at <= basis) at = at.AddDays(1);
            return ((int)Math.Ceiling((at - basis).TotalSeconds), at);
        }
        throw new ArgumentException("请输入 0 至 86400 的整秒数，或 24 小时时刻（如 14:30）。");
    }
    async void Start(object sender, RoutedEventArgs e)
    {
        if (running) return;
        try
        {
            DateTime now = DateTime.Now;
            var timing=Session.Parse(Delay.Text,Duration.Text,now,armed);
            seconds=timing.Seconds;stopAt=timing.End;scheduledFinish=interrupted=false;
            MovieTools.Locate("ffmpeg"); MovieTools.Locate("ffprobe");
            bool video = Format.SelectedIndex != 2;
            if (!video && Speaker.IsChecked != true && Mic.IsChecked != true) throw new ArgumentException("录制 MP3 请勾选扬声器或麦克风。");
            if(video&&Screen.SelectedIndex<0)throw new InvalidOperationException("请先确认新的录制范围。");
            var rect = screens[Math.Max(0,Screen.SelectedIndex)];SavePrefs();
            var initialLayout=ScreenLayout.Current();
            if(video&&!Available(rect,initialLayout))throw new InvalidOperationException("录制区域超出当前桌面，请重新选择。");
            if(video&&Webcam.IsChecked==true&&(!Camera.IsEnabled||!rescan.IsCompleted))throw new InvalidOperationException("正在查找摄像头，请稍后再试。");
            var camera = video && Webcam.IsChecked == true ? Camera.SelectedItem as string : "";
            if (camera == null) throw new ArgumentException("请先选择摄像头。");
            var plan = new CapturePlan((int)rect.X, (int)rect.Y, ((int)rect.Width) & ~1, ((int)rect.Height) & ~1,
                new[] { 15,24,30,60,5,10,20,25 }[Rate.SelectedIndex], new[] { 18,22,28,15,32 }[Quality.SelectedIndex], Pointer.IsChecked == true, camera,
                Speaker.IsChecked == true, Mic.IsChecked == true, Session.Suffix(Format.SelectedIndex), Session.Folder(Output.Text),
                (Playback.SelectedItem as Endpoint)?.Id, (InputDevice.SelectedItem as Endpoint)?.Id,prefs);
            if (video && (plan.W < 8 || plan.H < 8)) throw new ArgumentException("录制范围过小。");
            recordingArea=DisplayPlan(plan,initialLayout,Screen.SelectedIndex,custom>=0&&Screen.SelectedIndex==custom);
            chosenOutput=manualName==null?null:Session.FileTarget(plan.Folder,manualName,plan.Extension);
            if(CaptureEngine.Moves(plan))_=MovingSource.For(plan);
            if((armed||timing.Timed||prefs.ReviewStart||CaptureEngine.Moves(plan))&&ReviewPlan(plan,timing).ShowDialog()!=true)return;
            if(!Directory.Exists(plan.Folder)&&MessageBox.Show(this,"要创建新的录制目录吗？\n"+plan.Folder,"录制目录",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            RequireRecordingArea();
            Directory.CreateDirectory(plan.Folder);
            SavePrefs();
            liveBounds=new Rect(plan.X,plan.Y,plan.W,plan.H);
            if(video){prefs.LastX=plan.X;prefs.LastY=plan.Y;prefs.LastW=plan.W;prefs.LastH=plan.H;}
            running = true;
            timer.Reset();
            restore = parent?.IsVisible == true;
            if (restore) parent?.Hide();
            oldX = Left; oldY = Top;
            Setup.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible;
            Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString(RecordingPrefs.Hex(prefs.PanelColor)));
            CameraSwitch.Content="镜头 ▾";Elapsed.ToolTip=null;
            CameraSwitch.Visibility=video&&!string.IsNullOrWhiteSpace(camera)&&prefs.CameraControls?Visibility.Visible:Visibility.Collapsed;
            Width = (video?(prefs.Compact?394:488):380)+(CameraSwitch.Visibility==Visibility.Visible?72:0);
            ZoomToggle.Visibility=Sketch.Visibility=video?Visibility.Visible:Visibility.Collapsed;
            Meter.Visibility=prefs.Meter?Visibility.Visible:Visibility.Collapsed;
            Bar.Margin=prefs.Compact?new Thickness(6,5,6,5):new Thickness(12,10,12,10);
            ZoomToggle.Width=Sketch.Width=prefs.Compact?44:58;
            Pause.Width=Stop.Width=prefs.Compact?50:74;
            Topmost = true; Title = "录制中   ·   PrismSnap";
            Left = SystemParameters.WorkArea.Left + 18; Top = SystemParameters.WorkArea.Top + 18;
            Warning.Visibility = video && !SetWindowDisplayAffinity(handle, 0x11) ? Visibility.Visible : Visibility.Collapsed;
            GrabRecordingKeys(video);
            recordingTitle=Title;
            delay = new CancellationTokenSource(); busy = waiting = true;
            CameraSwitch.IsEnabled=Sketch.IsEnabled=ZoomToggle.IsEnabled=Pause.IsEnabled = false; Stop.IsEnabled = true; Stop.Content = "取消";
            var due=timing.ClockStart?timing.Due:DateTime.Now.Add(timing.Due-now);
            while (due > DateTime.Now)
            {
                RequireRecordingArea();
                var remaining = due - DateTime.Now;
                Elapsed.Text = $"将在 {Math.Ceiling(remaining.TotalSeconds)} 秒后开始";
                await Task.Delay(Math.Clamp((int)remaining.TotalMilliseconds, 1, 1000), delay.Token);
            }
            if (stopAt.HasValue && DateTime.Now >= stopAt.Value) { Reset("已错过定时录制时段。"); return; }
            RequireRecordingArea();
            waiting = false;
            SetBusy("正在准备…");
            engine = new CaptureEngine(plan);
            if(!await ShowIntro(plan,armed||timing.Timed)){Reset("已取消片头和录制。");return;}
            if(stopAt.HasValue&&DateTime.Now>=stopAt.Value&&engine.Segments>0){
                scheduledFinish=paused=true;busy=false;await Toggle(false);return;
            }
            Elapsed.Text="正在准备…";
            RequireRecordingArea();
            if(video)BeginEffects();
            await engine.Start();
            SetLive();
        }
        catch (OperationCanceledException) { Reset(displayLost?DisplayLost:"已取消定时录制。"); }
        catch (Exception ex) { if (running) Reset(ex.Message); else Info.Text = ex.Message; }
        finally { if(!running)ClearPlan(); }
    }
    void ClearPlan(){
        powerOnce=armed=scheduledFinish=interrupted=false;manualName=chosenOutput=null;
        recordingArea=null;nextCheck=0;displayLost=false;
        if(refreshAfterRecording){refreshAfterRecording=false;ReloadScreens(ScreenLayout.Current());}
    }
    void Tick(object? sender, EventArgs e)
    {
        if (engine == null || busy) return;
        interrupted=!CheckRecordingArea()||!paused&&engine.Broken;
        scheduledFinish=!interrupted&&Session.Expired(stopAt,DateTime.Now,seconds,timer.Elapsed.TotalSeconds,paused);
        if(interrupted||scheduledFinish){_ = Toggle(false);return;}
        if (paused) return;
        Elapsed.Text = "●  " + timer.Elapsed.ToString(@"hh\:mm\:ss");
        Meter.Value = engine.Level;
        UpdateEffects();

    }
    void PauseClick(object sender, RoutedEventArgs e) => _ = Toggle(true);
    void StopClick(object sender, RoutedEventArgs e) { if (waiting) delay?.Cancel(); else _ = Toggle(false); }

    async Task Toggle(bool togglePause)
    {
        if (busy || engine == null) return;
        try
        {
            if(!CheckRecordingArea(true))togglePause=false;
            timer.Stop(); pulse.Stop();
            SetBusy(togglePause ? "正在切换…" : "正在保存…");
            if (ring != null) ring.Opacity = 0;
            EndSketch();ZoomToggle.Content="放大";
            if(togglePause&&prefs.Beep)PauseCue();
            if (!paused) await engine.EndSegment();
            if(!CheckRecordingArea(true))togglePause=false;
            if (togglePause)
            {
                if (paused) { await engine.Start(); SetLive(); }
                else
                {
                    paused = true; busy = false; Pause.IsEnabled = Stop.IsEnabled = true;
                    Pause.Content = "继续"; Elapsed.Text = "已暂停  " + timer.Elapsed.ToString(@"hh\:mm\:ss");
                    if (stopAt.HasValue) pulse.Start();
                }
            }
            else
            {
                bool ask=(prefs.ReviewEnd&&!scheduledFinish&&!interrupted);
                while(true){
                    if(ask){
                        var review=EndDialog(engine.Length,engine.Segments,engine.TemporaryBytes,engine.Suffix,Session.Folder(Output.Text),!scheduledFinish&&!interrupted);
                        if(review.ShowDialog()!=true){
                            paused=true;busy=false;Pause.IsEnabled=!interrupted;Stop.IsEnabled=true;Pause.Content="继续";Stop.Content="保存";Elapsed.Text="已暂停";powerOnce=false;
                            if(!interrupted&&stopAt.HasValue&&!scheduledFinish)pulse.Start();
                            return;
                        }
                        if(decision==FinishAction.Discard){engine.Discard();Reset("已放弃此次录制。");return;}
                        if(decision==FinishAction.Resume&&CheckRecordingArea(true)){await engine.Start();SetLive();return;}
                    }
                    try{
                        var result=SaveRecording(engine,chosenOutput);
                        if(result==null){Reset("已停止保存。可用“恢复片段”重新导出。\n"+engine.Folder);return;}
                        last=result;prefs.Count=engine.Counter;break;
                    }
                    catch(Exception ex){
                        powerOnce=false;
                        if(MessageBox.Show(this,ex.GetBaseException().Message+"\n重试保存或更换目录？","保存录制文件",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)throw;
                        ask=true;chosenOutput=null;
                    }
                }
                bool sleep=Session.PowerAllowed(powerOnce,scheduledFinish,false,interrupted,File.Exists(last));
                Last.Visibility=Visibility.Visible;
                bool lost=displayLost;
                Reset((lost?DisplayLost+"\n":"")+"已保存  " + last);SavePrefs();if(!lost)AfterRecording(prefs.After);
                if(sleep)SleepAfterRecording();
            }
        }
        catch (Exception ex) { Reset(ex.Message + "\n临时片段目录  " + engine?.Folder); }
    }

    void Reset(string message)
    {
        ClearFocus();
        running = paused = busy = waiting = false;ClearPlan();
        pulse.Stop(); timer.Reset(); engine = null;
        delay?.Dispose(); delay = null;
        ring?.Close(); ring = null;EndSketch();boundary?.Close();boundary=null;Background=idleBackground;
        FreeRecordingKeys();
        SetWindowDisplayAffinity(handle, 0);
        Title = "录屏工作室  ·  PrismSnap";
        Width = 570; Topmost = false; Left = oldX; Top = oldY;
        Setup.Visibility = Visibility.Visible; Bar.Visibility = Visibility.Collapsed;
        WindowState = WindowState.Normal;
        Info.Text = message;
        if (restore && parent?.IsLoaded == true) parent.Show();
        restore = false;
        if(ShowActivated)Activate();
    }
}
