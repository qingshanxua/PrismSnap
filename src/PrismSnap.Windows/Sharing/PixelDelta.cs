using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

internal sealed record PixelBounds(int X,int Y,int Width,int Height);
internal sealed record PixelReport(int WidthA,int HeightA,int WidthB,int HeightB,int Tolerance,
    int Shared,int OnlyA,int OnlyB,int Different,int Total,int Maximum,double MeanAbsolute,double RootMeanSquare,
    PixelBounds? ChangedArea,int[] Histogram)
{
    public double Percentage=>100d*Different/Total;
    public bool Exact=>OnlyA==0&&OnlyB==0&&Maximum==0;
    internal string Json()=>JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true});
}

// Compare at native resolution, including alpha. Keep one byte of maximum
// channel error per shared pixel. A narrow scan buffer bounds transient memory.
internal sealed class PixelDelta
{
    internal readonly int Width,Height,SharedWidth,SharedHeight,AWidth,AHeight,BWidth,BHeight;
    readonly int[] histogram=new int[256];
    readonly Extent[] limits=new Extent[256];
    readonly byte[] delta;
    readonly long sum,sumSquares;
    struct Extent
    {
        internal int minX,minY,maxX,maxY;
        internal bool active;
        internal void Add(int x,int y){
            if(!active){minX=maxX=x;minY=maxY=y;active=true;return;}
            minX=Math.Min(minX,x);minY=Math.Min(minY,y);
            maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);
        }
        internal PixelBounds? Result()=>active?new(minX,minY,maxX-minX+1,maxY-minY+1):null;
    }
    static BitmapSource Direct(BitmapSource frame)=>
        frame.Format==PixelFormats.Pbgra32||frame.Format==PixelFormats.Bgra32?frame:new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
    internal static string Inspect(BitmapSource frame,int x,int y)
    {
        if(x<0||y<0||x>=frame.PixelWidth||y>=frame.PixelHeight)return "—";
        var pixel=new byte[4];var src=Direct(frame);src.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
        if(src.Format==PixelFormats.Pbgra32)PngSource.Unpack(pixel,4);
        return $"#{pixel[2]:X2}{pixel[1]:X2}{pixel[0]:X2}{pixel[3]:X2}";
    }
    internal int? ErrorAt(int x,int y)=>x<0||y<0||x>=SharedWidth||y>=SharedHeight?null:delta[y*SharedWidth+x];
    internal PixelDelta(BitmapSource a,BitmapSource b,CancellationToken stop=default)
    {
        stop.ThrowIfCancellationRequested();
        AWidth=a.PixelWidth;BWidth=b.PixelWidth;AHeight=a.PixelHeight;BHeight=b.PixelHeight;
        Width=Math.Max(AWidth,BWidth);Height=Math.Max(AHeight,BHeight);
        if((long)Width*Height>80_000_000)throw new InvalidDataException("对照画布超过八千万像素，请裁剪后再试。");
        SharedWidth=Math.Min(AWidth,BWidth);SharedHeight=Math.Min(AHeight,BHeight);
        int stride=4*SharedWidth,batch=Math.Min(SharedHeight,Math.Max(1,1048576/stride));
        var row1=new byte[stride*batch];var row2=new byte[stride*batch];
        delta=new byte[SharedWidth*SharedHeight];
        a=Direct(a);b=Direct(b);
        for(int y=0;y<SharedHeight;y+=batch){
            stop.ThrowIfCancellationRequested();
            int count=Math.Min(batch,SharedHeight-y);
            var block=new Int32Rect(0,y,SharedWidth,count);
            a.CopyPixels(block,row1,stride,0);b.CopyPixels(block,row2,stride,0);
            if(a.Format==PixelFormats.Pbgra32)PngSource.Unpack(row1,stride*count);
            if(b.Format==PixelFormats.Pbgra32)PngSource.Unpack(row2,stride*count);
            for(int dy=0,index=0;dy<count;dy++){
                for(int x=0;x<SharedWidth;x++,index+=4){
                    int p=Math.Abs(row1[index]-row2[index]),q=Math.Abs(row1[index+1]-row2[index+1]);
                    int r=Math.Abs(row1[index+2]-row2[index+2]),alpha=Math.Abs(row1[index+3]-row2[index+3]);
                    int maximum=Math.Max(Math.Max(p,q),Math.Max(r,alpha));
                    sum+=p+q+r+alpha;sumSquares+=p*p+q*q+r*r+alpha*alpha;
                    histogram[maximum]++;
                    delta[(y+dy)*SharedWidth+x]=(byte)maximum;
                    if(maximum!=0)limits[maximum].Add(x,y+dy);
                }
            }
        }
    }
    internal PixelReport Describe(int tolerance)
    {
        if(tolerance is <0 or >255)throw new ArgumentOutOfRangeException(nameof(tolerance));
        int shared=delta.Length,onlyA=AWidth*AHeight-shared,onlyB=BWidth*BHeight-shared;
        var area=new Extent();
        void Extra(int w,int h){
            if(w>SharedWidth){area.Add(SharedWidth,0);area.Add(w-1,h-1);}
            if(h>SharedHeight){area.Add(0,SharedHeight);area.Add(w-1,h-1);}
        }
        Extra(AWidth,AHeight);Extra(BWidth,BHeight);
        int different=onlyA+onlyB,peak=0;
        for(int i=1;i<256;i++){
            if(histogram[i]==0)continue;
            peak=i;
            if(i<=tolerance)continue;
            different+=histogram[i];
            var range=limits[i];area.Add(range.minX,range.minY);area.Add(range.maxX,range.maxY);
        }
        return new(AWidth,AHeight,BWidth,BHeight,tolerance,shared,onlyA,onlyB,different,shared+onlyA+onlyB,
            peak,sum/(4d*shared),Math.Sqrt(sumSquares/(4d*shared)),area.Result(),(int[])histogram.Clone());
    }
    static BitmapPalette Palette()
    {
        // Low errors stay visible against the dark field. Extra areas have
        // distinct colors so that missing pixels never resemble matched ones.
        var list=new List<Color>{Color.FromRgb(24,42,55)};
        for(int i=1;i<=252;i++)list.Add(Color.FromRgb(255,(byte)(202-(i-1)*153/251),(byte)(78+(i-1)*21/251)));
        list.Add(Color.FromRgb(47,207,193));
        list.Add(Color.FromRgb(155,141,255));
        list.Add(Color.FromRgb(8,16,27));
        return new BitmapPalette(list);
    }
    internal BitmapSource Heat(int tolerance,CancellationToken token=default)
    {
        if(tolerance is <0 or >255)throw new ArgumentOutOfRangeException(nameof(tolerance));
        token.ThrowIfCancellationRequested();
        var map=new byte[checked(Width*Height)];
        for(int y=0;y<Height;y++){
            token.ThrowIfCancellationRequested();
            int nx=y<SharedHeight?SharedWidth:0;
            int at=y*Width,ptr=y*SharedWidth;
            for(int x=0;x<nx;x++){
                int v=delta[ptr+x];
                map[at+x]=v<=tolerance?(byte)0:(byte)(1+(v-1)*251/254);
            }
            for(int x=nx;x<Width;x++)map[at+x]=x<AWidth&&y<AHeight?(byte)253:x<BWidth&&y<BHeight?(byte)254:(byte)255;
        }
        var frame=BitmapSource.Create(Width,Height,96,96,PixelFormats.Indexed8,Palette(),map,Width);
        frame.Freeze();return frame;
    }
}
