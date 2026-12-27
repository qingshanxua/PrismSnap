using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Threading.Tasks;
using PrismSnap;

partial class LiveTest
{
    [DllImport("user32.dll",EntryPoint="GetDC")] static extern IntPtr ScreenDc(IntPtr win);
    [DllImport("user32.dll",EntryPoint="ReleaseDC")] static extern int ReleaseScreenDc(IntPtr win, IntPtr dc);
    [DllImport("gdi32.dll",EntryPoint="GetPixel")] static extern uint ReadPixel(IntPtr dc,int x,int y);

    // This private, fully opaque test card is the only capture source. The UI
    // thread can enqueue a WPF brush change well before the compositor displays
    // it. Measure request, visible pixel, sound and encoded video separately.
    // No system audio or microphone input.
    static async Task CheckSync(Window win,TextBlock label,Border panel)
    {
        const int fps=30;
        string dir=Directory.CreateDirectory("sync").FullName;
        using var log=new StreamWriter("sync.tsv"){AutoFlush=true};
        var center=win.PointToScreen(new Point(panel.ActualWidth/2,panel.ActualHeight/2));
        var hwnd=new WindowInteropHelper(win).Handle;
        var x=(int)center.X-128;var y=(int)center.Y-72;
        var plan=new CapturePlan(x,y,256,144,fps,17,false,"",false,false,".mp4",dir,Settings:new RecordingPrefs{AudioClicks=true,ClickVolume=80});
        var recorder=new CaptureEngine(plan);
        var delays=new List<double>();
        bool Visible()
        {
            for(int j=-8;j<=152;j+=10)
                for(int i=-10;i<=270;i+=10)
                    if(WindowFromPoint(new System.Drawing.Point(x+i,y+j))!=hwnd)return false;
            return true;
        }
        void ShowTestColor(bool highlight)
        {
            panel.Background=highlight?new SolidColorBrush(Color.FromRgb(157,49,80)):new SolidColorBrush(Color.FromRgb(11,110,94));
        }
        label.Text="PRISMSNAP   /   AV SYNC";
        var ticks=new List<double>();var spans=new List<double>();var requested=new List<double>();
        var watch=new Stopwatch();
        async Task Pulse(bool red)
        {
            requested.Add(watch.Elapsed.TotalSeconds);
            ShowTestColor(red);
            // Give WPF a render turn. Read only a single pixel owned by the card.
            await panel.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            long timeout=watch.ElapsedMilliseconds+800;
            int px=x+15,py=y+15;
            while(watch.ElapsedMilliseconds<timeout)
            {
                if(WindowFromPoint(new System.Drawing.Point(px,py))!=hwnd)
                    throw new InvalidDataException("Test card pixel no longer owned.");
                IntPtr dc=ScreenDc(IntPtr.Zero);
                if(dc==IntPtr.Zero)throw new InvalidOperationException("No display device context");
                uint rgb;
                try{rgb=ReadPixel(dc,px,py);}finally{ReleaseScreenDc(IntPtr.Zero,dc);}
                int r=(byte)rgb,g=(byte)(rgb>>8),b=(byte)(rgb>>16);
                bool correct=red?r>120&&g<80&&b<115:r<50&&g>85&&b>60;
                if(correct){
                    recorder.ClickAtCursor();
                    ticks.Add(watch.Elapsed.TotalSeconds);
                    return;
                }
                await Task.Delay(3);
            }
            throw new InvalidDataException("Visible pixel did not change.");
        }
        async Task Hold(int milliseconds)
        {
            long until=watch.ElapsedMilliseconds+milliseconds;
            do{
                if(!Visible())throw new InvalidDataException("Sync target occluded. Stopping.");
                int remaining=(int)(until-watch.ElapsedMilliseconds);
                if(remaining>0)await Task.Delay(Math.Min(68,remaining));
            }while(watch.ElapsedMilliseconds<until);
        }
        for(int repeat=0;repeat<2;repeat++){
            ShowTestColor(false);
            await Task.Delay(260);
            for(int i=0;i<20&&!Visible();i++)await Task.Delay(150);
            if(!Visible())throw new InvalidDataException("No isolated area available.");
            await recorder.Start();
            watch.Restart();

            try{
                await Hold(1000);
                await Pulse(true);
                await Hold(650);
                await Pulse(false);
                await Hold(625);
                spans.Add(watch.Elapsed.TotalSeconds);
            }finally{watch.Stop();await recorder.EndSegment();}
            delays.Add(recorder.LastVideoDelay);
            if(repeat==0){panel.Background=Brushes.Gold;await Task.Delay(480);}
        }
        string target=await recorder.Finish(Path.Combine(dir,"sync.mp4"));
        var info=await MovieTools.Inspect(target);
        string samples=Path.Combine(dir,"mono.pcm"),colors=Path.Combine(dir,"trace.rgb");
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i",target,"-map","0:v:0","-vf","crop=16:16:12:12,scale=1:1,format=rgb24","-fps_mode","passthrough","-f","rawvideo","-y",colors});
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i",target,"-map","0:a:0","-ac","1","-ar","48000","-f","s16le","-y",samples});
        var page=await FrameTimes.Read(target,0,info.Fps,default);
        byte[] raw=File.ReadAllBytes(colors);
        if(page==null||page.Stamp.Length!=raw.Length/3)throw new InvalidDataException("Timestamp count");
        var audio=File.ReadAllBytes(samples);
        var frames=new List<double>();var peaks=new List<double>();int misses=0;
        bool red=false;
        for(int i=0;i<raw.Length;i+=3){
            bool green=raw[i]<64&&raw[i+1]>80,hit=raw[i]>105&&raw[i+1]<82;
            if(!green&&!hit)misses++;
            if(hit!=red){red=hit;frames.Add(page.Stamp[i/3]);}
        }
        for(int i=0;i<audio.Length;i+=2){
            if(Math.Abs((int)BitConverter.ToInt16(audio,i))<2100)continue;
            double stamp=i/96000d;
            if(peaks.Count==0||stamp-peaks[^1]>.1)peaks.Add(stamp);
        }
        static string Clock(IEnumerable<double> vals)=>string.Join(" / ",vals.Select(t=>t.ToString("F3",CultureInfo.InvariantCulture)));
        Console.WriteLine("Wall times "+Clock(spans)+" commands "+Clock(ticks)+" encoded "+info.Duration+" variable "+info.Fps);
        Console.WriteLine("Color "+Clock(frames)+" audio "+Clock(peaks));
        var differences=frames.Zip(peaks,(v,a)=>a-v).ToList();
        var render=ticks.Zip(requested,(actual,queued)=>actual-queued).ToList();
        var expected=ticks.Select((t,i)=>t-delays[i/2]+(i>=2?spans[0]-delays[0]:0)).ToList();
        var command=peaks.Zip(expected,(sound,stamp)=>sound-stamp).ToList();
        Console.WriteLine("Display latency "+Clock(render)+" audio against click "+Clock(command));
        Console.WriteLine("Audio minus picture "+Clock(differences));
        int failures=0;
        void Check(string key,bool ok,string comment){
            log.WriteLine($"sync.{key}\t{(ok?"PASS":"FAIL")}\t{comment}");
            if(!ok)failures++;
        }
        Check("start",delays.Count==2&&delays.All(d=>d!=0),"两段首帧相对内部计时器的偏移量，单位秒 "+Clock(delays));
        Check("color",misses==0&&frames.Count==4&&!red,"两段测试卡共四次颜色变化，暂停期间无黄色画面。视频秒数 "+Clock(frames));
        Check("sound",info.Sound&&peaks.Count==4,"音轨中四个点击脉冲。声音秒数 "+Clock(peaks));
        Check("display",render.Count==4&&render.All(x=>x>=0&&x<=1),"在生成测试卡内轮询屏幕颜色。提交到确认显示的间隔，单位秒 "+Clock(render));
        Check("event",command.Count==4&&command.Max(Math.Abs)<.12,"合成点击音相对两段点击事件计时，单位秒 "+Clock(command));
        Check("lag",differences.Count==4&&differences.Max(Math.Abs)<.12,"点击声音与颜色变化之差，单位秒 "+Clock(differences));
        Check("duration",Math.Abs(spans.Sum()-delays.Sum()-info.Duration)<.20,$"两段命令计时 {Clock(spans)} 秒，首帧至停止累计 {spans.Sum()-delays.Sum():F3} 秒，成片 {info.Duration:F3} 秒");
        if(failures!=0)throw new InvalidDataException($"Sync mismatches {failures}");
    }
}

