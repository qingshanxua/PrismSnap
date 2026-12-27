using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;
using ScreenBox=System.Drawing.Rectangle;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class App
{
    bool paused,changingPlan;
    Task? currentPlan;
    async Task EndPreviousPlan()
    {
        var pending=currentPlan;
        series?.Cancel();
        if(pending!=null)await pending;
        if(ReferenceEquals(pending,currentPlan))currentPlan=null;
    }
    async Task<bool> PreparePlan(bool reload)
    {
        if(changingPlan)return false;
        if(series!=null&&!reload){paused=!paused;return false;}
        bool restore=paused;changingPlan=true;
        try{
            if(series!=null)paused=true;
            var setup=CreateSchedulePanel();
            if(setup.ShowDialog()!=true)return false;
            await EndPreviousPlan();return true;
        }finally{if(series!=null)paused=restore;changingPlan=false;}
    }
    // Each request belongs to this dispatcher thread. Return it to its actual
    // previous state even when another component already holds a request.
    // https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate
    [DllImport("kernel32.dll")]static extern uint SetThreadExecutionState(uint esFlags);
    const uint Continuous=0x80000000,DisplayAndSystem=0x80000003;
    internal static BitmapSource OverlayText(BitmapSource img,string text,int size,string color,int position,bool shadow)
    {
        if(text.Length==0)return img;
        int w=img.PixelWidth,h=img.PixelHeight;
        var typeface=new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
        var inset=Math.Min(13,Math.Min(w,h)*.055);
        FormattedText Make(Brush brush)=>new(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,typeface,
            Math.Min(size,Math.Max(1,Math.Min(h*.55,w*1.3/Math.Max(1,text.Length)))),brush,1)
            {MaxTextWidth=Math.Max(1,w-inset*2),MaxTextHeight=Math.Max(1,h-inset*2),Trimming=TextTrimming.CharacterEllipsis};
        var ft=Make(B(color));
        var x=(position%3) switch{0=>inset,1=>(w-ft.Width)/2,_=>w-ft.Width-inset};
        double y=position<3?inset:h-ft.Height-inset;
        return Images.Draw(w,h,dc=>{
            dc.DrawImage(img,new Rect(0,0,w,h));
            if(shadow)dc.DrawText(Make(B("#B0000000")),new Point(x+1.5,y+1.5));
            dc.DrawText(ft,new Point(x,y));
        });
    }
    internal static void SaveOutput(string path,BitmapSource image,int quality,Preferences? options=null)
    {
        if(CaptureFile.Supports(path))new CaptureFile(image,Array.Empty<CaptureShape>()).Save(path);
        else if(path.EndsWith(".prism",StringComparison.OrdinalIgnoreCase)) new Artboard(image).SaveProject(path);
        else if(options!=null)ImageCodec.Save(path,image,options);
        else Images.Save(path,image,quality);
    }
    static BitmapSource PlanFrame(BitmapSource img,SeriesPlan plan,DateTime now)
    {
        if(plan.DateStamp)img=OverlayText(img,now.ToString(plan.StampFormat),plan.StampSize,plan.StampColor,plan.StampPosition,plan.StampShadow);
        if(plan.Gray)img=new FormatConvertedBitmap(img,PixelFormats.Gray8,null,0);
        if(plan.Colors>0)img=Artboard.Reduce(img,plan.Colors,true);
        if(!img.IsFrozen&&img.CanFreeze)img.Freeze();return img;
    }
    async Task BeginPlan()
    {
        var plan=P.Plan;plan.Workspace=P.Space;
        var screen=ScreenLayout.Current();
        if(Snip.PlanArea(screen,plan.Capture,plan.Width,plan.Height) is not {} region)return;
        var frame=new ScreenFootprint(screen,region,plan.Capture=="full",plan.Capture=="workarea");
        await Task.Delay(180);
        var cancel=series=new CancellationTokenSource();paused=false;
        currentPlan=RunPlan(plan,region,cancel,scope:frame);
    }
    sealed record PlanHarness(Func<ScreenBox,bool,BitmapSource>? Read,Func<DateTime>? Time=null,Func<int,CancellationToken,Task>? Wait=null,Action<string>? Effect=null,Action<BitmapSource>? Validate=null,
        Action<PlanBar>? Inspect=null,Func<uint,uint>? RequestState=null,bool HideOnShot=false,Func<ScreenLayout>? Layout=null);
    async Task SaveScheduled(string path,BitmapSource image,SeriesPlan setup,CancellationToken token)
    {
        if(setup.Format is "prism" or "fsc" or "fscx"){SaveOutput(path,image,setup.Quality);return;}
        if(setup.Format=="pdf"&&setup.ProfilePdf){SheetPrint.WritePdf(path,new[]{image},P.PdfStyle,new[]{Path.GetFileName(path)});return;}
        var opt=P.SettingsFor(setup.Format) with{Quality=setup.Quality,Sampling=setup.Sampling,SharpYuv=setup.SharpYuv,
            Lossless=setup.WebpLossless,Colors=setup.Colors,Gray=setup.Gray};
        await Task.Run(()=>ImageCodec.Write(path,ImageCodec.Encode(image,setup.Format,opt)),token);
    }
    async Task<BitmapSource> TakeForPlan(SeriesPlan plan,ScreenBox region,PlanHarness? rig,CancellationToken token,ScreenFootprint? scope)
    {
        const string changed="显示区域已变更，自动截图已停止。";
        BitmapSource Confirm(Func<BitmapSource> read){
            ScreenLayout Query()=>rig?.Layout?.Invoke()??ScreenLayout.Current();
            scope?.Check(Query(),changed);
            var result=read();
            scope?.Check(Query(),changed);
            return result;
        }
        if(rig?.Read!=null)return Confirm(()=>rig.Read(region,plan.Cursor));
        var desk=Desk;
        bool hideBar=plan.SkipOwnWindows&&DockBar.IsVisible;
        bool hideEditor=plan.SkipOwnWindows&&desk?.IsVisible==true&&desk.WindowState!=WindowState.Minimized&&!desk.OwnedWindows.Cast<Window>().Any(w=>w.IsVisible);
        bool barActivate=DockBar.ShowActivated,deskActivate=desk?.ShowActivated==true;
        try{
            if(hideBar)DockBar.Hide();
            if(hideEditor)desk!.Hide();
            if(hideBar||hideEditor)await Task.Delay(90,token);
            token.ThrowIfCancellationRequested();
            if(ScreenLayout.Current().Clip(region)!=region)throw new InvalidOperationException("显示区域已变更，自动截图已停止。");
            return Confirm(()=>ReadFrame(region,plan.Cursor));
        }finally{
            if(!quitting){
                if(hideEditor&&Desk==desk){desk!.ShowActivated=false;desk.Show();desk.ShowActivated=deskActivate;}
                if(hideBar){DockBar.ShowActivated=false;DockBar.Reveal();DockBar.ShowActivated=barActivate;}
            }
        }
    }
    async Task RunPlan(SeriesPlan plan,ScreenBox region,CancellationTokenSource cancel,PlanHarness? rig=null,ScreenFootprint? scope=null)
    {
        DateTime Now()=>rig?.Time?.Invoke()??DateTime.Now;
        bool completed=false;
        string? lastOutput=null;
        var token=cancel.Token;var counter=0;
        var monitor=new PlanBar(plan,()=>paused=!paused,()=>{
            if(rig==null)Start("reload-plan");else rig.Effect?.Invoke("reload");
        },cancel.Cancel);
        uint previous=0;
        uint State(uint flags){
            if(rig==null)return SetThreadExecutionState(flags);
            return rig.RequestState?.Invoke(flags)??Continuous;
        }
        bool alreadyClosed=false;
        void ClosedMonitor(object? sender,EventArgs e){alreadyClosed=true;cancel.Cancel();}
        monitor.Closed+=ClosedMonitor;
        bool hideWhileShooting=false;
        try
        {
            if(plan.Controls||plan.Taskbar)
            {
                if(!plan.Controls)monitor.WindowState=WindowState.Minimized;
                if(rig!=null){
                    rig.Effect?.Invoke("monitor:"+monitor.ShowInTaskbar+":"+monitor.WindowState);
                    rig.Inspect?.Invoke(monitor);
                    hideWhileShooting=rig.HideOnShot;
                }else{monitor.Show();hideWhileShooting=!SetWindowDisplayAffinity(new WindowInteropHelper(monitor).Handle,0x11);}
            }
            if(plan.PreventSleep){
                previous=State(DisplayAndSystem);
                if(previous==0)throw new InvalidOperationException(UiLanguage.Text("系统没有接受保持唤醒请求，请检查电源设置后再试。"));
                rig?.Effect?.Invoke("awake");
            }
            DateTime? activeSince=null;DateTime? windowStart=null;
            var next=DateTime.MinValue;
            while(!token.IsCancellationRequested)
            {
                var now=Now();var window=plan.WindowAt(now);
                if(window==null){completed=true;break;}
                var (begin,end)=window.Value;
                if(plan.Scheduled&&begin!=windowStart){windowStart=begin;activeSince=null;next=begin;}
                if(activeSince is {} first&&plan.Duration>0&&(now-first).TotalSeconds>=plan.Duration){completed=true;break;}
                if(paused||begin>now||next>now)
                {
                    monitor.Waiting(counter,paused,now,begin,next);
                    // Remain responsive while waiting but don't round subsecond
                    // intervals (for example 250 ms) up to the next 200 ms tick.
                    var due=begin>next?begin:next;
                    if(paused)due=now.AddMilliseconds(200);
                    if(end<due)due=end;
                    if(activeSince is {} started&&plan.Duration>0&&started.AddSeconds(plan.Duration)<due)
                        due=started.AddSeconds(plan.Duration);
                    int ms=(int)Math.Clamp(Math.Ceiling((due-now).TotalMilliseconds),1,200);
                    await (rig?.Wait?.Invoke(ms,token)??Task.Delay(ms,token));continue;
                }
                activeSince??=now;
                bool hidden=hideWhileShooting&&monitor.IsVisible;
                bool MissedWindow(){
                    var at=Now();
                    return paused||at>=end||plan.Duration>0&&(at-activeSince.Value).TotalSeconds>=plan.Duration;
                }
                BitmapSource raw;
                try{
                    if(hidden){
                        monitor.Hide();
                        await (rig?.Wait?.Invoke(75,token)??Task.Delay(75,token));
                    }
                    if(plan.Border){if(rig==null)await BlinkFrame(region,token);else rig.Effect?.Invoke("flash");}
                    token.ThrowIfCancellationRequested();
                    if(MissedWindow())continue;
                    raw=await TakeForPlan(plan,region,rig,token,scope);
                    token.ThrowIfCancellationRequested();if(MissedWindow())continue;
                }finally{
                    if(hidden&&!alreadyClosed&&!token.IsCancellationRequested&&!quitting&&!monitor.IsVisible)monitor.Show();
                }
                rig?.Validate?.Invoke(raw);
                var finished=PlanFrame(raw,plan,now);
                var settings=plan.Clone();settings.Width=region.Width;settings.Height=region.Height;
                string path=settings.Allocate(now);
                await SaveScheduled(path,finished,settings,token);
                lastOutput=Path.GetDirectoryName(path);
                plan.Counter=settings.Counter;plan.CounterDay=settings.CounterDay;
                counter++;P.Save();
                monitor.RenderState(counter,paused,$"{region.Width} × {region.Height} px");
                if(plan.Limit>0&&counter>=plan.Limit){completed=true;break;}
                next=now.AddMilliseconds(plan.IntervalMs);
                await Task.Yield();
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(rig!=null)throw;Warn(UiLanguage.Text("自动截图已停止")+"\n"+ex.GetBaseException().Message);}
        finally
        {
            if(previous!=0){
                State(previous|Continuous);rig?.Effect?.Invoke("restore");
            }
            monitor.Closed-=ClosedMonitor;
            if(!alreadyClosed)monitor.Close();
            series=null;paused=false;cancel.Dispose();
            if(!quitting){
                var location=lastOutput??plan.Folder;
                if(rig==null||rig.Inspect!=null)Notify($"{UiLanguage.Text("已保存")}  {counter}   ·   {location}");
                rig?.Effect?.Invoke("saved:"+counter);
            }
        }
        if(quitting)return;
        if(completed&&plan.Open&&counter>0&&Directory.Exists(lastOutput))
            try{if(rig==null)Explore(lastOutput);else rig.Effect?.Invoke("open:"+Path.GetFileName(lastOutput));}catch(Exception ex){Warn(ex.Message);}
        if(completed&&plan.Exit){if(rig==null)Quit();else rig.Effect?.Invoke("exit");}
    }
    static BitmapSource ReadFrame(ScreenBox region,bool cursor)
    {
        using var screen=Desktop.Read(region,cursor);return Snip.Convert(screen);
    }
    // Keep the active app focused while the frame flashes. Use physical pixels.
    sealed class FlashFrame:Forms.Form
    {
        protected override bool ShowWithoutActivation=>true;
        protected override Forms.CreateParams CreateParams{
            get{
                var cp=base.CreateParams;
                cp.ExStyle|=0x08000000|0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }
        internal FlashFrame(ScreenBox region)
        {
            AutoScaleMode=Forms.AutoScaleMode.None;FormBorderStyle=Forms.FormBorderStyle.None;
            ShowInTaskbar=false;TopMost=true;StartPosition=Forms.FormStartPosition.Manual;
            Bounds=region;BackColor=System.Drawing.Color.Red;
            var shape=new System.Drawing.Region(new ScreenBox(0,0,region.Width,region.Height));
            if(region.Width>6&&region.Height>6)shape.Exclude(new ScreenBox(3,3,region.Width-6,region.Height-6));
            Region=shape;
        }
    }
    static async Task BlinkFrame(ScreenBox region,CancellationToken token)
    {
        using var outline=new FlashFrame(region);
        try{outline.Show();await Task.Delay(100,token);}finally{outline.Hide();}
        await Task.Delay(80,token);
    }
    internal static void ScheduleChecks(string folder)
    {
        Directory.CreateDirectory(folder);
        using var file=new StreamWriter(Path.Combine(folder,"schedule.tsv")){AutoFlush=true};
        void Check(string name,bool ok,string outcome){
            file.WriteLine($"schedule.{name}\t{(ok?"PASS":"FAIL")}\t{outcome}");
            if(!ok)throw new InvalidOperationException(name+" "+outcome);
        }
        var fri=new DateTime(2026,12,25,22,30,00);
        var plan=new SeriesPlan {Folder=folder,Scheduled=true,Start=fri,End=fri.AddHours(3),Week=1<<(int)DayOfWeek.Friday};
        Check("once",plan.WindowAt(fri.AddMinutes(-1))?.begin==fri&&plan.WindowAt(fri.AddHours(3))==null,"单次计划起止边界");
        plan.Repeat=true;
        Check("midnight",plan.WindowAt(fri.AddHours(2))?.begin==fri,"跨午夜仍归到周五");
        Check("next",plan.WindowAt(fri.AddHours(3))?.begin==fri.AddDays(7),"结束后进入下一个周五");
        plan.Week=0;Check("empty",plan.WindowAt(fri)==null,"未指定星期时不运行");
        plan.Week=127;plan.End=plan.Start;
        Check("invalid",plan.WindowAt(fri)==null,"拒绝起止相同");
        plan.DateFolder=true;plan.Counter=12;plan.Template="$Y-$M-$D_$H$N$S_###";
        string first=plan.Allocate(fri);File.WriteAllText(first+".test","existing");
        Check("name",Path.GetFileName(first)=="2026-12-25_223000_012.png"&&Path.GetFileName(Path.GetDirectoryName(first))=="2026-12-25","日期分目录、时间与编号展开");
        var pixels=Images.Draw(320,120,dc=>{},Brushes.MidnightBlue);
        Images.Save(first,pixels);plan.Counter=12;
        Check("collision",plan.Allocate(fri).EndsWith("013.png"),"重名向后查找，原图保留");
        Check("reset",plan.Allocate(fri.AddDays(1)).EndsWith("001.png"),"跨日重置编号");
        Check("escape",FilePattern.Render(@"..\..\A:B*?",fri,1).IndexOfAny(Path.GetInvalidFileNameChars())<0,"文件模板仅生成有效文件名");
        foreach(int pos in Enumerable.Range(0,6))
        {
            var result=OverlayText(pixels,"12:05",18,"White",pos,true);var data=new byte[320*120*4];result.CopyPixels(data,320*4,0);
            var covered=Enumerable.Range(0,320*120).Where(i=>data[i*4+2]>200).ToArray();
            double x=covered.Select(i=>i%320).DefaultIfEmpty(-1).Average(),y=covered.Select(i=>i/320).DefaultIfEmpty(-1).Average();
            Check("stamp."+pos,covered.Length>20&&((pos%3) switch{0=>x<100,1=>x>100&&x<220,_=>x>220})&&(pos<3?y<60:y>60),"时间戳落在指定区域");
        }
        plan.DateStamp=true;plan.Gray=true;plan.Colors=16;
        var final=PlanFrame(pixels,plan,fri);SaveOutput(Path.Combine(folder,"frame.prism"),final,94);
        Check("project",Artboard.LoadProject(Path.Combine(folder,"frame.prism")).Render().PixelWidth==320,"时间戳、灰度、量化和保存工程连续执行");
    }
}
