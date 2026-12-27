using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using static PrismSnap.MovieTools;
namespace PrismSnap;

internal sealed partial class CaptureEngine
{
    internal static bool VerifyGlobalZoom(List<ZoomSpan> spans)
    {
        var e=new CaptureEngine(new(-192,20,192,96,32,18,false,"",false,false,".mp4","."));
        try{
            e.timeline.AddRange(spans.Take(332));
            e.zooms.AddRange(spans.Skip(332).SkipLast(1));
            e.clock.Start();
            e.ChangeZoom(-100,47);
            if(!e.IsZoomed||e.ZoomFull)return false;
            e.zoom=(-.15,.5,.5);
            e.ChangeZoom(0,0);
            e.ChangeZoom(0,0);
            return e.ZoomFull&&!e.IsZoomed&&e.zooms.Count+e.timeline.Count==MaxZooms;
        }finally{e.clock.Stop();e.Discard();}
    }
}
internal static class ZoomProof
{
    static void Check(string id,bool valid,string text)
    {
        File.AppendAllText("magnify.tsv",$"magnify.{id}\t{(valid?"PASS":"FAIL")}\t{text}\n");
        if(!valid)throw new InvalidDataException(id);
    }
    internal static async Task Run()
    {
        foreach(bool dense in new[]{false,true}){
            string stem=dense?"dense":"focus";
            int w=dense?192:384,h=dense?96:216,fps=dense?32:24,duration=dense?64:6;
            using(var test=new Bitmap(w,h)){
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    int u=24+205*x/(w-1),v=24+205*y/(h-1);
                    int chess=((x/(w/12)+y/(h/8))%2)*73;
                    test.SetPixel(x,y,Color.FromArgb(u,v,63+chess));
                }
                test.Save(stem+".png",ImageFormat.Png);
            }
            var spans=dense?Enumerable.Range(0,MaxZooms).Select(i=>new ZoomSpan(i*.125,i*.125+.09375,2+i%3,(i*11%9)/8d,(i*3%7)/6d,.023)).ToList():
                new List<ZoomSpan>{
                    new(.25,1.25,2,0,0,.2),new(1.5,2.5,3,.5,.5,.2),new(2.75,3.75,4,1,1,.2),
                    new(4,4.75,2,.375,.75,.2),new(4.75,5.75,3,1,.25,.2)};
            var crops=spans.Select(s=>ZoomRegion.Target(new Rectangle(0,0,w,h),(int)s.Factor,s.X,s.Y,false).Box)
                .Select(b=>new[]{b.X,b.Y,b.Width,b.Height}).ToList();
            File.WriteAllText(stem+"-crop.json",JsonSerializer.Serialize(crops));
            await MovieTools.Run("ffmpeg",new[]{"-v","error","-loop","1","-framerate",N(fps),"-i",stem+".png","-t",N(duration),"-pix_fmt","yuv420p","-c:v","ffv1","-n",stem+".mkv"});
            await CaptureEngine.ApplyVideoEffects(stem+".mkv",stem+".mp4",new RecordingPrefs{Quality=3},spans,false);
            var info=await Inspect(stem+".mp4");
            Check(stem,info.Width==w&&info.Height==h&&Math.Abs(info.Fps-fps)<.001&&Math.Abs(info.Duration-duration)<.01,
                $"{spans.Count} 段放大，{w} × {h} · {fps} fps · {duration} s，FFV1 经过录制后期合成并输出 H.264");
            if(!dense)continue;
            Check("guard",CaptureEngine.VerifyGlobalZoom(spans),"跨暂停的 332 + 179 段还能录入最后一段，第 513 段不会进入时间线");
            var edit=new MovieEdit(stem+".mkv",stem+"2.mp4",0,duration,0,0,1,.5,.5,0,18,false,new(),null,spans);
            bool limit=false;
            spans.Add(new(duration-.015,duration,2,.5,.5));
            try{BuildTimeline(edit,info,".mp4",out _);}catch(ArgumentException){limit=true;}
            Check("limit",limit,"导入 513 个互不重叠区间，导出前给出错误");
        }
    }
}
