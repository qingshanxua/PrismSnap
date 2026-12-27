using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static PrismSnap.MovieTools;

namespace PrismSnap;
internal static class PauseProof
{
    internal static async Task Run()
    {
        var folder=Directory.CreateDirectory("pauses").FullName;
        var stem=Path.Combine(folder,"clock");
        using var log=new StreamWriter("pauses.tsv"){AutoFlush=true};
        int failures=0;
        void Check(string id,bool ok,string detail){
            log.WriteLine($"pauses.{id}\t{(ok?"PASS":"FAIL")}\t{detail}");
            if(!ok)failures++;
        }
        const int count=12;
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-f","lavfi","-i",
            "color=c=0x126b5d:size=160x96:rate=24:duration=1,drawbox=w=iw:h=ih:color=0xb02445:t=fill:enable='between(n,6,14)'",
            "-an","-c:v","libx264","-preset","ultrafast","-g","48","-pix_fmt","yuv420p","-n",stem+".mkv"});
        CaptureEngine.ClickTrack(stem+"-click.wav",new[]{.25,.625},1,85);
        var mixed=stem+"-mix.mkv";var target=Path.Combine(folder,"clock.mp4");
        await CaptureEngine.Mix(stem+".mkv",new[]{stem+"-click.wav"},mixed,new(){AudioClicks=true},null,1,forJoin:true);
        await CaptureEngine.Join(folder,Enumerable.Repeat(mixed,count),target,22);
        var info=await Inspect(target);
        string trace=stem+".rgb",wave=stem+".pcm";
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i",target,"-map","0:v:0","-vf","scale=1:1,format=rgb24","-fps_mode","passthrough","-f","rawvideo","-n",trace});
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i",target,"-map","0:a:0","-ac","1","-ar","48000","-f","s16le","-n",wave});
        var times=await FrameTimes.Read(target,0,info.Fps,default);
        byte[] colors=File.ReadAllBytes(trace),samples=File.ReadAllBytes(wave);
        if(times==null||times.Stamp.Length*3!=colors.Length)throw new InvalidDataException("Timing samples");
        bool red=false;
        var flashes=new List<double>();var clicks=new List<double>();
        for(int i=0;i<colors.Length;i+=3){
            bool next=colors[i]>colors[i+1];
            if(next!=red)flashes.Add(times.Stamp[i/3]);
            red=next;
        }
        for(int i=0;i<samples.Length;i+=2){
            double time=i/96000d;
            if(Math.Abs((int)BitConverter.ToInt16(samples,i))>=2200&&(clicks.Count==0||time-clicks[^1]>.12))clicks.Add(time);
        }
        var expected=Enumerable.Range(0,count).SelectMany(i=>new[]{i+.25,i+.625}).ToArray();
        static int Error(IEnumerable<double> events,IEnumerable<double> stamps)=>
            (int)Math.Round(events.Zip(stamps,(e,t)=>Math.Abs(e-t)*1000).DefaultIfEmpty(double.PositiveInfinity).Max());
        int video=Error(flashes,expected),sound=Error(clicks,expected),lag=Error(flashes,clicks);
        Check("packets",times.Stamp.Length==24*count&&flashes.Count==24&&clicks.Count==24,
            $"使用同一秒的测试片段模拟 11 次暂停后继续，读回 {times.Stamp.Length} 帧、{flashes.Count} 次颜色变化、{clicks.Count} 个点击");
        Check("length",Math.Abs(info.Duration-count)<.05,$"12 段拼接应为 12 秒，实际 {info.Duration:F4} 秒");
        Check("flash",video<=42,$"24 次画面变化相对原采样时刻最大偏差 {video} 毫秒");
        Check("event",sound<=42,$"24 次点击相对原采样时刻最大偏差 {sound} 毫秒");
        Check("lag",lag<=42,$"画面与点击最大差值 {lag} 毫秒");
        // A 24-bit segment after a 16-bit stream can make an encoder exit
        // successfully with only the first audio section. Verify no such file
        // is published and neither input is removed.
        string damaged=Path.Combine(folder,"changed-depth.mkv");
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i",mixed,"-c:v","copy","-c:a","flac",
            "-sample_fmt","s32","-frame_size","480","-n",damaged});
        var a=File.ReadAllBytes(mixed);var b=File.ReadAllBytes(damaged);
        bool blocked=false;
        string shortFile=Path.Combine(folder,"short-sound.mp4");
        try{await CaptureEngine.Join(folder,new[]{mixed,damaged,damaged},shortFile,22);}
        catch(IOException){blocked=true;}
        bool valid=false;
        if(!blocked){var attempt=await Inspect(shortFile);valid=attempt.Sound&&attempt.AudioDuration>2.95;}
        Check("guard",((blocked&&!File.Exists(shortFile))||valid)&&a.SequenceEqual(File.ReadAllBytes(mixed))&&b.SequenceEqual(File.ReadAllBytes(damaged)) &&
            !Directory.EnumerateFiles(folder,".ps-*").Any(),
            blocked?"混合两种位深时阻止产生短音轨成片，文件未覆盖，原片全部保留":"当前编码器可处理位深变化，三段音频经核对完整");
        if(failures>0)throw new InvalidDataException("Multisegment timing mismatches "+failures);
    }
}
