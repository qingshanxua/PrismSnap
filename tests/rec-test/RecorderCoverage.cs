using PrismSnap;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;

internal static class RecorderCoverage
{
    static void Require(string name,bool pass,string text)
    {
        File.AppendAllText("recorder.tsv",$"record.{name}\t{(pass?"PASS":"FAIL")}\t{text}\n");
        if(!pass)throw new InvalidDataException(name+" "+text);
    }
    internal static void Settings()
    {
        var pause=RecorderWindow.ParseShortcut("Ctrl+Alt+F8");
        var zoom=RecorderWindow.ParseShortcut("Ctrl+Shift+Z");
        Require("keys",pause==(0x4003u,0x77u)&&zoom==(0x4006u,0x5au),"两组自定义快捷键的修饰键和 Windows 键码");
        var star=RecorderWindow.HaloShape(new(){Star=true,Highlight="#FF0000"});
        var ring=RecorderWindow.HaloShape(new(){Star=false});
        Require("click",star is System.Windows.Shapes.Polygon p&&p.Points.Count==16&&ring is System.Windows.Shapes.Ellipse,"圆形和星形光圈");
        CaptureEngine.FileName=(template,t,n,w,h)=>"录像_"+n.ToString("D3");
        var cfg=new RecordingPrefs{Count=5,Template="录像_###"};
        var f=new CapturePlan(0,0,320,180,24,20,false,"",false,false,".mp4",Environment.CurrentDirectory,Settings:cfg);
        File.WriteAllText("录像_005.mp4","original");
        var next=CaptureEngine.UniqueName(f,new DateTime(2026,1,1));
        Require("counter",Path.GetFileName(next)=="录像_006.mp4"&&cfg.Count==7&&File.ReadAllText("录像_005.mp4")=="original","自定义录制计数及重名跳过");
        File.Delete("录像_005.mp4");CaptureEngine.FileName=null;
    }
    internal static async Task Run()
    {
        var f=new CapturePlan(0,0,320,180,24,18,false,"synthetic",false,false,".mp4",Environment.CurrentDirectory);
        for(int shape=0;shape<=6;shape++)
        {
            int corner=shape==6?4:shape%4;
            var prefs=new RecordingPrefs{Shape=shape%6,CameraCorner=corner,CameraPct=40,Stroke=4,Shadow=shape%2==0,FlipCamera=true,Flush=true};
            string name=$"shape{shape}";
            var a=CaptureEngine.GrabArgs(f with{Settings=prefs},name+".mkv");
            if(corner!=4){
                int start=a.IndexOf("-f");a.RemoveRange(start,a.IndexOf("desktop")-start+1);
                a.InsertRange(start,new[]{"-f","lavfi","-i","color=blue:s=320x180:r=24:d=0.35"});
            }else Require("only",!a.Contains("desktop")&&!a.Contains("gdigrab"),"摄像头全屏模式只请求摄像头源");
            int camera=a.IndexOf("-thread_queue_size");a.RemoveRange(camera,a.IndexOf("video=synthetic")-camera+1);
            a.InsertRange(camera,new[]{"-f","lavfi","-i","color=red:s=160x90:r=24:d=0.35"});
            await MovieTools.Run("ffmpeg",a);
            await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-i",name+".mkv","-frames:v","1","-pix_fmt","rgb24","-f","rawvideo",name+".rgb","-frames:v","1",name+".png"});
            byte[] buf=File.ReadAllBytes(name+".rgb");
            bool Red(int x,int y)=>buf[(320*y+x)*3]>200&&buf[(320*y+x)*3+2]<70;
            bool Blue(int x,int y)=>buf[(320*y+x)*3+2]>160&&buf[(320*y+x)*3]<90;
            int hh=shape is 2 or 3 or 4?128:72;
            int left=corner%2==0?0:192;int top=corner<2?0:180-hh;
            bool center=corner==4?Red(160,90)&&Red(0,0):Blue(160,90)&&Red(left+64,top+hh/2);
            bool edge=corner==4||shape is 0 or 2?true:Blue(left,top);
            Require(name,center&&edge,$"摄像头类型 {shape}，位置 {corner}，画面中心与透明边缘像素");
        }
        CaptureEngine.ClickTrack("00010-click.wav",new[]{.25,.58,1.2},2,70);
        var track=File.ReadAllBytes("00010-click.wav");
        Require("clickSound",track.Length==44+2*48000*2&&track.Skip(44).Take(24000).All(b=>b==0)&&track.Skip(24044).Take(512).Any(b=>b!=0),"2 秒点击音，时间戳 0.25 / 0.58 / 1.2 秒");
        File.Copy("00001-mic.wav","00010-speaker.wav");
        await CaptureEngine.Mix("00001.mkv",new[]{"00010-speaker.wav","00001-mic.wav","00010-click.wav"},"triple.mkv",new(){LoopGain=120,MicGain=165,Boost=true});
        var triple=await MovieTools.Inspect("triple.mkv");
        Require("levels",triple.Sound&&Math.Abs(triple.Duration-4)<.06,"扬声器、麦克风与点击音三轨混音，独立增益与自动增益，时长 "+triple.Duration);
    }
    internal static async Task Process()
    {
        var output=Path.GetFullPath("rec-effects.mp4");
        await CaptureEngine.ApplyVideoEffects("triple.mkv",output,new(){Title=true,Heading="录制演示",Description="步骤 1",TitleLength=1,MaxWidth=240,Sharpen=true},
            new List<ZoomSpan>{new(.5,2.5,3,.5,.5,.2)},true);
        var info=await MovieTools.Inspect(output);
        Require("post",info.Sound&&info.Width==240&&info.Height==136&&Math.Abs(info.Duration-5)<.12,"录制片头、三倍放大和锐化，保存 240×136，时长 "+info.Duration);
    }
}
