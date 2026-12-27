using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public partial class Artboard
{
    internal static BitmapSource Gamma(BitmapSource b,double gamma)=>Correct(b,0,0,0,gamma);
    internal static BitmapSource Gray(BitmapSource b)=>Correct(b,0,0,-100,1);
    // Project text pixels on candidate baselines. Rows of text give narrow peaks
    // when the direction matches the page skew. Ignore the scanner's outer rim.
    internal static double Skew(BitmapSource image)
    {
        int width=image.PixelWidth,height=image.PixelHeight;
        double scale=Math.Min(1,1150d/Math.Max(width,height));
        int w=Math.Max(1,(int)(width*scale)),h=Math.Max(1,(int)(height*scale));
        if(w<32||h<32)return 0;
        var thumb=Raster(w,h,dc=>{
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,h));dc.DrawImage(image,new Rect(0,0,w,h));
        });
        var g=new FormatConvertedBitmap(thumb,PixelFormats.Gray8,null,0);var bytes=new byte[w*h];g.CopyPixels(bytes,w,0);
        int threshold=Math.Clamp((int)(bytes.Average(x=>(double)x)*.8),45,200);
        var ink=new List<(int x,int y)>();
        for(int y=Math.Max(1,h/40);y<h-h/40;y++)
            for(int x=w/40;x<w-w/40;x++)
                if(bytes[y*w+x]<threshold&&bytes[(y-1)*w+x]>=threshold)ink.Add((x,y));
        if(ink.Count<50)return 0;
        int step=Math.Max(1,ink.Count/42000);
        double Score(double degree)
        {
            double gradient=Math.Tan(degree*Math.PI/180);
            int[] histogram=new int[h+2*w+5];
            for(int i=0;i<ink.Count;i+=step)
            {
                var p=ink[i];int row=(int)Math.Round(p.y-p.x*gradient)+w;
                histogram[row]++;
            }
            double sum=0;
            for(int y=1;y<histogram.Length-1;y++)
            {
                double q=histogram[y]*2+histogram[y-1]+histogram[y+1];sum+=q*q;
            }
            return sum;
        }
        double center=Score(0),best=center,angle=0;
        void Inspect(double start,double increment,int count)
        {
            for(int i=0;i<count;i++)
            {
                double test=start+i*increment;double score=Score(test);
                if(score>best){angle=test;best=score;}
            }
        }
        Inspect(-15,.5,61);Inspect(angle-.5,.05,21);
        return best<center*1.04||Math.Abs(angle)<.1?0:Math.Round(angle,2);
    }
    internal static BitmapSource Deskew(BitmapSource image,double? degrees=null)
    {
        var angle=degrees??-Skew(image);
        return Math.Abs(angle)<.001?image:Angle(image,angle,true,Brushes.White);
    }
    internal static BitmapSource AutoGamma(BitmapSource input)
    {
        var b=Pixels(input);double total=0;int count=0;
        for(int i=0;i<b.Length;i+=4*Math.Max(1,b.Length/4000000)){
            if(b[i+3]<64)continue;total+=.0722*b[i]+.7152*b[i+1]+.2126*b[i+2];count++;
        }
        if(count==0)return input;
        double mean=Math.Clamp(total/count/255,.01,.99);
        return Gamma(input,Math.Clamp(Math.Log(mean)/Math.Log(.78),.52,2.45));
    }
    internal static BitmapSource TrimWhite(BitmapSource b,int tolerance)
    {
        int w=b.PixelWidth,h=b.PixelHeight;
        int l=w,r=-1,t=h,bottom=-1;var pixels=Pixels(b);
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int k=(y*w+x)*4;if(pixels[k+3]<=tolerance||Math.Min(pixels[k],Math.Min(pixels[k+1],pixels[k+2]))>=255-tolerance)continue;
            l=Math.Min(x,l);t=Math.Min(y,t);r=Math.Max(x,r);bottom=Math.Max(y,bottom);
        }
        if(r<l||bottom<t)return b;
        var crop=new CroppedBitmap(b,new Int32Rect(l,t,r-l+1,bottom-t+1));crop.Freeze();return crop;
    }
    internal void AdjustPage(string action,double n=0)
    {
        if(action=="deskew")Replace(Deskew(Render()));
        else if(action=="angle.manual")Replace(Deskew(Render(),n));
        else if(action=="trim.white")Replace(TrimWhite(Render(),15));
        else if(action=="gamma.auto")Replace(AutoGamma(Render()));
        else if(action=="gamma.manual")Replace(Gamma(Render(),n));
        else Run(action);
    }
}

