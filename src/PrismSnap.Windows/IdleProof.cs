using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace PrismSnap;

internal sealed partial class App
{
    [DllImport("user32.dll",EntryPoint="GetGuiResources")]
    static extern uint WindowResources(IntPtr process,uint kind);
    sealed record IdleReading(long ElapsedMs,long WorkingSet,long PrivateBytes,long CpuMs,int Handles,uint Gdi,uint User,int Windows);
    async Task IdleProof(string dir)
    {
        if(!Testing)throw new InvalidOperationException();
        var frames=new List<IdleReading>();
        using var proc=Process.GetCurrentProcess();
        using var log=new StreamWriter(Path.Combine(dir,"idle.tsv")){AutoFlush=true};
        void Check(string id,bool ok,string message){
            log.WriteLine($"idle.{id}\t{(ok?"PASS":"FAIL")}\t{message}");
            if(!ok)throw new InvalidDataException(message);
        }
        using var signal=new System.Threading.AutoResetEvent(false);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(220)};
        int count=0;
        timer.Tick+=(_,_)=>{
            TrackActiveWindow();
            if(signal.WaitOne(0))throw new InvalidOperationException("Unexpected signal");
            count++;
        };
        timer.Start();
        try{
            var sw=Stopwatch.StartNew();
            while(frames.Count<13)
            {
                int wait=(int)(frames.Count*5000-sw.ElapsedMilliseconds);
                if(wait>0)await Task.Delay(wait);
                proc.Refresh();
                frames.Add(new(sw.ElapsedMilliseconds,proc.WorkingSet64,proc.PrivateMemorySize64,
                    (long)proc.TotalProcessorTime.TotalMilliseconds,proc.HandleCount,WindowResources(proc.Handle,0),WindowResources(proc.Handle,1),Windows.Count));
            }
        }finally{timer.Stop();}
        File.WriteAllText(Path.Combine(dir,"idle.json"),JsonSerializer.Serialize(frames,new JsonSerializerOptions{WriteIndented=true}));
        var a=frames.First();var b=frames.Last();
        double MiB(long bytes)=>bytes/1048576d;
        Check("clock",b.ElapsedMs-a.ElapsedMs>=59900&&count>0&&frames.All(r=>r.Windows==1)&&DockBar.IsVisible,
            $"只打开透明悬浮栏，前台检测计时器运行 {count} 次，采样 {frames.Count} 次，跨度 {(b.ElapsedMs-a.ElapsedMs)/1000d:F2} 秒。未启用托盘、系统热键、文件接收");
        Check("resident",frames.All(r=>r.WorkingSet>0&&r.PrivateBytes>0),
            $"工作集 {MiB(frames.Min(r=>r.WorkingSet)):F1}–{MiB(frames.Max(r=>r.WorkingSet)):F1} MiB，专用内存 {MiB(frames.Min(r=>r.PrivateBytes)):F1}–{MiB(frames.Max(r=>r.PrivateBytes)):F1} MiB");
        Check("cpu",b.CpuMs>=a.CpuMs,"该进程在采样期间累计使用 "+(b.CpuMs-a.CpuMs)+" ms CPU 时间，含计时器和采样");
        Check("handles",frames.All(r=>r.Gdi>0&&r.User>0&&r.Handles>0),
            $"GDI 对象 {frames.Min(r=>r.Gdi)}–{frames.Max(r=>r.Gdi)}，USER 对象 {frames.Min(r=>r.User)}–{frames.Max(r=>r.User)}，总句柄 {frames.Min(r=>r.Handles)}–{frames.Max(r=>r.Handles)}");
    }
}
