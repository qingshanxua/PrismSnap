using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using PrismSnap;

// Reproduce five distinct interruption points with synthetic tracks only.
internal static class RecoveryProof
{
    internal static async Task Run()
    {
        using var log=new StreamWriter("recovery.tsv"){AutoFlush=true};
        void Check(string id,bool ok,string detail){
            log.WriteLine($"rebuild.{id}\t{(ok?"PASS":"FAIL")}\t{detail}");
            if(!ok)throw new InvalidDataException(detail);
        }
        string dir=Directory.CreateDirectory(Path.GetFullPath("rescue")).FullName;
        string session=Directory.CreateDirectory(Path.Combine(dir,".prismsnap-20261226-090908-acde22")).FullName;
        string Stem(int id)=>Path.Combine(session,id.ToString("00000"));
        void Damaged(string path)=>File.WriteAllBytes(path,new byte[]{0x42,0x21,0xfa,0xb4,0x66});
        void Sound(string path,params double[] at)=>CaptureEngine.ClickTrack(path,at,3,80);
        string one=Stem(1),two=Stem(2),three=Stem(3),four=Stem(4),five=Stem(5);
        File.Copy("00001.mkv",one+".mkv");
        Damaged(one+"-mix.mkv");Damaged(one+"-mic.wav");
        Sound(one+"-speaker.wav",.875,1.5,2.125);Sound(one+"-click.wav",.375);
        var offsets=new Dictionary<string,double>{{one+"-speaker.wav",.375},{one+"-click.wav",.125}};
        var snapshot=SegmentTiming.Capture(one,offsets,1.5,new RecordingPrefs{LoopGain=70,MicGain=90,AudioBitrate=192});
        snapshot.Write(one);
        (snapshot with {Maximum=2}).Write(one);
        Check("clock",SegmentTiming.Read(one)==snapshot&&snapshot.Adjustments(one)[one+"-click.wav"]==.125&&snapshot.Settings().LoopGain==70,
            "录制结束、混合中断，保留首份有效偏移、时长及增益");
        Damaged(two+".mkv");Sound(two+"-mic.wav",.6,2.4);
        File.WriteAllText(two+".sync.json","{");
        File.Copy("00001.mkv",three+".mkv");Sound(three+"-click.wav",.75,1.8);
        File.WriteAllText(three+".sync.json",@"{""Version"":1,""Maximum"":-200}");
        Damaged(four+".mkv");Damaged(four+"-click.wav");
        File.WriteAllText(four+".sync.json",new string('X',6000));
        Check("invalid",new[]{two,three,four}.All(file=>SegmentTiming.Read(file)==null),"忽略截断、越界和超大同步表");
        Sound(five+"-mic.wav",.8);File.Copy("00001.mkv",five+".mkv");
        await CaptureEngine.Mix(five+".mkv",new[]{five+"-mic.wav"},five+"-mix.mkv",null,null,1.7,forJoin:true);
        Damaged(five+"-mic.wav");
        File.WriteAllText(Path.Combine(session,"private-other.wav"),"unrelated");
        var spare=Directory.CreateDirectory(Path.Combine(dir,".prismsnap-wrong")).FullName;
        Damaged(Path.Combine(spare,"00001.mkv"));
        var sessions=Recovery.Sessions(dir);
        Check("filter",sessions.SequenceEqual(new[]{session}),"只接收带正确日期、标识符和已知录制分片的目录");
        Dictionary<string,string> State()=>Directory.EnumerateFiles(session).ToDictionary(f=>f,f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
        var old=State();
        var result=await Recovery.Save(session);
        Check("counts",result.Files.Count==4&&result.Incomplete==2&&result.Skipped==1,"五段混合故障，完整恢复两段，部分恢复两段，整段损坏跳过一段");
        var preserved=State();
        Check("bytes",old.Count==preserved.Count&&old.All(kv=>preserved.GetValueOrDefault(kv.Key)==kv.Value)&&
            Directory.GetFiles(dir).OrderBy(f=>f).SequenceEqual(result.Files),"保留全部 "+old.Count+" 个原始文件，逐份校验字节一致及无残留中间文件");
        foreach(var p in new[]{(1,1.5,true),(2,3.0,false),(3,4.0,true),(5,1.7,true)}){
            var name=result.Files.Single(f=>f.EndsWith("_"+p.Item1.ToString("00000")+(p.Item3?".mp4":".mp3")));
            var info=await MovieTools.Inspect(name);
            Check("track"+p.Item1,info.Sound&&info.Width==(p.Item3?384:0)&&Math.Abs(info.Duration-p.Item2)<.16,
                $"第 {p.Item1} 段重读 {Path.GetExtension(name)}，含有效声轨，长度 {info.Duration:0.000} 秒");
        }
    }
}
