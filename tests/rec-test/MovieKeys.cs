using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public partial class TimelineWindow
{
    internal static async Task VerifyMovieKeys(string dir)
    {
        using var log=new StreamWriter(Path.Combine(dir,"moviekeys.tsv")){AutoFlush=true};
        int failures=0;
        void Check(string key,bool ok,string info){
            log.WriteLine($"moviekey.{key}\t{(ok?"PASS":"FAIL")}\t{info}");if(!ok)failures++;
        }
        static async Task WaitFor(Func<bool> ready){
            for(int i=0;!ready()&&i<800;i++)await Task.Delay(25);
            if(!ready())throw new TimeoutException("Movie key operation did not complete");
        }
        string location=Directory.CreateDirectory(Path.Combine(dir,"video keys")).FullName;
        string PathOf(string name)=>Path.Combine(location,name);
        const ModifierKeys Ctrl=ModifierKeys.Control;
        var win=new TimelineWindow(location){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        var old=Studio.EditDrawing;
        bool KeyPress(Key key,ModifierKeys modifiers=ModifierKeys.None,bool editing=false){
            var ev=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win)!,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            win.DispatchMovieKey(ev,modifiers,editing);return ev.Handled;
        }
        try{
            await MovieTools.Run("ffmpeg",new[]{"-v","error","-y","-nostdin","-f","lavfi","-i","testsrc2=s=176x96:r=24:d=5","-c:v","libx264","-threads","2","-pix_fmt","yuv420p",PathOf("source.mp4")});
            win.Show();win.UpdateLayout();
            string title="";
            win.ReferenceOpened=w=>title=w.Title;
            Check("help",KeyPress(Key.F1)&&title.Contains("快捷键"),"F1 构造实际的快捷键帮助窗口");
            bool opened=false;
            win.PickMediaOpen=dlg=>{opened=dlg.Filter.Contains("*.psvideo")&&dlg.Filter.Contains("*.mp4");return PathOf("source.mp4");};
            var launch=KeyPress(Key.O,Ctrl);await WaitFor(()=>!win.loading);
            Check("open",launch&&opened&&win.file==PathOf("source.mp4")&&win.media.Width==176,"Ctrl+O 媒体与工程筛选器，打开无声的 5 秒样片");
            Check("properties",KeyPress(Key.Enter,ModifierKeys.Alt)&&title=="媒体属性","Alt+Enter 构造媒体属性");
            bool blocked=new[]{Key.D,Key.T,Key.X,Key.Z,Key.M,Key.Delete,Key.Space,Key.Home,Key.End,Key.Right,Key.Left}.All(k=>!KeyPress(k,ModifierKeys.None,true));
            Check("text",blocked&&!KeyPress(Key.Z,Ctrl,true)&&!KeyPress(Key.C,Ctrl,true)&&!KeyPress(Key.End,Ctrl,true)&&
                !KeyPress(Key.Left,Ctrl,true),"输入框内保留正文输入、复制、撤销和光标移动等 15 种按键行为");
            Check("modifier",!KeyPress(Key.T,ModifierKeys.Alt)&&!KeyPress(Key.X,ModifierKeys.Shift)&&!KeyPress(Key.M,Ctrl),"没有命令的修饰键组合不触发单键操作");
            win.Position.Value=1;var prior=win.Player.IsMuted;
            Check("mute",KeyPress(Key.M)&&win.Player.IsMuted!=prior&&KeyPress(Key.M)&&win.Player.IsMuted==prior,"M 切换并还原监听静音");
            bool playback=KeyPress(Key.Space)&&win.playing&&KeyPress(Key.Space)&&!win.playing;
            Check("play",playback,"空格播放和暂停无声合成片");
            Check("stop",KeyPress(Key.End,Ctrl)&&win.Position.Value==0&&!win.playing,"Ctrl+End 停止并回到开始位置");
            Check("edge",KeyPress(Key.End)&&Math.Abs(win.Position.Value-5)<.000001&&KeyPress(Key.Home)&&win.Position.Value==0,"End 和 Home 在片尾、片头切换");
            Check("step",KeyPress(Key.Right,Ctrl)&&Math.Abs(win.Position.Value-1d/24)<.000002&&KeyPress(Key.Left,Ctrl)&&win.Position.Value==0&&
                KeyPress(Key.Right)&&KeyPress(Key.Left)&&win.Position.Value==0,"Ctrl 配合左右键及单独左右键准确逐帧往返");
            Check("view",KeyPress(Key.D1,Ctrl)&&win.scaleIndex==4&&KeyPress(Key.D0,Ctrl)&&win.scaleIndex==0&&
                KeyPress(Key.NumPad1,Ctrl)&&win.scaleIndex==4&&KeyPress(Key.NumPad0,Ctrl)&&win.scaleIndex==0,"主键盘和小键盘 Ctrl+1、Ctrl+0 切换原始画布和适应窗口");
            BitmapSource? copy=null;
            win.Position.Value=1.5;
            win.CopyFrameTo=x=>copy=x;
            bool delivered=KeyPress(Key.C,Ctrl);await WaitFor(()=>copy!=null);
            Check("copy",delivered&&copy?.PixelWidth==176&&copy.PixelHeight==96,"Ctrl+C 把实际视频画面送到隔离的复制接收器");
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(copy!));using(var stream=File.Create(PathOf("copy.png")))png.Save(stream);
            bool dialogue=false,negative=false;
            win.DurationOpened=w=>{
                var body=(StackPanel)w.Content;
                var mode=body.Children.OfType<ComboBox>().Single();
                var input=body.Children.OfType<DockPanel>().Single().Children.OfType<TextBox>().Single();
                var button=body.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(x=>x.IsDefault);
                input.Text="8";negative=!button.IsEnabled;mode.SelectedIndex=1;input.Text="0.5";
                dialogue=button.IsEnabled;
                if(dialogue)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));else w.Close();
            };
            Check("duration",KeyPress(Key.X)&&dialogue&&negative&&win.cuts.Count==1&&win.cuts[0].Start==1&&win.cuts[0].End==1.5,
                "X 打开按时长剪切，拒绝 8 秒超长输入，经实际对话框反向剪 0.5 秒");
            Check("undo",KeyPress(Key.Z,Ctrl)&&win.cuts.Count==0,"Ctrl+Z 撤销最近的时间轴剪切");
            win.Position.Value=1.5;
            Check("zoom",KeyPress(Key.Z)&&win.Tool.SelectedIndex==5&&win.First.Text=="1.5"&&win.Second.Text=="4.5"&&win.DeletePart.IsExpanded,
                "Z 切换框选放大，起始为播放头，结束时间预设为三秒后");
            win.Life.SelectedIndex=1;
            Studio.EditDrawing=(_,frame,_)=>new MovieOverlay(File.ReadAllBytes(PathOf("copy.png")),Array.Empty<byte>(),new());
            bool drawing=KeyPress(Key.D);
            win.Position.Value=3;
            await WaitFor(()=>!win.editingOverlay);
            Check("drawing",drawing&&win.layers.Count==1&&win.layers[0].Start==1.5&&win.layers[0].End==4.5,"D 传入原帧，期间移动播放头，绘图仍从原时间开始持续三秒");
            Check("delete",KeyPress(Key.Delete)&&win.layers.Count==0,"Delete 移除所选视频标注");
            win.Position.Value=2;
            Check("title",KeyPress(Key.T)&&win.CardPanel.IsExpanded&&win.UseCard.IsChecked==true&&win.CardAt.Text=="2",
                "T 在播放头位置打开标题页");
            win.Heading.Text="演示";win.CardLength.Text="0.5";
            win.ProjectPicker=dlg=>{Console.WriteLine("Project extension "+dlg.DefaultExt);return dlg.DefaultExt.TrimStart('.')=="psvideo"?PathOf("keys.psvideo"):null;};
            Check("project",KeyPress(Key.S,Ctrl|ModifierKeys.Shift)&&File.Exists(PathOf("keys.psvideo"))&&
                MovieProject.Read(PathOf("keys.psvideo")) is {Title:"演示",TitleEnabled:true},"Ctrl+Shift+S 保存含标题的真实工程并重读");
            string filter="";
            win.PickRender=dlg=>{filter=dlg.DefaultExt.TrimStart('.');return PathOf("source.mp4");};
            var before=File.ReadAllBytes(win.file);
            Check("protect",KeyPress(Key.S,Ctrl)&&filter=="mp4"&&win.Info.Text.Contains("保留原片")&&before.SequenceEqual(File.ReadAllBytes(win.file)),
                "Ctrl+S 选择原片时逐字节保护源文件");
            win.PickRender=_=>PathOf("wrong.gif");
            Check("suffix",KeyPress(Key.S,Ctrl)&&!File.Exists(PathOf("wrong.gif"))&&win.Info.Text.Contains("扩展名"),"选择 MP4 却指定 GIF 文件名会被拦截");
            win.PickRender=dlg=>{Console.WriteLine("Render extension "+dlg.DefaultExt);return PathOf("render."+dlg.DefaultExt.TrimStart('.'));};
            bool full=KeyPress(Key.S,Ctrl);await WaitFor(()=>win.rendering==null);
            Check("movie",full&&File.Exists(PathOf("render.mp4"))&&Math.Abs((await MovieTools.Inspect(PathOf("render.mp4"))).Duration-5.5)<.06,
                "Ctrl+S 导出含半秒标题的 MP4");if(!File.Exists(PathOf("render.mp4")))Console.WriteLine(win.Info.Text);
            bool gif=KeyPress(Key.G,Ctrl);await WaitFor(()=>win.rendering==null);
            Check("gif",gif&&File.Exists(PathOf("render.gif"))&&File.ReadAllBytes(PathOf("render.gif")).Take(3).SequenceEqual(new byte[]{71,73,70}),
                "Ctrl+G 切换 GIF 并生成动画");
            win.RememberState();
            await MovieTools.Run("ffmpeg",new[]{"-v","error","-y","-f","lavfi","-i","anullsrc=sample_rate=48000:channel_layout=stereo","-t","1",PathOf("sound.wav")});
            await win.LoadFile(PathOf("sound.wav"));
            bool accepted=false;
            win.PickRender=_=>{accepted=true;return null;};
            Check("audio",win.media.Width==0&&KeyPress(Key.G,Ctrl)&&!accepted&&win.Format.SelectedIndex==3&&win.Info.Text.Contains("视频"),
                "仅有声音时 Ctrl+G 保留音频设置，并提示先打开视频");
        }finally{Studio.EditDrawing=old;win.RememberState();win.Close();}
        if(failures>0)throw new InvalidDataException($"Movie key failures: {failures}");
    }
}
