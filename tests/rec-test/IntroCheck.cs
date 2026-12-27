using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using static PrismSnap.MovieTools;
namespace PrismSnap;
internal sealed partial class CaptureEngine
{
    internal static void IntroPrepare()
    {
        var theme=new CardStyle("PRISMSNAP   /   SESSION 02",Size:86,Gradient:false,Background:"#135B54",Ink:"#F8E0A3",
            HeaderFace:new("Segoe UI",23,true,false,false,true,"#A6F4DB"),DetailFace:new("Microsoft YaHei UI",34,false,true,false,false,"#FFFFFF"));
        var card=TimelineWindow.DesignCard(384,216,new("素材整理","演示录制",0,1,theme));
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(card));using var file=File.Create("intro.png");enc.Save(file);
    }
    internal static async Task IntroCheck()
    {
        using var log=new StreamWriter("intro.tsv"){AutoFlush=true};
        void Check(string key,bool ok,string detail){
            log.WriteLine($"intro.{key}\t{(ok?"PASS":"FAIL")}\t{detail}");if(!ok)throw new InvalidDataException(key);
        }
        var path=Environment.CurrentDirectory;
        var p=new CapturePlan(0,0,384,216,24,19,true,"",false,true,".mp4",path,Settings:new(){Title=true,NarrateTitle=true,Heading="素材整理",TitleLength=1});
        var manual=p with{Settings=p.Settings! with{ManualTitle=true,NarrateTitle=false}};
        Check("manual",LiveIntro(manual,false)&&!LiveIntro(manual,true),"手动片头只用于普通录制，定时录制仍按设定时长");
        Check("speech",LiveIntro(p,false)&&LiveIntro(p,true)&&!LiveIntro(p with{Mic=false},false)&&!LiveIntro(p with{Extension=".mp3"},false),"只有视频模式且选择有效声源时采集片头音频");
        var engine=new CaptureEngine(p);
        string sound=Path.Combine(engine.Folder,"00001-mic.wav");
        await Run("ffmpeg",new[]{"-loglevel","error","-f","lavfi","-i","anoisesrc=c=white:r=48000:d=1:a=0.14:s=19","-ac","2","-n",sound});
        await engine.WriteIntro(File.ReadAllBytes("intro.png"),1,new[]{sound});
        var intro=await Inspect(engine.pieces.Single());
        Check("file",intro.Sound&&Math.Abs(intro.Duration-1)<.08&&engine.prepended,"独立片头 1 秒，合成噪声模拟解说，无真实录音");
        foreach(int index in new[]{2,3}){
            string next=Path.Combine(engine.Folder,$"{index:00000}-mix.mkv");
            string raw=Path.Combine(engine.Folder,$"{index:00000}.mkv");
            string silent=Path.Combine(engine.Folder,$"{index:00000}-click.wav");
            await Run("ffmpeg",new[]{"-loglevel","error","-i","src.mp4","-t","1","-an","-c:v","libx264","-preset","ultrafast","-n",raw});
            ClickTrack(silent,Array.Empty<double>(),1,0);
            await Mix(raw,new[]{silent},next,engine.Prefs,maximum:1,forJoin:true);
            engine.pieces.Add(next);
        }
        var final=await engine.Finish(Path.Combine(path,"narrated.mp4"));
        var combined=await Inspect(final);
        Check("one",combined.Sound&&Math.Abs(combined.Duration-3)<.25,"片头和两段正片合成，片头没有重复插入，时长 "+N(combined.Duration));
        await Run("ffmpeg",new[]{"-loglevel","error","-i",final,"-f","s16le","-ar","8000","-ac","1","-n","narration.raw"});
        var bytes=File.ReadAllBytes("narration.raw");
        Check("length",Math.Abs(combined.AudioDuration-3)<.05 && bytes.Length>=47500,
            "片头解说与两段静音音轨完整，解码后有效时长 "+N(combined.AudioDuration)+" 秒");
        double Rms(int n)=>Math.Sqrt(Enumerable.Range(n,3000).Average(i=>Math.Pow(BitConverter.ToInt16(bytes,2*i)/32768d,2)));
        Check("track",Rms(1000)>.01&&Rms(12800)<.0002,"有效信号只出现在首秒，实测 RMS "+N(Rms(1000))+" / "+N(Rms(12800)));
        await Run("ffmpeg",new[]{"-loglevel","error","-i",final,"-ss","0.5","-frames:v","1","-f","rawvideo","-pix_fmt","rgb24","-n","intro.rgb"});
        var pixels=File.ReadAllBytes("intro.rgb");
        Check("color",pixels.Length==384*216*3&&Math.Abs(pixels[0]-19)<6&&Math.Abs(pixels[1]-91)<6&&Math.Abs(pixels[2]-84)<6,"从合成视频第半秒取帧，背景 RGB 与设计值一致");
    }
}