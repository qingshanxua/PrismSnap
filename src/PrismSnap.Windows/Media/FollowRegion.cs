using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Forms=System.Windows.Forms;

namespace PrismSnap;
internal sealed class MovingSource
{
    readonly Rectangle bounds;
    ScreenLayout? layout;
    readonly int fps;
    readonly bool cursor;
    readonly object gate=new();
    Rectangle current;
    volatile bool done;
    internal Rectangle Current{get{lock(gate)return current;}}
    internal MovingSource(Rectangle initial,Rectangle limit,int rate,bool pointer)
    {
        if(!limit.Contains(initial)||initial.Width<8||initial.Height<8)throw new ArgumentException("录制框需要位于单个显示器内，或在录制选项中允许跨屏移动。");
        bounds=limit;current=initial;fps=Math.Clamp(rate,1,120);cursor=pointer;
    }
    internal static MovingSource For(CapturePlan p)
    {
        Rectangle region=new(p.X,p.Y,p.W,p.H);
        var current=ScreenLayout.Current();
        var limit=p.Settings?.AcrossScreens==true?current.All:Forms.Screen.FromRectangle(region).Bounds;
        return new MovingSource(region,limit,p.Fps,p.Pointer){layout=current};
    }
    // Avoid constant drift for small hand movements. Follow only as the pointer
    // enters the outer fifth of the recorded rectangle.
    internal Rectangle Follow(Point pointer)
    {
        lock(gate){
            int Origin(int x,int lo,int hi,int n,int start)
            {
                int margin=Math.Max(1,n/5);
                int next=x<start+margin?x-margin:x>=start+n-margin?x+margin+1-n:start;
                return Math.Clamp(next,lo,hi-n);
            }
            current=new Rectangle(Origin(pointer.X,bounds.Left,bounds.Right,current.Width,current.Left),
                Origin(pointer.Y,bounds.Top,bounds.Bottom,current.Height,current.Top),current.Width,current.Height);
            return current;
        }
    }
    internal void Stop()=>done=true;
    internal async Task Send(Stream output,Action<Graphics,Rectangle,int>? sample=null,int sampleCount=0)
    {
        var area=Current;
        int stride=checked(4*area.Width);
        var buffer=GC.AllocateUninitializedArray<byte>(checked(stride*area.Height),pinned:true);
        try{
            using var bitmap=new Bitmap(area.Width,area.Height,stride,PixelFormat.Format32bppRgb,Marshal.UnsafeAddrOfPinnedArrayElement(buffer,0));
            using var g=Graphics.FromImage(bitmap);
            var clock=Stopwatch.StartNew();int index=0;
            while(!done){
                var box=Current;
                if(sample!=null){
                    if(index>=sampleCount)break;
                    sample(g,box,index);
                }else{
                    ScreenFrame.Draw(layout??ScreenLayout.Current(),g,box);
                }
                g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
                if(sample==null&&cursor)Desktop.PaintCurrentCursor(buffer,box);
                await output.WriteAsync(buffer.AsMemory()).ConfigureAwait(false);
                ++index;
                int ms=(int)Math.Round(index*1000d/fps-clock.Elapsed.TotalMilliseconds);
                if(ms>0)await Task.Delay(ms).ConfigureAwait(false);
                else if(ms<-100&&sample==null)index=Math.Max(index,(int)(clock.Elapsed.TotalSeconds*fps));
            }
        }finally{
            GC.KeepAlive(buffer);
            await output.DisposeAsync().ConfigureAwait(false);
        }
    }
}

internal sealed partial class CaptureEngine
{
    MovingSource? mover;
    Task? sourceJob;
    internal Rectangle Bounds=>mover?.Current??new Rectangle(plan.X,plan.Y,plan.W,plan.H);
    internal Rectangle TrackPointer(Point point)=>mover?.Follow(point)??Bounds;
    internal static bool Moves(CapturePlan p)=>p.Settings?.TrackRegion==true&&p.Extension!=".mp3"&&!(p.Camera!=""&&p.Settings.CameraCorner==4);
    static List<string> RawInput(CapturePlan p)=>new(){
        "-hide_banner","-loglevel","info","-thread_queue_size","3","-f","rawvideo","-pixel_format","bgra","-video_size",$"{p.W}x{p.H}",
        "-framerate",MovieTools.N(p.Fps),"-use_wallclock_as_timestamps","1","-i","pipe:0"};
}