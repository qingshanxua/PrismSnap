using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
namespace PrismSnap;

internal sealed partial class CaptureEngine
{
    internal static async Task FinishCheck()
    {
        using var log=new StreamWriter("finish.tsv"){AutoFlush=true};
        void Check(string id,bool value,string desc)
        {
            log.WriteLine($"finish.{id}\t{(value?"PASS":"FAIL")}\t{desc}");
            if(!value)throw new InvalidDataException(id);
        }
        string home=Directory.CreateDirectory("file-handling").FullName;
        CaptureEngine Existing(){
            var engine=new CaptureEngine(new CapturePlan(5,5,384,216,24,20,false,"",false,false,".mp4",home));
            string file=Path.Combine(engine.folder,"00001-mix.mkv");
            File.Copy("00001-mix.mkv",file);engine.pieces.Add(file);engine.priorDuration=4;
            return engine;
        }
        var current=Existing();
        Check("info",current.Length==4&&current.Segments==1&&current.TemporaryBytes==new FileInfo("00001-mix.mkv").Length,"待保存窗口显示实际段数、总时长和片段大小");
        string prior=Path.Combine(home,"existing.mp4");File.WriteAllText(prior,"guard");
        try{await current.Finish(prior);throw new Exception("conflict accepted");}
        catch(IOException){Check("collision",File.ReadAllText(prior)=="guard"&&current.Segments==1,"冲突时已保存片段与目标文件均保留");}
        try{await current.Finish(Path.Combine(home,"wrong.wmv"));throw new Exception("suffix accepted");}
        catch(IOException){Check("suffix",current.Segments==1&&File.Exists(current.pieces.Single()),"拒绝格式不匹配且可重复保存");}
        var saved=Path.Combine(home,"改名保存 01.mp4");
        var result=await current.Finish(saved);var media=await MovieTools.Inspect(result);
        Check("as",result==saved&&media.Width==384&&media.Height==216&&media.Sound&&Math.Abs(media.Duration-4)<.10,"重试另存中文路径，检查画幅、音频和时长");
        Check("clean",!Directory.Exists(current.folder)&&File.Exists(result),"成功后删除本次录制的中间轨道");
        var fallback=Existing();
        try{await fallback.Finish(Path.Combine(home,"stopped.mp4"),new System.Threading.CancellationToken(true));throw new Exception();}
        catch(OperationCanceledException){Check("abort",fallback.Segments==1&&!File.Exists(Path.Combine(home,"stopped.mp4")),"取消 MP4 保存时保留原始轨道");}
        double high=0;
        var alternate=await fallback.Finish(Path.Combine(home,"alternate.wmv"),default,t=>high=Math.Max(t,high),true);
        var wm=await MovieTools.Inspect(alternate);
        Check("wmv",Math.Abs(wm.Duration-4)<.25&&wm.Width==384&&wm.Sound&&high>0,"切换到 WMV 并保留声音和进度报告，时长 "+MovieTools.N(wm.Duration));
        var drop=Existing();
        var owned=drop.pieces.Single();
        string other=Path.Combine(drop.folder,"keep.txt");
        File.WriteAllText(other,"unchanged");
        drop.Discard();
        Check("discard",drop.Segments==0&&!File.Exists(owned)&&File.ReadAllText(other)=="unchanged"&&File.Exists(result),"放弃只移除本次生成的轨道，不碰其他文件");
        await Join(Environment.CurrentDirectory,new[]{"sound-only.mkv"},Path.Combine(home,"small.mp3"),20,96);
        var rate=await MovieTools.Run("ffprobe",new[]{"-v","error","-select_streams","a","-show_entries","stream=bit_rate","-of","default=nw=1:nk=1",Path.Combine(home,"small.mp3")});
        Check("bitrate",rate.Trim()=="96000","使用 ffprobe 复核 MP3 码率为 96 kbps");
    }
}