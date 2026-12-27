using System;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using PrismSnap;
using static PrismSnap.MovieTools;
internal static class MovingTest
{
    internal static async Task Run()
    {
        using var log=new StreamWriter("motion.tsv"){AutoFlush=true};
        void Check(string key,bool ok,string detail){
            log.WriteLine($"motion.{key}\t{(ok?"PASS":"FAIL")}\t{detail}");
            if(!ok)throw new InvalidDataException(key+" "+detail);
        }
        await DisplayVideo.Trace(Check);
        var initial=new Rectangle(140,60,200,120);
        var desk=new Rectangle(-500,-40,1000,420);
        var single=new MovingSource(initial,new Rectangle(0,0,500,350),16,false);
        var motion=new MovingSource(initial,desk,16,false);
        Check("stable",motion.Follow(new Point(249,95))==initial,"鼠标小幅移动不会让边界漂移");
        Check("screen",single.Follow(new Point(-360,200)).Left==0,"单屏模式在屏幕边界停止");
        Check("left",motion.Follow(new Point(-480,-150)).Location==desk.Location,"跨屏到左上方负坐标，保持取景框尺寸");
        var last=motion.Follow(new Point(4000,380));
        Check("right",last.Right==desk.Right&&last.Bottom==desk.Bottom&&last.Size==initial.Size,"右下边界钳制，无黑边");
        bool denied=false;
        try{_=new MovingSource(initial,new(0,0,260,260),16,false);}catch(ArgumentException){denied=true;}
        Check("limit",denied,"拒绝超出授权录制屏幕范围的初始框");
        var p=new CapturePlan(initial.X,initial.Y,initial.Width,initial.Height,16,17,false,"",false,false,".mp4",Environment.CurrentDirectory,
            Settings:new(){TrackRegion=true,AcrossScreens=true});
        string path=Path.GetFullPath("follow.mkv");
        var args=CaptureEngine.GrabArgs(p,path);
        Check("mode",args.Contains("pipe:0")&&!args.Contains("desktop"),"移动区域只输入裁好的 BGRA 帧");
        var camera=CaptureEngine.GrabArgs(p with{Camera="test",Settings=new(){TrackRegion=true,CameraCorner=4}},"test.mkv");
        Check("camera",camera.Contains("video=test")&&!camera.Contains("pipe:0")&&!camera.Contains("desktop"),"摄像头全屏与桌面移动取景互斥");
        using var process=Launch("ffmpeg",args);
        var errors=process.StandardError.ReadToEndAsync();
        int cyan=0,red=0;
        var push=motion.Send(process.StandardInput.BaseStream,(g,box,n)=>{
            if(box.X>0){g.Clear(Color.Teal);cyan++;}else{g.Clear(Color.Crimson);red++;}
            if(n==15)motion.Follow(new Point(-420,100));
        },32);
        await push.WaitAsync(TimeSpan.FromSeconds(30));await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        if(process.ExitCode!=0)throw new Exception(await errors);
        var info=await Inspect(path);
        Check("video",cyan==16&&red==16&&info.Width==200&&info.Height==120&&info.Duration>1.25,"移动视口编码 32 个输入帧，视频 200 × 120，时长 "+info.Duration);
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-i",path,"-vf","scale=1:1,format=rgb24","-f","rawvideo","-y","moving.rgb"});
        var data=File.ReadAllBytes("moving.rgb");
        string labels=string.Concat(Enumerable.Range(0,data.Length/3).Select(i=>data[i*3]>180&&data[i*3+1]<60?"R":data[i*3]<45&&data[i*3+1]>80?"C":"?"));
        Check("colors",labels.StartsWith("CCC")&&labels.EndsWith("RRR")&&!labels.Contains('?')&&!labels.Contains("RC"),"已解码颜色顺序 "+labels);
    }
}