internal sealed record PageSource(string Title,Artboard Board)
{
    internal BitmapSource Render()=>Board.Render();
}
internal static class PageIO
{
    internal static IEnumerable<T> Interleave<T>(IReadOnlyList<T> front,IReadOnlyList<T> back,bool reverse)
    {
        for(int i=0;i<Math.Max(front.Count,back.Count);i++)
        {
            if(i<front.Count)yield return front[i];
            if(i<back.Count)yield return back[reverse?back.Count-1-i:i];
        }
    }
    internal static async Task<List<BitmapSource>> Read(string path)
    {
        var suffix=Path.GetExtension(path).ToLowerInvariant();
        var list=new List<BitmapSource>();
        if(suffix is ".tif" or ".tiff" or ".gif" or ".ico"){
            using var stream=File.OpenRead(path);var reader=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            long count=0;
            foreach(var frame in reader.Frames){
                if((count+=(long)frame.PixelWidth*frame.PixelHeight)>240000000)throw new InvalidDataException("多页文件超出内存限制，请分批导入");
                frame.Freeze();list.Add(frame);
            }
        }else if(suffix==".pdf"){
            var file=await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            var pdf=await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
            long total=0;
            for(uint i=0;i<pdf.PageCount;i++){
                using var page=pdf.GetPage(i);
                var size=page.Size;
                var factor=Math.Min(1.5,6000/Math.Max(size.Width,size.Height));
                uint w=(uint)Math.Max(1,Math.Round(size.Width*factor)),h=(uint)Math.Max(1,Math.Round(size.Height*factor));
                if((total+=(long)w*h)>240000000)throw new InvalidDataException("PDF 过长，请分批导入");
                using var output=new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(output,new Windows.Data.Pdf.PdfPageRenderOptions{DestinationWidth=w,DestinationHeight=h});
                output.Seek(0);using var stream=output.AsStreamForRead();list.Add(Images.Decode(stream));
            }
        }else if(suffix==".prism")list.Add(Artboard.LoadProject(path).Render());
        else list.Add(Images.Load(path));
        return list;
    }
    internal static void JpegTiff(string path,IReadOnlyList<BitmapSource> pages,int quality)
    {
        if(pages.Count==0)throw new ArgumentException("没有可导出的页面。");
        using var collection=new ImageMagick.MagickImageCollection();
        foreach(var src in pages){
            var img=new ImageMagick.MagickImage(Images.Bytes(src,"png"));
            collection.Add(img);img.BackgroundColor=ImageMagick.MagickColors.White;
            img.Alpha(ImageMagick.AlphaAction.Remove);img.Alpha(ImageMagick.AlphaAction.Off);
            img.Quality=(uint)Math.Clamp(quality,1,100);
            img.Settings.Compression=ImageMagick.CompressionMethod.JPEG;
        }
        Images.Write(path,tmp=>collection.Write(tmp,ImageMagick.MagickFormat.Tiff));
    }
    internal static void MultiTiff(string path,IReadOnlyList<BitmapSource> pages,TiffCompressOption compression)
    {
        if(pages.Count==0)throw new ArgumentException("没有可导出的页面。");
        var codec=new TiffBitmapEncoder{Compression=compression};
        foreach(var src in pages){
            BitmapSource target=src;
            if(compression is TiffCompressOption.Ccitt3 or TiffCompressOption.Ccitt4 or TiffCompressOption.Rle)
                target=new FormatConvertedBitmap(src,PixelFormats.BlackWhite,null,50);
            else if(compression==TiffCompressOption.Default)target=new FormatConvertedBitmap(src,PixelFormats.Bgr24,null,0);
            codec.Frames.Add(BitmapFrame.Create(target));
        }
        Images.Write(path,temporary=>{using var f=File.Create(temporary);codec.Save(f);});
    }
    internal static List<string> Numbered(string dir,string prefix,string ext,int start,int delta,int digits,bool skip,IReadOnlyList<BitmapSource> pages,int quality,Action<int>? next=null,CodecOptions? style=null)
    {
        if(string.IsNullOrWhiteSpace(prefix))throw new ArgumentException("请先填写文件名。");
        if(delta<=0)throw new ArgumentOutOfRangeException(nameof(delta));
        Directory.CreateDirectory(dir);var saved=new List<string>();int current=start;
        foreach(var image in pages){
            string path;
            do{
                string n=current.ToString("D"+Math.Clamp(digits,1,9));
                string file=FilePattern.Render(prefix,DateTime.Now,current,image.PixelWidth,image.PixelHeight);
                string stem=FilePattern.Numbered(prefix)?file:file+"_"+n;
                path=Path.Combine(dir,stem+"."+FilePattern.Extension(ext));current=checked(current+delta);
                if(!skip&&(File.Exists(path)||Directory.Exists(path)))throw new IOException($"文件已存在，已停止以避免覆盖。\n{path}");
            }while(File.Exists(path)||Directory.Exists(path));
            string stage=Path.Combine(dir,".prism-page-"+Guid.NewGuid().ToString("N")+Path.GetExtension(path));
            try{
                if(style==null||ext=="prism")App.SaveOutput(stage,image,quality);
                else File.WriteAllBytes(stage,ImageCodec.Encode(image,ext,style with{Quality=quality}));
                File.Move(stage,path,false);
                saved.Add(path);next?.Invoke(current);
            }finally{if(File.Exists(stage))File.Delete(stage);}
        }
        return saved;
    }
}
