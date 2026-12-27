using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using PrismSnap;
using static PrismSnap.MovieTools;
internal static class ConverterProof
{
    internal static async Task RunAll()
    {
        using var log=new StreamWriter("convert.tsv"){AutoFlush=true};
        void Check(string key,bool ok,string note){
            log.WriteLine($"convert.{key}\t{(ok?"PASS":"FAIL")}\t{note}");if(!ok)throw new InvalidDataException(key+" "+note);
        }
        string dir=Directory.CreateDirectory("convert").FullName;
        string input=Path.GetFullPath("src.mp4");
        var src=await Inspect(input);
        foreach(var type in new[]{"mp4","wmv","mp3","m4a","gif"}){
            string output=Path.Combine(dir,"转换."+type);
            var edit=Conversion(input,output,src,2,256,128,true);
            double max=0;await Render(edit,src,t=>max=Math.Max(max,t),default);
            var written=await Inspect(output);
            bool a=type=="mp3"||type=="m4a";
            Check(type,written.Width==(a?0:256)&&written.Height==(a?0:144)&&written.Sound==(type!="gif")&&Math.Abs(written.Duration-4)<.21&&max>0,
                $"{type} 回读 {written.Width} × {written.Height}，含音频 {written.Sound}，{N(written.Duration)} 秒，进度 {N(max)}");
        }
        bool invalid=false;
        try{Conversion(input,input,src,1,0,128,false);}catch(IOException){invalid=true;}
        Check("original",invalid&&File.Exists(input),"不允许源文件与目标文件相同");
        invalid=false;
        try{Conversion(input,"fake.mp3",src with{Sound=false},1,0,128,false);}catch(ArgumentException){invalid=true;}
        Check("missing",invalid,"拒绝从静音素材提取音轨");
        Check("time",ProgressText(1,4,TimeSpan.FromSeconds(5)).Contains("00:00:15")&&ProgressText(0,0,TimeSpan.Zero).Contains("准备"),"预计剩余时间和未读取时长的状态");
        Check("bytes",Summary(2048,1024).Contains("50")&&!Summary(1024,2048).Contains("节省"),"源文件和目标大小、节省百分比");
        var fixture=Path.Combine(dir,"bad.mp4");File.WriteAllBytes(fixture,new byte[400]);
        Check("invalid",await KeepInterrupted(fixture,input,Path.Combine(dir,"all.mp4"),(_,_)=>throw new Exception())==null,"无效中间产物不提示保存");
        string existing=Path.Combine(dir,"preexisting.mp4");File.WriteAllText(existing,"reserved");
        string tmp=Path.Combine(dir,"stopped.mp4");
        using var job=new CancellationTokenSource();
        var clock=Stopwatch.StartNew();
        try{
            await Run("ffmpeg",new[]{"-v","error","-nostats","-stats_period","0.15","-progress","pipe:1","-re","-stream_loop","2","-i",input,"-t","12","-c","copy","-n",tmp},
                job.Token,t=>{if(t>.45)job.Cancel();},true);
            throw new InvalidOperationException("did not cancel");
        }catch(OperationCanceledException){}
        var age=await Inspect(tmp);
        Check("gentle",age.Duration>0&&age.Duration<11, "中途停止后封装可解码，时长 "+N(age.Duration)+" 秒");
        string? denied=await KeepInterrupted(tmp,input,existing,(_,_)=>null);
        Check("discard",denied==null&&File.ReadAllText(existing)=="reserved","选择放弃保留原定目标文件");
        bool locked=false;
        try{await KeepInterrupted(tmp,input,existing,(_,_)=>input);}catch(IOException){locked=true;}
        Check("locked",locked&&File.Exists(input)&&File.Exists(tmp),"另存片段二次检查目标，守护源文件");
        var saved=await KeepInterrupted(tmp,input,existing,(_,_)=>Path.Combine(dir,"保留部分.mp4"));
        Check("partial",saved!=null&&File.ReadAllText(existing)=="reserved"&&!File.Exists(tmp)&&Math.Abs((await Inspect(saved)).Duration-age.Duration)<.002,
            "片段另存，时长保持，原目标内容未改动");
        foreach(var ext in new[]{"gif","wmv","mp3","m4a"}){
            var stage=Path.Combine(dir,"stage."+ext);
            File.Copy(Path.Combine(dir,"转换."+ext),stage);
            string? kept=await KeepInterrupted(stage,input,Path.Combine(dir,"target."+ext),(_,_)=>Path.Combine(dir,"部分."+ext));
            Check("keep."+ext,kept!=null&&File.Exists(kept),"已完成的 "+ext+" 容器可通过片段校验和单独保存");
        }
    }
}