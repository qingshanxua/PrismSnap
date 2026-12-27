using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using D=System.Drawing;
using Box=System.Drawing.Rectangle;

namespace PrismSnap;

// This is a preview of the target crop, before the brief ease in/out and overlay composition.
// The recorder encodes YUV 4:2:0. Match the renderer's six-digit center and chroma origins.
internal readonly record struct ZoomRegion(Box Box,int Factor,bool Pointer)
{
    internal static ZoomRegion Target(Box area,int scale,double fx,double fy,bool pointer)
    {
        static int Offset(int span,int ratio,double f)
        {
            double cut=span/(double)ratio;
            double center=double.Parse(MovieTools.N(f),System.Globalization.CultureInfo.InvariantCulture)*span;
            return (int)Math.Clamp(center-cut/2,0,span-cut)&~1;
        }
        if(scale is <2 or >4||area.Width<scale||area.Height<scale)throw new ArgumentOutOfRangeException(nameof(scale));
        return new(new(area.Left+Offset(area.Width,scale,fx),area.Top+Offset(area.Height,scale,fy),
            area.Width/scale,area.Height/scale),scale,pointer);
    }
    internal BitmapSource Sample(Func<Box,bool,D.Bitmap> read,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var full=read(Box,Pointer);
        token.ThrowIfCancellationRequested();
        double factor=Math.Min(640d/full.Width,360d/full.Height);
        if(factor>=1)return Snip.Convert(full);
        using var small=new D.Bitmap(Math.Max(1,(int)Math.Round(full.Width*factor)),
            Math.Max(1,(int)Math.Round(full.Height*factor)),D.Imaging.PixelFormat.Format32bppRgb);
        using(var painter=D.Graphics.FromImage(small)){
            painter.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBilinear;
            painter.DrawImage(full,new Box(D.Point.Empty,small.Size),0,0,full.Width,full.Height,D.GraphicsUnit.Pixel);
        }
        return Snip.Convert(small);
    }
}
internal sealed partial class CaptureEngine
{
    internal ZoomRegion? PreviewCrop()
    {
        if(!clock.IsRunning||zoom is not {} z||CameraOnly||Corner==4||plan.Extension==".mp3")return null;
        return ZoomRegion.Target(Bounds,Prefs.Zoom,z.x,z.y,plan.Pointer);
    }
}

public partial class RecorderWindow
{
    string recordingTitle="录制中   ·   PrismSnap";
    Func<Box,bool,D.Bitmap> previewRead=Desktop.Read;
    CancellationTokenSource? focusWork;
    bool hiddenFocus;
    long nextPreview;
    void ClearFocus()
    {
        focusWork?.Cancel();
        nextPreview=0;
        ZoomFrame.Source=null;
        FocusCard.Visibility=Visibility.Collapsed;
    }
    void HideFocus(object sender,RoutedEventArgs e)
    {
        hiddenFocus=true;
        ClearFocus();
    }
    bool CanSample=>running&&!paused&&!busy&&!waiting&&!displayLost&&!hiddenFocus&&
        WindowState!=WindowState.Minimized&&Warning.Visibility!=Visibility.Visible&&engine?.IsZoomed==true;
    void ShowZoomStatus()
    {
        bool active=engine?.IsZoomed==true,full=engine?.ZoomFull==true&&!active;
        ZoomToggle.Content=active?"还原":"放大";
        Title=full?MovieTools.ZoomLimit:active?$"放大取景  {prefs.Zoom}×   ·   PrismSnap":recordingTitle;
        if(full)ZoomToggle.ToolTip=MovieTools.ZoomLimit;
        else if(recordingKeys.Contains(803))ZoomToggle.ToolTip=Snip.Caption("以鼠标为中心标记放大，保存时合成")+"    "+prefs.ToggleZoom;
        ZoomToggle.IsEnabled=!full;
        System.Windows.Controls.ToolTipService.SetShowOnDisabled(ZoomToggle,true);
        if(!active)ClearFocus();
    }
    // One bounded read at a time. Every pause, camera change, hide or zoom exit
    // cancels publication, including a job that is already on its way to the UI thread.
    async Task RefreshFocus()
    {
        if(!CanSample){
            if(ZoomFrame.Source!=null||focusWork!=null)ClearFocus();
            return;
        }
        long now=Environment.TickCount64;
        if(focusWork!=null||now<nextPreview)return;
        if(!CheckRecordingArea(true)){ClearFocus();return;}
        var active=engine!;
        if(active.PreviewCrop() is not {} crop){ClearFocus();return;}
        nextPreview=now+125;
        var task=focusWork=new CancellationTokenSource();
        var token=task.Token;
        var reader=previewRead;
        try{
            var frame=await Task.Run(()=>crop.Sample(reader,token),token);
            if(token.IsCancellationRequested||!CanSample||engine!=active||active.PreviewCrop() is null)return;
            ZoomFrame.Source=frame;
            FocusFactor.Text=crop.Factor+"×";
            var r=crop.Box;
            FocusDetail.Text=$"{r.Width} × {r.Height} px     ·     {r.X}, {r.Y}";
            FocusCard.Visibility=Visibility.Visible;
        }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception){
            // A missing preview must never cancel the recording or trigger further captures.
            if(!token.IsCancellationRequested){
                hiddenFocus=true;ClearFocus();
                Title=Snip.Caption("取景预览已关闭，放大效果仍会保存。");
            }
        }finally{task.Dispose();focusWork=null;}
    }
}
