using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using D=System.Drawing;
using Box=System.Drawing.Rectangle;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal sealed partial class App
{
    internal async Task CheckComposite(string folder,RecorderWindow studio,Action<string,bool,string> check)
    {
        var center=new CaptureDisplay(new(0,0,3840,2160),new(0,0,3840,2090),true,"center");
        var left=new CaptureDisplay(new(-1080,-520,1080,1920),new(-1022,-520,1022,1920),false,"portrait");
        var right=new CaptureDisplay(new(3840,728,1920,1080),new(3840,762,1920,1046),false,"right");
        var all=new Box(-1080,-520,6840,2680);
        var scene=new ScreenLayout(all,new[]{center,left,right},new D.Point(-3,98));
        var drop=new ScreenLayout(new(0,0,5760,2160),new[]{center,right},new D.Point(79,90));
        var replaced=scene with{Displays=new[]{center,left with{Id="other-panel"},right}};
        var taskbar=scene with{Displays=new[]{center,left with{Work=new(-1080,-520,1080,1872)},right}};
        var single=new ScreenLayout(center.Bounds,new[]{center},new D.Point(2,2));
        var target=new Box(-56,-37,143,108);
        var local=new Box(5,15,160,72);
        var stamp=new ScreenFootprint(scene,target);
        check("stamp",stamp.Matches(scene with{Pointer=new(1745,727),Displays=new[]{left,right,center}})&&
            !stamp.Matches(drop)&&!stamp.Matches(replaced)&&stamp.Matches(taskbar)&&new ScreenFootprint(scene,local).Matches(single),
            "只比较所选屏幕及实际覆盖范围。指针位置、枚举顺序和不相关屏幕不影响局部选区");
        var world=new ScreenFootprint(scene,all,true);
        check("stampAll",!world.Matches(drop)&&!world.Matches(replaced)&&!world.Matches(scene with{All=new(-1080,-520,6840,2700)}),
            "整个桌面检测屏幕断开、同坐标替换与桌面扩大");
        check("stampTaskbar",!new ScreenFootprint(scene,left.Work,false,true).Matches(taskbar),"排除任务栏时跟踪工作区变化");
        var seen=new List<Box>();
        D.Bitmap Draw(Box box,bool pointer){
            if(pointer)throw new InvalidOperationException();
            var buffer=new D.Bitmap(box.Width,box.Height,D.Imaging.PixelFormat.Format32bppRgb);
            using var g=D.Graphics.FromImage(buffer);
            g.Clear(D.Color.Fuchsia);
            ScreenFrame.Draw(scene,g,box,(canvas,part,dest)=>{
                seen.Add(part);
                int i=Array.FindIndex(scene.Displays,x=>x.Bounds.Contains(part));
                if(i<0||dest.X!=part.X-box.X||dest.Y!=part.Y-box.Y)throw new InvalidDataException("跨屏偏移错误");
                var show=scene.Displays[i];var save=canvas.Save();
                canvas.SetClip(new Box(dest,part.Size));
                canvas.TranslateTransform(dest.X-part.X,dest.Y-part.Y);
                static D.SolidBrush Color(int rgb)=>new(D.Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255));
                using var bar=Color(new[]{0x2D3851,0x8D4245,0xE89621}[i]);
                using var field=Color(new[]{0x237E75,0x4673BC,0x5F477D}[i]);
                canvas.FillRectangle(bar,show.Bounds);canvas.FillRectangle(field,show.Work);
                var rim=show.Work;
                canvas.FillRectangle(D.Brushes.White,rim.Left,rim.Top,1,rim.Height);
                canvas.FillRectangle(D.Brushes.White,rim.Left,rim.Top,rim.Width,1);
                canvas.FillRectangle(D.Brushes.OrangeRed,rim.Right-1,rim.Top,1,rim.Height);
                canvas.FillRectangle(D.Brushes.OrangeRed,rim.Left,rim.Bottom-1,rim.Width,1);
                canvas.FillRectangle(D.Brushes.Yellow,rim.Left+3,rim.Top+5,9,7);
                canvas.Restore(save);
            });
            return buffer;
        }
        var dir=Directory.CreateDirectory(Path.Combine(folder,"triple")).FullName;
        foreach(var (mode,expected) in new[]{("full",all),("monitor",left.Bounds),("workarea",left.Work),("last",target)}){
            if(mode=="last")Snip.PlanArea(scene,"rect",0,0,(_,_)=>new Snip.Selection(target));
            seen.Clear();
            var image=await Snip.TakeOn(scene,Draw,mode);
            var wanted=scene.Displays.Select(x=>Box.Intersect(expected,x.Bounds)).Where(x=>x.Width>0&&x.Height>0);
            check("triple."+mode,image!=null&&image.PixelWidth==expected.Width&&image.PixelHeight==expected.Height&&seen.SequenceEqual(wanted),
                $"三屏分区 {mode}，{expected.Width} × {expected.Height}，实际读取 {seen.Count} 个矩形，未读屏幕间隙");
            Images.Save(Path.Combine(dir,mode+".png"),image!);
        }
        seen.Clear();
        bool a=false,b=false;
        try{await Snip.TakeOn(replaced,Draw,"last");}catch(InvalidOperationException){a=true;}
        try{Snip.PlanArea(drop,"last",0,0);}catch(InvalidOperationException){b=true;}
        check("repeat",a&&b&&seen.Count==0&&Snip.LastBounds==target,"屏幕替换后重复截图、拔屏后重复定时任务均在取帧前停止");
        foreach(string stage in new[]{"before","during","between"}){
            var plan=new SeriesPlan{Capture="rect",Folder=Path.Combine(dir,stage),Controls=false,Taskbar=false,Limit=2,
                Template="session_#",IntervalMs=200,Exit=true,Open=true};
            var trace=new List<string>();int captures=0,queries=0;
            ScreenLayout Watch()=>++queries>(stage=="before"?0:stage=="during"?1:2)?replaced:scene;
            var rig=new PlanHarness((bounds,cursor)=>{
                captures++;using var image=Draw(bounds,cursor);return Snip.Convert(image);
            },Effect:trace.Add,Layout:Watch);
            bool stopped=false;
            try{await RunPlan(plan,target,series=new(),rig,stamp);}catch(InvalidOperationException ex){stopped=ex.Message.Contains("显示区域");}
            int written=Directory.Exists(plan.Folder)?Directory.GetFiles(plan.Folder,"*.png").Length:0;
            check("disconnect."+stage,stopped&&captures==(stage=="before"?0:1)&&written==(stage=="between"?1:0)&&
                !trace.Any(x=>x=="exit"||x.StartsWith("open:"))&&series==null,
                $"测试取帧 {stage} 替换屏幕。已读 {captures} 帧，保存 {written} 帧，不继续采集、打开目录或退出程序");
        }
        studio.CheckRecordingLayout(scene,drop,replaced,taskbar,check);
    }
}
public partial class RecorderWindow
{
    internal void CheckRecordingLayout(ScreenLayout source,ScreenLayout drop,ScreenLayout replaced,ScreenLayout taskbar,
        Action<string,bool,string> check)
    {
        var rect=source.Displays[1].Work;
        CapturePlan Plan(Box r)=>new(r.X,r.Y,r.Width&~1,r.Height&~1,20,16,true,"",false,false,".mp4","");
        var main=Plan(source.Displays[0].Bounds);
        var work=Plan(rect);
        var frame=DisplayPlan(work,source,5,false)!;
        check("recordingScope",frame.Matches(source)&&!frame.Matches(taskbar)&&!frame.Matches(drop)&&
            !frame.Matches(replaced)&&DisplayPlan(main,source,0,false)!.Matches(drop),
            "录屏分辨主屏、竖屏工作区、任务栏位置和同坐标替换，不影响未变的主屏");
        var follow=main with{Settings=new(){TrackRegion=true,AcrossScreens=true}};
        check("wideFollow",!DisplayPlan(follow,source,0,false)!.Matches(drop)&&
            !DisplayPlan(Plan(source.All),source,3,false)!.Matches(drop)&&DisplayPlan(main,source,0,false)!.Matches(drop),
            "跨屏跟随和全部屏幕需要保留完整显示布局");
        bool invalid=false;
        try{DisplayPlan(work,taskbar,5,false);}catch(InvalidOperationException e){invalid=e.Message==DisplayLost;}
        check("staleMenu",invalid,"列表刷新前抢先启动时校验工作区尺寸，旧尺寸不启动");
        check("audioOnly",DisplayPlan(main with{Extension=".mp3"},source,0,false)==null&&
            DisplayPlan(main with{Camera="test",Settings=new(){CameraCorner=4}},source,0,false)==null,
            "纯音频和纯摄像头的计划不采集桌面，不受桌面变更影响");
        try{
            recordingArea=frame;running=waiting=busy=powerOnce=true;delay=new CancellationTokenSource();
            MonitorUpdate(source);
            check("waitSame",!delay.IsCancellationRequested&&!displayLost&&powerOnce,"相同显示配置不打断预约");
            MonitorUpdate(replaced);
            check("waitStop",delay.IsCancellationRequested&&displayLost&&interrupted&&!powerOnce&&!scheduledFinish,
                "等待开始时替换屏幕，取消计时且清除完成后电源操作");
            running=waiting=busy=false;ClearPlan();delay.Dispose();delay=null;
            recordingArea=frame;running=busy=powerOnce=true;
            MonitorUpdate(drop);
            bool blocked=false;
            try{RequireRecordingArea();}catch(InvalidOperationException){blocked=true;}
            check("liveStop",blocked&&!CheckRecordingArea(true,source)&&interrupted&&!powerOnce&&displayLost,
                "模拟切换片段时移除屏幕，再接入也不沿用已失效的录制计划");
        }finally{running=waiting=busy=false;delay?.Dispose();delay=null;ClearPlan();}
    }
}
