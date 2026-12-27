using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using PrismSnap;

internal static class MediaCoverage
{
    static void Check(string key,bool pass,string note)
    {
        File.AppendAllText("media.tsv",$"video.{key}\t{(pass?"PASS":"FAIL")}\t{note}\n");
        if(!pass)throw new InvalidDataException(key+": "+note);
    }
    internal static void Prepare(TimelineWindow win,MovieProject original)
    {
        var special=new CardStyle("操作演示","Microsoft YaHei UI",72,true,true,true,true,"#FFFFFF","#124C61",false);
        var slides=new List<Slide>{
            new("步骤 1","第一部分",0,.5,special),
            new("步骤 2","第二部分",2,.5,special with {Left=false,Background="#912100"}),
            new("完成","复习与回顾",4,.5,special with {Italic=false,Background="#1A6433"})};
        for(int i=0;i<slides.Count;i++){
            var card=TimelineWindow.DesignCard(384,216,slides[i]);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(card));
            using var stream=File.Create($"chapter{i}.png");png.Save(stream);
        }
        var project=original with{Version=2,TitleEnabled=false,Quality=3,Zoom=6,
            Zooms=new(){new(0,1.5,3,.5,.2,.5),new(1.5,2.5,11,.8,.1,1),new(2.5,4,2,.5,.2,1.5)},
            Extra=new(special,slides,1,480,236,3,3,2,1.3,1,true,2)};
        string advanced=Path.GetFullPath("多标题.psvideo");project.Write(advanced);
        var back=MovieProject.Read(advanced);win.Restore(back);
        var copy=win.Collect() with {Source=original.Source,Width=original.Width,Height=original.Height,Duration=original.Duration};
        Check("extended",JsonSerializer.Serialize(project)==JsonSerializer.Serialize(copy),"还原三张标题、页眉、阴影、过渡、色板、画质、码率与增益");
        win.TitlesList.SelectedIndex=1;win.EditTitle(win,null);
        var modified=win.Collect();
        Check("retrieve",modified.Title=="步骤 2"&&modified.Extra?.Pages.Count==2&&modified.Extra.Style.Background=="#912100"&&modified.TitleEnabled,"双击已存的标题取回样式、时间和描述");
        win.Restore(original);
    }
    internal static async Task CheckWindow(TimelineWindow win)
    {
        var before=win.Position.Value;win.StepFrame(1);var moved=win.Position.Value;
        win.StepFrame(-1);Check("frames",Math.Abs(moved-before-1d/24)<.0001&&Math.Abs(win.Position.Value-before)<.0001,"前后各一帧，时间精度 1/24 秒");
        var image=await win.CurrentFrame();
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var stream=File.Create("current-frame.png"))png.Save(stream);
        Check("snapshot",image.PixelWidth==384&&image.PixelHeight==216,"视频窗口读取单帧并保存原始分辨率");
        win.Restore(MovieProject.Read("多标题.psvideo"));
        win.UpdateLayout();
        string folder=Directory.CreateDirectory("composite").FullName;
        var edit=win.MakeEdit(folder,Path.GetFullPath("composed-from-ui.mp4"));
        var meta=await MovieTools.Inspect(edit.Input);
        await MovieTools.Render(edit,meta,null,default);
        var result=await MovieTools.Inspect(edit.Output);
        Check("preview",result.Sound&&result.Width==480&&result.Height==236&&Math.Abs(result.Duration-4.75)<.08,"同成片预览链路导出多标题、删除段、样式标注和 11× 双级放大，时长 "+result.Duration);
    }
    static async Task MaskProof()
    {
        var patterns="nullsrc=s=320x180:r=20:d=3,geq=lum='35+30*T+105*mod(floor(X/4)+floor(Y/4)+N,2)':cb=128:cr=128";
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-y","-f","lavfi","-i",patterns,"-c:v","libx264","-crf","14","pattern.mp4"});
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-y","-f","lavfi","-i","color=black@0:s=320x180,format=rgba","-frames:v","1","clear.png"});
        var meta=await MovieTools.Inspect("pattern.mp4");
        var edit=new MovieEdit("pattern.mp4",Path.GetFullPath("dynamic.mp4"),0,3,0,0,1,.5,.5,0,16,false,
            new(){new("clear.png",.5,2.5,new(){new(16,16,128,128,16,false),new(168,16,128,128,16,true)})});
        await MovieTools.Render(edit,meta,null,default);
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-y","-i",edit.Output,"-pix_fmt","gray","-f","rawvideo","masked.raw"});
        byte[] frames=File.ReadAllBytes("masked.raw");
        (double avg,double sd) Sample(int frame,int x)
        {
            double sum=0,sq=0;
            for(int j=32;j<128;j++)for(int i=x;i<x+96;i++){
                int v=frames[frame*320*180+j*320+i];sum+=v;sq+=v*v;
            }
            double mean=sum/(96*96);
            return(mean,Math.Sqrt(Math.Max(0,sq/(96*96)-mean*mean)));
        }
        foreach(int x in new[]{32,184}){
            var a=Sample(5,x);var b=Sample(15,x);var c=Sample(40,x);var d=Sample(55,x);
            Check(x==32?"dynamicBlur":"dynamicPixel",a.sd>42&&b.sd<8&&c.sd<8&&d.sd>42&&c.avg-b.avg>23,
                $"区间前中后亮度标准差 {a.sd:0.0}/{b.sd:0.0}/{c.sd:0.0}/{d.sd:0.0}，遮盖区随视频变亮 {c.avg-b.avg:0.0}");
        }
    }
    internal static async Task Run()
    {
        // A deterministic low-level noise bed is a signal for the timing tests, not a recording.
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-y","-f","lavfi","-i","testsrc2=size=384x216:duration=4:rate=24","-f","lavfi","-i","anoisesrc=color=white:amplitude=0.24:r=48000:d=4:seed=238","-c:v","libx264","-c:a","aac","timing.mp4"});
        var shortCpu=TimeSpan.FromMilliseconds(15);
        Check("idleGuard",MovieTools.IdleStartup(false,1,shortCpu,shortCpu)&&
            !MovieTools.IdleStartup(true,1,shortCpu,shortCpu)&&!MovieTools.IdleStartup(false,2,shortCpu,shortCpu)&&
            !MovieTools.IdleStartup(false,1,shortCpu,TimeSpan.FromMilliseconds(16))&&
            !MovieTools.IdleStartup(false,1,TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(3)),"仅对启动时单线程、无输出且 CPU 长时间没有进展的媒体进程重试一次");
        await MaskProof();
        var meta=await MovieTools.Inspect("timing.mp4");
        var titles=new List<TitlePage>{new("chapter0.png",0,.5),new("chapter1.png",2,.5),new("chapter2.png",4,.5)};
        var edit=new MovieEdit("timing.mp4",Path.GetFullPath("sync.mp4"),0,4,0,0,1,.5,.5,320,19,false,new(),new(){new(.5,1),new(2.5,3)},
            new(){new(0,1.8,1.5,.6,.5,.5),new(2,4,5,.55,.65,1)},null,titles,new(64,10,2,true,.7,180,true,128));
        var seq=MovieTools.Parts(edit,meta,true);
        Check("plan",Math.Abs(seq.Sum(p=>p.Length)-4.5)<.00001&&seq.Count==7,"两个删除区间，三个插入点，累计 4.5 秒");
        await MovieTools.Render(edit,meta,null,default);
        var sync=await MovieTools.Inspect(edit.Output);
        Check("duration",sync.Sound&&Math.Abs(sync.Duration-4.5)<.045&&sync.Width==320&&sync.Height==180,"含音轨 320 × 180，实测 "+sync.Duration+" 秒");
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-y","-i",edit.Output,"-vn","-ar","48000","-ac","1","-f","s16le","audio.raw","-an","-vf","crop=8:8:0:0,scale=1:1","-pix_fmt","rgb24","-f","rawvideo","color.raw"});
        var pcm=File.ReadAllBytes("audio.raw");var rgb=File.ReadAllBytes("color.raw");
        double RMS(double time){
            int sample=(int)(time*48000);double power=0;
            for(int j=sample-2400;j<sample+2400;j++){double s=BitConverter.ToInt16(pcm,2*j)/32768d;power+=s*s;}
            return Math.Sqrt(power/4800d);
        }
        foreach(var (t,r,g,b) in new[]{(.25,18,76,97),(2.25,145,33,0),(4.25,26,100,51)}){
            int frame=(int)Math.Round(t*24)*3;
            int delta=Math.Abs(rgb[frame]-r)+Math.Abs(rgb[frame+1]-g)+Math.Abs(rgb[frame+2]-b);
            Check("slide"+t,delta<=20&&RMS(t)<.001,$"第 {t} 秒实测 RGB {rgb[frame]},{rgb[frame+1]},{rgb[frame+2]}，静音 RMS {RMS(t):0.00000}");
        }
        foreach(double time in new[]{.68,1.65,2.68,3.7})Check("active"+time,RMS(time)>.015,$"第 {time} 秒源音轨有效，RMS {RMS(time):0.00000}");
        await MovieTools.Render(edit with{Output=Path.GetFullPath("eight.gif"),Options=new(8,10,0,false,1,144,true)},meta,null,default);
        var small=await MovieTools.Inspect("eight.gif");
        Check("gifOptions",small.Width==320&&small.Height==144&&!small.Sound&&Math.Abs(small.Fps-10)<.1,"GIF 自定义尺寸、10 fps、8 色与关闭抖动");
        await MovieTools.Render(edit with{Output=Path.GetFullPath("muted.mp4"),Mute=true},meta,null,default);
        Check("mute",!(await MovieTools.Inspect("muted.mp4")).Sound,"视频静音不生成音轨");
        var zero=edit with{Cuts=new(){new(0,.25),new(.25,.5),new(3.5,4)},MoreTitles=null};
        Check("adjacent",MovieTools.Parts(zero,meta,true).Sum(p=>p.Length)==3,"连续剪切与片尾删除");
        bool blocked=false;
        try{MovieTools.Parts(edit with{Cuts=new(){new(0,.5),new(.25,.75)}},meta,true);}catch(ArgumentException){blocked=true;}
        Check("overlap",blocked,"拒绝重叠的剪切区间");
        blocked=false;
        try{await MovieTools.Render(edit with{Output=Path.GetFullPath("timing.mp4")},meta,null,default);}catch(IOException){blocked=true;}
        Check("original",blocked&&(await MovieTools.Inspect("timing.mp4")).Duration==4,"保护源文件，原片时长保持");
        var target=Path.GetFullPath("cancelled.mp4");File.WriteAllText(target,"preserve");
        try{await MovieTools.Render(edit with{Output=target},meta,null,new CancellationToken(true));}catch(OperationCanceledException){}
        Check("cancel",File.ReadAllText(target)=="preserve"&&!Directory.EnumerateFiles(Environment.CurrentDirectory,".ps-*").Any(),"中断后保留目标文件且临时输出已清理");
    }
}
