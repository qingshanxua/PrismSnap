using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using BoxRect=System.Drawing.Rectangle;
namespace PrismSnap;
internal sealed partial class App
{
    // Exercise the actual scheduling loop with deterministic images. No screen access.
    async Task PlanProof(string dir,Action<System.Windows.Window,string,int,int> view)
    {
        if(!Testing)throw new InvalidOperationException();
        void Check(string id,bool pass,string detail)
        {
            File.AppendAllText(Path.Combine(dir,"runner.tsv"),"runner."+id+"\t"+(pass?"PASS":"FAIL")+"\t"+detail+"\n");
            if(!pass)throw new Exception(id+" "+detail);
        }
        var source=CodecChecks.Fixture();
        var rect=new BoxRect(-320,90,232,124);
        var week=new DateTime(2026,4,3,23,59,59,200);
        string folder=Path.Combine(dir,"runtime");
        SeriesPlan Example(string name)=>new(){
            Folder=Path.Combine(folder,name),Width=232,Height=124,Controls=false,Taskbar=false,Limit=1,IntervalMs=200,
            Template="frame_##_{width}_{height}"};
        var actual=Example("clock");actual.Limit=3;actual.Cursor=true;
        var watch=Stopwatch.StartNew();int events=0;
        await RunPlan(actual,rect,series=new(),new((box,cursor)=>{
            if(box!=rect||!cursor)throw new Exception("fixture selection mismatch");events++;return source;
        }));
        Check("realtime",events==3&&actual.Counter==4&&watch.ElapsedMilliseconds>=385&&Directory.GetFiles(actual.Folder).Length==3,
            "使用实时钟，限定 3 张、间隔至少 200 ms，耗时 "+watch.ElapsedMilliseconds+" ms");
        Check("dimensions",Directory.GetFiles(actual.Folder).All(p=>Path.GetFileName(p).EndsWith("_232_124.png")&&Images.Load(p).PixelHeight==124),
            "按真实框选宽高命名并重新解码");
        var c=Example("cross");c.Scheduled=true;c.Start=week;c.End=week.AddSeconds(2);c.IntervalMs=400;c.Limit=4;c.DateFolder=true;
        DateTime now=week.AddMilliseconds(-600);
        DateTime? first=null,last=null;
        Task Delay(int ms,CancellationToken token){token.ThrowIfCancellationRequested();now=now.AddMilliseconds(ms);return Task.CompletedTask;}
        await RunPlan(c,rect,series=new(),new((_,_)=>{first??=now;last=now;return source;},()=>now,Delay));
        Check("window",first==week&&last==week.AddMilliseconds(1200),"开始时间之前等待，按 0.4 秒间隔采集 4 帧");
        Check("midnight",new[]{"2026-04-03","2026-04-04"}.All(d=>Directory.GetFiles(Path.Combine(c.Folder,d)).Length==2&&
            File.Exists(Path.Combine(c.Folder,d,"frame_01_232_124.png"))),"跨午夜每日建目录，次日序号归一");
        var precise=Example("fractional");precise.IntervalMs=253;precise.Limit=5;precise.Scheduled=true;
        precise.Start=week.AddMilliseconds(137);precise.End=week.AddSeconds(6);
        now=week;var instants=new System.Collections.Generic.List<double>();
        await RunPlan(precise,rect,series=new(),new((_,_)=>{instants.Add((now-week).TotalMilliseconds);return source;},()=>now,Delay));
        Check("fraction",instants.SequenceEqual(new double[]{137,390,643,896,1149}),"起点延后 137 ms，253 ms 间隔采样，模拟时钟毫秒 "+string.Join(" / ",instants));
        var w=Example("end");w.Limit=0;w.Scheduled=true;w.Start=week;w.End=week.AddSeconds(1);now=week;
        await RunPlan(w,rect,series=new(),new((_,_)=>source,()=>now,Delay));
        Check("stop",now==w.End&&Directory.GetFiles(w.Folder).Length==5,"到达计划结束时立即停止，未产生额外帧");
        w=Example("duration");w.Limit=0;w.Duration=1;now=week;
        await RunPlan(w,rect,series=new(),new((_,_)=>source,()=>now,Delay));
        Check("duration",now==week.AddSeconds(1)&&Directory.GetFiles(w.Folder).Length==5,"连续任务按持续时间结束");
        var stop=series=new CancellationTokenSource();now=week;paused=true;
        int calls=0,waits=0;
        var p=Example("pause");p.Limit=0;
        await RunPlan(p,rect,stop,new((_,_)=>{calls++;return source;},()=>now,(ms,t)=>{
            waits++;if(waits==3)paused=false;if(waits==4)stop.Cancel();return Delay(ms,t);
        }));
        Check("pause",waits==4&&calls==1&&Directory.GetFiles(p.Folder).Length==1,"先暂停三次等待，恢复后仅写一帧再取消");
        Check("release",series==null&&!paused,"停止后清理计时和取消状态，可再次启动");
        var pending=Example("replace");pending.Limit=0;pending.Scheduled=true;pending.Start=week.AddDays(1);pending.End=pending.Start.AddHours(1);
        currentPlan=RunPlan(pending,rect,series=new(),new((_,_)=>source,()=>week,(ms,t)=>Task.Delay(-1,t)));
        Check("waiting",series!=null&&!currentPlan.IsCompleted,"远期计划处于等待中");
        await EndPreviousPlan();
        Check("replace",series==null&&currentPlan==null&&!Directory.Exists(pending.Folder),"重新设置前取消并等待旧任务退出，未写提前帧");
        var effects=new System.Collections.Generic.List<string>();
        foreach(var (show,taskbar) in new[]{(true,true),(true,false),(false,true),(false,false)}){
            string name="panel-"+(show?"1":"0")+(taskbar?"1":"0");
            var options=Example(name);options.Open=options.Exit=options.Border=options.PreventSleep=true;options.Taskbar=taskbar;options.Controls=show;
            effects.Clear();await RunPlan(options,rect,series=new(),new((_,_)=>source,Effect:effects.Add));
            var expected=new System.Collections.Generic.List<string>();
            if(show||taskbar)expected.Add("monitor:"+taskbar+":"+(show?"Normal":"Minimized"));
            expected.AddRange(new[]{"awake","flash","restore","saved:1","open:"+name,"exit"});
            Check(name,effects.SequenceEqual(expected),"正常结束时按顺序请求 "+string.Join(" → ",effects));
        }
        var interrupted=Example("interrupted");interrupted.Controls=interrupted.PreventSleep=interrupted.Exit=interrupted.Open=true;
        effects.Clear();await RunPlan(interrupted,rect,series=new(),new((_,_)=>{series!.Cancel();return source;},Effect:effects.Add));
        Check("abortEffects",effects.Contains("restore")&&effects.Contains("saved:0")&&!effects.Any(x=>x.StartsWith("open:")||x=="exit")&&!Directory.Exists(interrupted.Folder),
            "中断后释放唤醒状态，不打开目录、不发出退出请求");
        await PlanBarProof(dir,view,Check);
        foreach(var format in ImageCodec.ExportTypes){
            var test=Example("encode-"+format);test.Format=format;test.Sampling=2;test.SharpYuv=true;test.DateStamp=true;
            await RunPlan(test,rect,series=new(),new((_,_)=>source));
            var path=Directory.GetFiles(test.Folder).Single();
            var bytes=File.ReadAllBytes(path);
            bool result=format switch{
                "pdf"=>bytes.AsSpan().StartsWith("%PDF"u8),
                "prism"=>Artboard.LoadProject(path).Render().PixelHeight==124,
                _=>ImageCodec.Load(path).PixelWidth==232
            };
            Check("save."+format,result,format.ToUpperInvariant()+" 由调度循环写入，回读文件 "+bytes.Length+" 字节");
            if(format=="jpg"){
                int marker=Enumerable.Range(0,bytes.Length-16).First(n=>bytes[n]==255&&bytes[n+1]==192);
                Check("sampling",bytes[marker+11]==0x22,"JPEG 图像帧头验证 4:2:0 采样");
            }
        }
    }
}
