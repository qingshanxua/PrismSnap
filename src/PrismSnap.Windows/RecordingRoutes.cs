using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static PrismSnap.DialogProof;

namespace PrismSnap;
public partial class RecorderWindow
{
    internal static async Task CheckSavedRoutes(string folder,string clip,Action<string,bool,string> check,Action<Window,string,int,int> view)
    {
        var preferences=Studio.Preferences;
        var calls=new List<ProcessStartInfo>();
        RecorderWindow? recorder=null;
        try{
            Studio.Preferences=preferences with{LastFile=clip,Folder=folder,After=0};
            recorder=new RecorderWindow(folder,()=>Task.FromResult<Rect?>(null),null){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            recorder.OpenResult=calls.Add;
            recorder.Show();recorder.UpdateLayout();
            bool allow=true;
            Modal(()=>allow=recorder.SleepCountdown(TimeSpan.FromSeconds(1)),w=>{
                check("sleepStart",w.Field<TextBlock>("SecondsLeft").Text.StartsWith("30 ")&&w.Field<ProgressBar>("PowerProgress").Value==30,
                    "实际倒计时窗口从 30 秒开始，可操作保持唤醒");
                w.Record("record-sleep",view);
                w.Press("保持唤醒");
            });
            check("sleepCancel",!allow,"点击保持唤醒后终止倒计时");
            Modal(()=>allow=recorder.SleepCountdown(TimeSpan.FromSeconds(1)),w=>w.Close());
            check("sleepClose",!allow,"直接关闭倒计时窗口同样取消睡眠");
            var numbers=new List<int>();
            bool expired=recorder.SleepCountdown(TimeSpan.FromMilliseconds(15),numbers.Add);
            check("sleepAll",expired&&numbers.SequenceEqual(Enumerable.Range(0,31).Reverse()),
                "仅加速计时器间隔，依序走完 30 至 0。只读取结果，不请求实际系统睡眠");
            var recent=recorder.RecentMenu(recorder.Last).Items.Cast<object>().ToArray();
            check("recent",recorder.Last.IsVisible&&recent.OfType<MenuItem>().Count()==5&&recorder.last==clip,
                "读取上次录制路径，在真实菜单生成播放、剪辑、转换、定位与草稿入口");
            recorder.AfterRecording(0);
            check("notice",calls.Count==0,"提示模式不启动外部程序");
            recent.RunItem("播放");
            check("player",calls.Count==1&&calls[^1].FileName==clip&&calls[^1].UseShellExecute&&calls[^1].Arguments=="","将确切的 MP4 路径交给系统播放器入口，拦截执行");
            recent.RunItem("打开文件位置");
            check("folder",calls.Count==2&&calls[^1].FileName==folder&&calls[^1].UseShellExecute&&calls[^1].Arguments=="","核对目录请求，拦截资源管理器启动");
            recent.RunItem("在剪辑器中打开");
            var movie=Application.Current.Windows.OfType<TimelineWindow>().Single();
            try{
                await Until(()=>movie.MovieReady(clip),"读取最近的录制片段");
                var frame=await movie.CurrentFrame(false);
                check("toEditor",frame.PixelWidth==384&&frame.PixelHeight==216,"从上次录制菜单打开剪辑器，读取合成视频的第一帧");
            }finally{movie.RememberState();movie.Close();}
            Modal(()=>recent.RunItem("新建邮件草稿"),w=>{
                check("toDraft",w.Field<TextBox>("AttachmentName").Text==Path.GetFileNameWithoutExtension(clip),"草稿附件名取自最近录制，关闭窗口，未发送");
            });
            string dir=Directory.CreateDirectory(Path.Combine(folder,"transcoded")).FullName;
            string final=Path.Combine(dir,"output clip.mp4");
            await ModalAsync(()=>recent.RunItem("转换原片或提取音频…"),async w=>{
                var source=w.Field<TextBox>("InputPath");var dest=w.Field<TextBox>("OutputPath");
                var play=w.Field<Button>("PlayResult");var status=w.Field<TextBlock>("ConverterStatus");
                check("toConvert",source.Text==clip&&Path.GetExtension(dest.Text)==".mp4"&&dest.Text!=source.Text,"转换器自动带入原片，推荐独立的成片路径");
                var locations=App.UiTree(w).OfType<Button>().Where(b=>Equals(b.Content,"位置")).ToList();
                dest.Text=final;calls.Clear();Press(locations[0]);Press(locations[1]);
                check("folders",locations.Count==2&&calls.Count==2&&calls[0].FileName==folder&&calls[1].FileName==dir&&calls.All(x=>x.UseShellExecute),
                    "源片与目标片的目录按钮分别指向不同目录，拦截资源管理器启动");
                calls.Clear();dest.Text=clip;
                w.Press("转换");check("same",!play.IsVisible&&status.Text.Contains("保留原始文件"),"转换按钮拒绝覆盖源片");
                dest.Text=final;w.Press("转换");
                await Until(()=>play.IsVisible||status.Text.Length!=0,"等待独立转换完成");
                check("converted",status.Text.Length==0&&play.IsVisible&&File.Exists(final)&&
                    (await MovieTools.Inspect(final)).Width==384,"通过转换窗口生成包含空格的目标文件并回读 "+status.Text);
                w.Press("播放结果");
                check("playResult",calls.Count==1&&calls[0].FileName==final&&calls[0].UseShellExecute&&calls[0].Arguments=="","核对播放参数精确指向本次转换输出，未启动播放器");
                dest.Text=Path.Combine(dir,"future.mp4");
                check("stale",!play.IsVisible&&App.UiTree(w).OfType<ProgressBar>().Single().Value==0,"改动目标文件后不再显示上次转换的播放按钮与进度");
                w.Press("关闭");
            });
            calls.Clear();recorder.last=Path.Combine(dir,"moved.mp4");
            recent.RunItem("播放");
            check("moved",calls.Count==0&&recorder.Info.Text.Contains("已移动"),"实际点击最近项目，在文件已移动时显示说明，不启动其他程序");
        }finally{recorder?.Close();Studio.Preferences=preferences;}
    }
}

public partial class TimelineWindow
{
    internal bool MovieReady(string path)=>file==path&&!loading;
}
