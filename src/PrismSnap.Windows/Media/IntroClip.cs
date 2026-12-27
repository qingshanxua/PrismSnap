using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using static PrismSnap.MovieTools;

namespace PrismSnap;
internal sealed partial class CaptureEngine
{
    bool prepended;
    internal static bool LiveIntro(CapturePlan p,bool scheduled)
    {
        var s=p.Settings;
        return p.Extension!=".mp3"&&s?.Title==true&&((s.ManualTitle&&!scheduled)||(s.NarrateTitle&&(p.Speaker||p.Mic)));
    }
    internal async Task<bool> BeginIntro(BitmapSource card,Func<Func<float>,double?> show)
    {
        var image=new PngBitmapEncoder();image.Frames.Add(BitmapFrame.Create(card));
        byte[] bytes;
        using(var stream=new MemoryStream()){image.Save(stream);bytes=stream.ToArray();}
        var voices=new List<SoundTrack>();
        string basis=Path.Combine(folder,"00001");
        double? length;
        try{
            if(Prefs.NarrateTitle&&plan.Speaker)voices.Add(await Task.Run(()=>new SoundTrack(basis+"-speaker.wav",true,plan.SpeakerId)));
            if(Prefs.NarrateTitle&&plan.Mic)voices.Add(await Task.Run(()=>new SoundTrack(basis+"-mic.wav",false,plan.MicId)));
            length=show(()=>voices.Select(v=>v.Level).DefaultIfEmpty().Max());
        }finally{await Task.WhenAll(voices.Select(t=>t.Stop()));}
        var signals=new[]{basis+"-speaker.wav",basis+"-mic.wav"}.Where(File.Exists).ToArray();
        if(!length.HasValue){
            foreach(var file in signals)File.Delete(file);Discard();return false;
        }
        await WriteIntro(bytes,length.Value,signals);return true;
    }
    internal async Task WriteIntro(byte[] cover,double length,string[] signals)
    {
        if(!double.IsFinite(length)||length<=0||length>3600||plan.Extension==".mp3"||number!=0)throw new ArgumentException("请检查标题页参数。");
        string basis=Path.Combine(folder,(++number).ToString("D5"));
        string png=basis+"-card.png";string segment=basis+"-mix.mkv";
        using(var stream=new FileStream(png,FileMode.CreateNew,FileAccess.Write))stream.Write(cover);
        try{
            await Run("ffmpeg",new[]{"-hide_banner","-loglevel","error","-loop","1","-framerate",N(plan.Fps),"-i",png,"-t",N(length),
                "-vf",$"scale={plan.W}:{plan.H},setsar=1","-an","-c:v","libx264","-preset","ultrafast","-crf",N(plan.Quality),
                "-pix_fmt","yuv420p","-g",N(2*plan.Fps),"-n",basis+".mkv"});
            // Match the streams in every segment even if only the desktop has audio.
            if(signals.Length==0&&(plan.Mic||plan.Speaker||Prefs.AudioClicks)){
                string silence=basis+"-click.wav";ClickTrack(silence,Array.Empty<double>(),length,0);signals=new[]{silence};
            }
            await Mix(basis+".mkv",signals,segment,Prefs,maximum:length,forJoin:true);
            var check=await Inspect(segment);
            if(check.Width!=plan.W||check.Height!=plan.H||Math.Abs(check.Duration-length)>.25)throw new IOException("标题片段保存后尺寸或时长异常。");
            priorDuration=check.Duration;pieces.Add(segment);prepended=true;
        }finally{File.Delete(png);}
    }
}
public partial class RecorderWindow
{
    async Task<bool> ShowIntro(CapturePlan p,bool timed)
    {
        if(engine==null||!CaptureEngine.LiveIntro(p,timed))return true;
        bool manual=prefs.ManualTitle&&!timed;
        var card=TimelineWindow.DesignCard(p.W,p.H,new(prefs.Heading,prefs.Description,0,prefs.TitleLength,prefs.Cover));
        bool sound=prefs.NarrateTitle&&(p.Mic||p.Speaker);
        Elapsed.Text="片头准备";
        double? Display(Func<float> meter)
        {
            var dlg=PanelFor("录制片头",sound?"正在录入勾选的声音。片头期间不采集桌面和摄像头。":"片头为静音，选择开始后再采集屏幕。",out var body,out var buttons,out var status,630);
            body.Children.Add(new Image{Source=card,Height=275,Stretch=Stretch.Uniform});
            var level=new ProgressBar{Height=5,Maximum=1,Foreground=Ink("#177E68"),Margin=new Thickness(2,10,2,8)};
            if(sound&&prefs.Meter)body.Children.Add(level);
            var note=Words(manual?"准备好后点击开始录制":"正在录制片头",15,true,"#136F63");
            note.Margin=new Thickness(2,8,0,6);body.Children.Add(note);
            var clock=Stopwatch.StartNew();var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(70)};
            tick.Tick+=(_,_)=>{
                double time=clock.Elapsed.TotalSeconds;level.Value=meter();
                note.Text=manual?$"片头时长     {MovieTools.Clock(time)}":$"片头还剩     {Math.Max(0,prefs.TitleLength-time):0.0} 秒";
                if(!manual&&time>=prefs.TitleLength||time>=3600||stopAt.HasValue&&DateTime.Now>=stopAt.Value){tick.Stop();dlg.DialogResult=true;}
            };
            dlg.Closed+=(_,_)=>tick.Stop();dlg.Loaded+=(_,_)=>tick.Start();
            buttons.Children.Add(Cmd("取消录制",dlg.Close));buttons.Children.Add(Cmd("开始录制",()=>dlg.DialogResult=true,true));
            if(dlg.ShowDialog()!=true)return null;
            return Math.Clamp(clock.Elapsed.TotalSeconds,.25,manual?3600:prefs.TitleLength);
        }
        return await engine.BeginIntro(card,Display);
    }
}