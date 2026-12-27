using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Tasks;
using PrismSnap;

partial class LiveTest
{
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr flag);

    public static async Task Check(Window win,TextBlock label,Border panel) {
        var elapsed=Stopwatch.StartNew();
        string text="FIRST";
        var pulse=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        pulse.Tick+=(_,_)=>{label.Text="PRISMSNAP  /  "+text+"  /  "+elapsed.ElapsedMilliseconds;};
        pulse.Start();
        await Task.Delay(1100);
        var center=win.PointToScreen(new Point(panel.ActualWidth/2,panel.ActualHeight/2));
        var hwnd=new WindowInteropHelper(win).Handle;
        var x=(int)center.X-160;var y=(int)center.Y-90;
        var plan=new CapturePlan(x,y,320,180,24,20,false,"",false,false,".mp4",Environment.CurrentDirectory);
        var engine=new CaptureEngine(plan);
        bool CardVisible(){
            for(int j=-15;j<=195;j+=10) for(int i=-15;i<=335;i+=10)
                if(WindowFromPoint(new System.Drawing.Point(x+i,y+j))!=hwnd)
                    return false;
            return true;
        }
        async Task Record() {
            for(int retry=0;retry<20&&!CardVisible();retry++)await Task.Delay(250);
            if(!CardVisible())throw new Exception("Target occluded. Stopping.");
            await engine.Start();
            try {
                for(int i=0;i<35;i++){await Task.Delay(50);if(!CardVisible())throw new Exception("Target occluded. Stopping.");}
            } finally { await engine.EndSegment(); }
        }
        await Record();
        text="PAUSED"; panel.Background=Brushes.Gold;
        await Task.Delay(1000);
        text="SECOND";panel.Background=new SolidColorBrush(Color.FromRgb(143,48,87));
        await Task.Delay(250);
        await Record();
        pulse.Stop();
        string result = await engine.Finish();
        Console.WriteLine(result);
        var info=await MovieTools.Inspect(result);
        Console.WriteLine(info);
        if(info.Sound|| info.Width!=320 || info.Height!=180 || info.Duration<2.8) throw new Exception("Recording metadata incorrect.");
        foreach(var point in new[]{0.5,info.Duration-0.5}) {
            string file=point<1?"first.png":"second.png";
            await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-ss",MovieTools.N(point),"-i",result,"-frames:v","1","-y",file});
        }
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-i",result,"-vf","crop=20:20:6:6,scale=1:1,format=rgb24","-f","rawvideo","-y","pixels.rgb"});
        var data=File.ReadAllBytes("pixels.rgb");
        var colors=Enumerable.Range(0,data.Length/3).Select(i=>data[3*i+1] > 75 && data[3*i]<60?"A":data[3*i] > 100 && data[3*i+1]<80?"B":"?").ToArray();
        Console.WriteLine(string.Join("",colors));
        if(colors.Contains("?")||!colors.Contains("A")||!colors.Contains("B")||string.Join("",colors).Contains("BA"))throw new Exception("Unexpected frames.");
        System.IO.File.WriteAllText("live.tsv",$"physical.video\tPASS\t仅本机测试卡区域 320 × 180，{info.Duration:0.###} 秒，断点帧序列 {string.Join("",colors)}\n");
    }
    public static void Run(bool syncOnly=false){
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        var app=new Application();
        var label=new TextBlock{Foreground=Brushes.White, FontSize=12,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        var panel=new Border{Background=new SolidColorBrush(Color.FromRgb(13,105,92)),Child=label};
        var win=new Window{Content=panel, WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Topmost=true,ShowActivated=false,
            Width=470,Height=296,WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=false};
        win.Loaded+=async(_,_)=>{try {if(!syncOnly){await Check(win,label,panel);await RecorderWindow.VerifyControlRecording(win);await RecorderWindow.EndpointInventory();}await CheckSync(win,label,panel);} catch(Exception ex) {Console.WriteLine(ex); Environment.ExitCode=1;}finally{win.Close();}};
        app.Run(win);
    }
}

