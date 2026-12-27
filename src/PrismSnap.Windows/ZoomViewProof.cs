using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using D=System.Drawing;
using Box=System.Drawing.Rectangle;

namespace PrismSnap;

internal sealed partial class CaptureEngine
{
    internal void SimulatePreview(bool on)
    {
        if(!App.Testing)throw new InvalidOperationException();
        if(on){clock.Restart();ChangeZoom(plan.X+plan.W/2,plan.Y+plan.H/2);}
        else{clock.Stop();zoom=null;}
    }
}
public partial class RecorderWindow
{
    internal async Task CheckZoomView(string folder,Action<Window,string,int,int> view,Action<string,bool,string> check)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var original=previewRead;
        var start=prefs;
        int hits=0;
        var box=new Box(-470,-130,960,540);
        prefs=prefs with{Zoom=3};
        var plan=new CapturePlan(box.X,box.Y,box.Width,box.Height,24,22,false,"",false,false,".mp4",folder,Settings:prefs);
        var sample=new CaptureEngine(plan);
        var read=new Box(-150,50,320,180);
        using var chart=new D.Bitmap(320,180,D.Imaging.PixelFormat.Format32bppRgb);
        using(var g=D.Graphics.FromImage(chart)){
            g.Clear(D.Color.FromArgb(241,248,248));
            g.SmoothingMode=D.Drawing2D.SmoothingMode.AntiAlias;
            using var font=new D.Font("Segoe UI",11,D.FontStyle.Bold);
            using var label=new D.Font("Segoe UI",8,D.FontStyle.Regular);
            using var dark=new D.SolidBrush(D.Color.FromArgb(30,61,78));
            using var accent=new D.SolidBrush(D.Color.FromArgb(2,137,114));
            using var light=new D.SolidBrush(D.Color.FromArgb(158,220,205));
            g.DrawString("Signal strength",font,dark,16,13);g.DrawString("32 ms",label,accent,254,17);
            for(int i=0;i<18;i++){
                int height=22+(int)(i*3.7+19*Math.Sin(i*.8));
                g.FillRectangle(i==10?accent:light,18+i*16,143-height,11,height);
            }
            g.DrawString("00:03",label,dark,15,149);g.DrawString("00:12",label,dark,141,149);g.DrawString("00:21",label,dark,267,149);
        }
        D.Bitmap Read(Box r,bool pointer)
        {
            if(r!=read||pointer)throw new InvalidDataException("Unexpected preview box");
            Interlocked.Increment(ref hits);return (D.Bitmap)chart.Clone();
        }
        try{
            engine=sample;running=true;busy=paused=waiting=false;previewRead=Read;
            liveBounds=new Rect(box.X,box.Y,box.Width,box.Height);
            Setup.Visibility=Visibility.Collapsed;Bar.Visibility=Visibility.Visible;
            Meter.Value=.47;Elapsed.Text="●  00:03:21";
            sample.SimulatePreview(true);ShowZoomStatus();
            Warning.Visibility=Visibility.Visible;
            await RefreshFocus();
            check("focusBlocked",hits==0&&ZoomFrame.Source==null,"控制条无法从成片排除时跳过预览");
            Warning.Visibility=Visibility.Collapsed;await RefreshFocus();
            check("focusTarget",sample.PreviewCrop()?.Box==read&&hits==1&&ZoomFrame.Source is BitmapSource image&&
                image.IsFrozen&&DialogProof.Same(image,Snip.Convert(chart))&&FocusCard.Visibility==Visibility.Visible,
                "负坐标桌面上 3 倍放大，按目标坐标取 320 × 180，57,600 个像素全等，无桌面访问");
            view(this,"recording-zoom",472,265);
            FocusHide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await RefreshFocus();
            check("focusHide",hiddenFocus&&hits==1&&sample.IsZoomed&&ZoomFrame.Source==null&&
                FocusCard.Visibility==Visibility.Collapsed,"隐藏取景停止读取，保留成片放大");
            hiddenFocus=false;
            var begun=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var block=new ManualResetEventSlim();
            previewRead=(r,p)=>{begun.TrySetResult();if(!block.Wait(5000))throw new TimeoutException();return Read(r,p);};
            var one=RefreshFocus();await begun.Task.WaitAsync(TimeSpan.FromSeconds(5));
            nextPreview=0;await RefreshFocus();
            SetBusy("正在切换…");block.Set();await one;
            check("focusPause",focusWork==null&&hits==2&&ZoomFrame.Source==null&&FocusCard.Visibility==Visibility.Collapsed,
                "慢帧完成晚于暂停事件，丢弃旧画面，同一时间只允许一次读取");
            busy=false;paused=true;await RefreshFocus();
            check("focusFrozen",hits==2&&ZoomFrame.Source==null,"暂停期间无预览请求");
            paused=false;previewRead=Read;await RefreshFocus();engine.ChangeZoom(0,0);ShowZoomStatus();
            check("focusReset",!sample.IsZoomed&&hits==3&&ZoomFrame.Source==null&&ZoomToggle.IsEnabled,"按还原清空预览和放大状态");
            var camera=new CaptureEngine(plan with{Camera="test",Settings=prefs with{CameraCorner=4}});
            try{
                engine=camera;camera.SimulatePreview(true);await RefreshFocus();
                check("focusCamera",hits==3&&camera.PreviewCrop()==null&&camera.IsZoomed,"纯摄像头模式下登记缩放，不另行读取桌面");
            }finally{camera.SimulatePreview(false);camera.Discard();}
            engine=sample;sample.SimulatePreview(true);previewRead=(_,_)=>throw new IOException("Simulated capture fault");
            await RefreshFocus();
            check("focusFault",hiddenFocus&&sample.IsZoomed&&ZoomFrame.Source==null&&running,"模拟采样异常时关闭取景并保留缩放时间段");
            var huge=ZoomRegion.Target(new(-6600,0,7680,4320),2,.97,.87,true);
            var resized=await Task.Run(()=>huge.Sample((r,p)=>new D.Bitmap(r.Width,r.Height),CancellationToken.None));
            check("focus8k",huge.Box==new Box(-2760,2160,3840,2160)&&huge.Pointer&&resized.PixelWidth==640&&resized.PixelHeight==360&&resized.IsFrozen,
                "合成 8K 右下角，2 倍取景裁边及预览缓存上限 640 × 360");
        }finally{
            ClearFocus();sample.SimulatePreview(false);sample.Discard();
            running=busy=paused=waiting=false;engine=null;previewRead=original;prefs=start;
        }
    }
}
