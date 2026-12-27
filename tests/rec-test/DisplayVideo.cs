using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PrismSnap;
using static PrismSnap.MovieTools;

internal static class DisplayVideo
{
    internal static async Task Trace(Action<string,bool,string> check)
    {
        var grid=new Rectangle(-240,-128,800,376);
        var areas=new[]{new Rectangle(0,0,320,248),new Rectangle(-240,-128,240,270),new Rectangle(320,48,240,192)};
        var pattern=new ScreenLayout(grid,areas.Select((r,i)=>new CaptureDisplay(r,r,i==0,"panel"+i)).ToArray(),Point.Empty);
        var sample=new MovingSource(new Rectangle(40,24,160,96),grid,20,false);
        Point[] path={new(-24,3),new(-128,-65),new(-239,-126),new(-8,-30),new(1,10),new(40,160),new(288,231),new(327,84),
            new(465,56),new(559,239),new(416,59),new(319,2),new(182,31),new(45,180),new(-42,90),new(-230,-128)};
        var p=new CapturePlan(grid.X,grid.Y,grid.Width,grid.Height,20,17,false,"",false,false,".mp4",Environment.CurrentDirectory);
        var args=CaptureEngine.GrabArgs(p,"combined.mkv");
        check("multi.args",args[args.IndexOf("-offset_x")+1]=="-240"&&args[args.IndexOf("-offset_y")+1]=="-128"&&
            args[args.IndexOf("-video_size")+1]=="800x376","全桌面录制参数保留负原点和三屏外接矩形");
        // Keep a lossless stream so each pixel can be checked after decoding.
        const string name="track-displays.mkv";
        using var process=Launch("ffmpeg",new[]{"-hide_banner","-v","error","-f","rawvideo","-pixel_format","bgra",
            "-video_size","160x96","-framerate","20","-i","pipe:0","-an","-c:v","ffv1","-pix_fmt","bgr0","-n",name});
        var errors=process.StandardError.ReadToEndAsync();
        int frames=0,fragments=0,seams=0;
        var colors=new[]{Color.FromArgb(38,131,110),Color.FromArgb(67,102,177),Color.FromArgb(237,126,50)};
        var push=sample.Send(process.StandardInput.BaseStream,(graphics,box,n)=>{
            int inFrame=0;
            ScreenFrame.Draw(pattern,graphics,box,(g,part,to)=>{
                int i=Array.FindIndex(areas,s=>s.Contains(part));
                if(i<0||part.Left-box.Left!=to.X||part.Top-box.Top!=to.Y)throw new InvalidDataException("unexpected screen fragment");
                using var brush=new SolidBrush(colors[i]);
                g.FillRectangle(brush,new Rectangle(to,part.Size));
                fragments++;inFrame++;
            });
            if(inFrame>1)seams++;
            if(n%2==0)sample.Follow(path[n/2]);
            frames++;
        },path.Length*2);
        await push.WaitAsync(TimeSpan.FromSeconds(20));await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        if(process.ExitCode!=0)throw new Exception(await errors);
        var file=await Inspect(Path.GetFullPath(name));
        check("multi.raw",frames==32&&file.Width==160&&file.Height==96&&Math.Abs(file.Duration-1.6)<.05&&fragments>frames&&seams>=6,
            $"三屏跟随，送入 {frames} 帧、{fragments} 个屏幕片区、{seams} 个跨界画面，FFV1 无损解码基准 160 × 96");
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i",name,"-c:v","libx264","-preset","ultrafast","-crf","17",
            "-pix_fmt","yuv420p","-fps_mode","cfr","-an","-n","track-displays.mp4"});
        var video=await Inspect(Path.GetFullPath("track-displays.mp4"));
        check("multi.mp4",video.Width==160&&video.Height==96&&Math.Abs(video.Duration-1.6)<.05,"同一取景路径已编码为 H.264，时长 1.6 秒");
    }
}
