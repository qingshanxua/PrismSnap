using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ImageMagick;

namespace PrismSnap;
internal sealed partial class ExportStudio
{
    WindowState priorState;
    WindowStyle priorStyle;
    readonly DispatcherTimer timer=new();
    string? sourceFile;
    Button? play;
    FrameSet? frames;
    int frame;
    static int Estimate(string path)
    {
        if(!ImageCodec.Extension(Path.GetExtension(path)).Equals("jpg",StringComparison.Ordinal))return 0;
        try{
            using var f=File.OpenRead(path);var info=new MagickImageInfo(f);
            return info.Format==MagickFormat.Jpeg?Math.Clamp((int)info.Quality,0,100):0;
        }catch{return 0;}
    }
    void Compare(bool on)=>before.Source=on&&Result!=null?Result.Preview:image;
    static void EnablePanning(ScrollViewer viewer,Image pic)
    {
        Point? start=null;double x=0,y=0;
        pic.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(viewer.ScrollableWidth+viewer.ScrollableHeight<1)return;
            start=e.GetPosition(viewer);x=viewer.HorizontalOffset;y=viewer.VerticalOffset;
            pic.Cursor=Cursors.ScrollAll;pic.CaptureMouse();e.Handled=true;
        };
        pic.MouseMove+=(_,e)=>{
            if(start is not {} origin||!pic.IsMouseCaptured)return;
            var d=e.GetPosition(viewer)-origin;
            viewer.ScrollToHorizontalOffset(x-d.X);viewer.ScrollToVerticalOffset(y-d.Y);
        };
        pic.MouseLeftButtonUp+=(_,_)=>{if(pic.IsMouseCaptured)pic.ReleaseMouseCapture();};
        pic.LostMouseCapture+=(_,_)=>{start=null;pic.ClearValue(CursorProperty);};
    }
    bool ReadFrames()
    {
        if(sourceFile==null)return false;
        if(frames!=null)return true;
        try{
            if(FrameSet.Open(sourceFile) is not {Animated:true} book){
                sourceFile=null;if(play!=null)play.Visibility=Visibility.Collapsed;
                feedback.Text="当前原图只有一帧。";return false;
            }
            frames=book;frame=0;timer.Tick+=(_,_)=>DisplayFrame(frame+1);return true;
        }catch(Exception ex){feedback.Text=ex.GetBaseException().Message;return false;}
    }
    void Play()
    {
        if(timer.IsEnabled){StopPlaying();return;}
        if(!ReadFrames())return;
        DisplayFrame(frame);timer.Start();if(play!=null)play.Content="暂停";
    }
    void DisplayFrame(int n)
    {
        if(frames==null)return;
        frame=(n+frames.Count)%frames.Count;before.Source=frames.At(frame);
        timer.Interval=TimeSpan.FromMilliseconds(Math.Max(10,frames.Delay[frame]));
        feedback.Foreground=Kit.B(Kit.Muted);
        feedback.Text=$"原图第 {frame+1} / {frames.Count} 帧    ·    当前导出保留右侧单帧。整段动画请在多帧编辑器中保存。";
    }
    void Step(int delta)
    {
        StopPlaying();if(ReadFrames())DisplayFrame(frame+delta);
    }
    void StopPlaying()
    {
        timer.Stop();if(play!=null)play.Content="播放原图";
    }
    internal static async Task CompareProof(string root,Action<Window,string,int,int> view)
    {
        string folder=Path.Combine(root,"codec");
        using var log=new StreamWriter(Path.Combine(folder,"compare.tsv")){AutoFlush=true};
        void Check(string id,bool good,string note){
            log.WriteLine($"compare.{id}\t{(good?"PASS":"FAIL")}\t{note}");
            if(!good)throw new InvalidDataException(id+": "+note);
        }
        var source=Path.Combine(folder,"sample1-True.jpg");
        var b=ImageCodec.Load(source);
        var win=new ExportStudio(null,new(),b,"jpg","demo.jpg",false,source);
        try{
            foreach(string format in new[]{"png","jpg","bmp","gif","tif","webp"}){
                var original=ImageCodec.Load(Path.Combine(folder,"basic."+format));
                var safe=Images.ForWorker(original);
                var png=await Task.Run(()=>ImageCodec.Encode(safe,"png",new()));
                var output=ImageCodec.Decode(png,"png");
                Check("file."+format,safe.IsFrozen&&safe is not System.Windows.Media.Imaging.BitmapFrame&&safe.DpiX==original.DpiX&&output.PixelWidth==original.PixelWidth&&output.PixelHeight==original.PixelHeight,format+" 由磁盘读图后跨线程编码和回读，尺寸、输入 DPI 正确");
            }
            win.Show();await win.Inspect("jpg");
            int q=Estimate(source);
            Check("quality",q>=85&&q<=89&&win.size.Text.Contains(q.ToString()),"编码值 87，读取 JPEG 估计质量 "+q);
            win.SetZoom(2.5);
            Check("scale",win.before.Width==b.PixelWidth*2.5&&win.before.Width==win.after.Width&&RenderOptions.GetBitmapScalingMode(win.before)==BitmapScalingMode.NearestNeighbor,"两侧同倍数，近邻查看像素");
            win.SetZoom(1);Check("original",win.before.Height==b.PixelHeight&&!win.fit,"实际大小");
            win.SetZoom(1,true);Check("fit",win.fit&&win.zoom<=1,"适合预览窗口");
            for (int j=1; j<=9; j++)
            {
                bool verify = true;
                foreach (var zero in new[]{Key.D0,Key.NumPad0})
                {
                    verify &= win.ExportKey(zero+j,ModifierKeys.None,win.before) && !win.fit &&
                        win.zoom==j && win.before.Width==j*b.PixelWidth && win.after.Height==j*b.PixelHeight;
                    verify &= win.ExportKey(zero,ModifierKeys.None,win.after) && win.fit && win.zoom<=1;
                }
                Check("zoom"+j,verify,"数字行及数码键 "+j+" 显示 "+j+"00%，0 键恢复两侧适应窗口");
            }
            win.SetZoom(1);
            Check("wheel",win.WheelZoom(win.left,win.before,120,new(24,20),new(11,7)) &&
                win.zoom==1.25 && win.before.Width==win.after.Width &&
                win.WheelZoom(win.right,win.after,-120,new(23,24),new(7,7)) &&
                win.zoom==1 && !win.WheelZoom(win.left,win.before,0,default,default),"左右预览滚轮缩放往返，零增量不动");
            Check("guard",!win.ExportKey(Key.D3,ModifierKeys.None,new TextBox()) &&
                !win.ExportKey(Key.NumPad1,ModifierKeys.None,new ComboBox()) &&
                !win.ExportKey(Key.D3,ModifierKeys.None,new Slider()) &&
                !win.ExportKey(Key.D9,ModifierKeys.Control,win.after) && win.zoom==1, "文件名、下拉框、滑块和 Ctrl 组合键不触发倍率切换");
            win.Compare(true);Check("hold",win.Result!=null&&win.before.Source==win.after.Source,"按下后左右预览均为压缩结果");
            win.Compare(false);Check("release",win.before.Source==win.image&&win.before.Source!=win.after.Source,"松开还原原图");
            var style=win.WindowStyle;var state=win.WindowState;
            Check("full",win.ExportKey(Key.F11,ModifierKeys.None,win.before) &&
                win.ExportKey(Key.F11,ModifierKeys.None,win.before,true) &&
                win.WindowStyle==WindowStyle.None&&win.WindowState==WindowState.Maximized,"按 F11 无边框全屏，重复键不退出");
            Check("restore",win.ExportKey(Key.Escape,ModifierKeys.None,win.before) &&
                win.WindowState==state&&win.WindowStyle==style&&!win.closed,"Esc 还原且保留窗口");
            win.format.SelectedIndex=Array.IndexOf(ImageCodec.Types,"webp");win.format.SelectedIndex=0;win.format.SelectedIndex=1;
            await win.Pending;
            Check("race",win.Result?.Type=="jpg"&&win.submit.IsEnabled,"快速换格式时只展示最后一份编码");
            win.draft["jpg"]=new(Quality:7);win.LoadFields(true);await win.Pending;
            Check("reset",win.Result?.Options.Quality==95,"重置格式设置，质量回到 95");
            win.SetZoom(2.5);view(win,"export-detail",1116,716);
        }finally{win.Close();}
        string animated=Path.Combine(root,"frames","sequence.gif");
        var moving=new ExportStudio(null,new(),Images.Load(animated),"gif","sample.gif",false,animated);
        try{
            Check("input", !moving.ExportKey(Key.Space,ModifierKeys.None,new Button()) &&
                !moving.ExportKey(Key.Right,ModifierKeys.None,new Slider()) &&
                !moving.ExportKey(Key.Left,ModifierKeys.None,new TextBox()) &&
                !moving.ExportKey(Key.Space,ModifierKeys.Control,moving.after) &&
                !moving.timer.IsEnabled && moving.frames==null,"按钮的空格、滑块及输入框方向键不切入动画控制");
            moving.ExportKey(Key.Right,ModifierKeys.None,moving.before);
            Check("step",moving.frame==1&&moving.frames!.Count==3&&moving.timer.Interval.TotalMilliseconds==130,"右方向键逐帧和时间间隔");
            moving.ExportKey(Key.Left,ModifierKeys.None,moving.before);moving.ExportKey(Key.Left,ModifierKeys.None,moving.before,true);
            Check("prev",moving.frame==2&&moving.before.Source==moving.frames!.At(2),"左方向键回绕至原图末帧");
            moving.ExportKey(Key.Space,ModifierKeys.None,moving.before);
            moving.ExportKey(Key.Space,ModifierKeys.None,moving.before,true);
            Check("play",moving.timer.IsEnabled,"空格启动原图播放，键盘自动重复不打断");
            moving.ExportKey(Key.Space,ModifierKeys.None,moving.before);
            Check("pause",!moving.timer.IsEnabled,"再次按下暂停");
        }finally{moving.Close();}
        for(int i=1;i<4;i++){
            var data=ImageCodec.Encode(CodecChecks.Fixture(),"png",new(Photometric:i));
            File.WriteAllBytes(Path.Combine(folder,"color-mode-"+i+".png"),data);
            using var pic=new MagickImage(data);
            bool ok=i==1?data[25]==2:i==2?pic.ColorSpace==ColorSpace.Gray:pic.TotalColors<=2;
            Check("mode"+i,ok,$"PNG 颜色类型 {data[25]}，颜色空间 {pic.ColorSpace}，颜色数 {pic.TotalColors}");
        }
    }
}