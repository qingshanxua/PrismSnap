using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using System.Collections.Generic;
namespace PrismSnap;
internal static class PhotoProof
{
    internal static void Check(string folder)
    {
        Directory.CreateDirectory(folder);
        using var results=new StreamWriter(Path.Combine(folder,"orient.tsv")){AutoFlush=true};
        int failed=0;
        void Check(string id,bool ok,string message){
            if(!ok)failed++;
            results.WriteLine($"photo.{id}\t{(ok?"PASS":"FAIL")}\t{message}");
        }
        const int w=152,h=104;
        var card=Images.Draw(w,h,c=>{
            c.DrawRectangle(Brushes.DarkSlateGray,null,new Rect(0,0,w,h));
            c.DrawRectangle(Brushes.IndianRed,null,new Rect(0,0,w/2,h/2));
            c.DrawRectangle(Brushes.PaleGreen,null,new Rect(w/2,0,w/2,h/2));
            c.DrawRectangle(Brushes.Gold,null,new Rect(0,h/2,w/2,h/2));
            c.DrawEllipse(Brushes.White,null,new Point(49,36),23,9);
        });
        static byte[] Argb(BitmapSource b){
            var converted=new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
            var v=new byte[converted.PixelWidth*converted.PixelHeight*4];
            converted.CopyPixels(v,converted.PixelWidth*4,0);return v;
        }
        bool Aligned(BitmapSource target,int direction,byte[] original){
            var moved=Argb(target);
            if(target.PixelWidth!=(direction>4?h:w)||target.PixelHeight!=(direction>4?w:h))return false;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                (int xx,int yy)=direction switch{
                    1=>(x,y),2=>(w-1-x,y),3=>(w-1-x,h-1-y),4=>(x,h-1-y),
                    5=>(y,x),6=>(h-1-y,x),7=>(h-1-y,w-1-x),8=>(y,w-1-x),_=>(x,y)
                };
                if(!original.AsSpan((y*w+x)*4,4).SequenceEqual(moved.AsSpan((yy*target.PixelWidth+xx)*4,4)))return false;
            }
            return true;
        }
        using var multi=new MagickImageCollection();
        foreach(string ext in new[]{"jpg","tif","webp"}){
            var baseline=Array.Empty<byte>();
            for(int d=1;d<=8;d++){
                var file=Path.Combine(folder,$"{ext}-{d}."+ext);
                var fmt=ext switch{"jpg"=>MagickFormat.Jpeg,"tif"=>MagickFormat.Tiff,_=>MagickFormat.WebP};
                using(var image=new MagickImage(Images.Bytes(card),MagickFormat.Png)){
                    var tags=new ExifProfile();tags.SetValue(ExifTag.Orientation,(ushort)d);
                    image.SetProfile(tags);image.Orientation=(ImageMagick.Orientation)d;
                    image.Write(file,fmt);
                    if(ext=="tif")multi.Add(image.Clone());
                }
                var encoded=File.ReadAllBytes(file);var snapshot=Images.Load(file);
                var output=Path.Combine(folder,$"{ext}-{d}.png");
                Images.Save(output,snapshot);
                if(d==1)baseline=Argb(snapshot);
                bool ok=Aligned(snapshot,d,baseline)&&Aligned(ImageCodec.Load(file),d,baseline)&&Aligned(Images.Load(output),d,baseline);
                Check($"{ext}.{d}",ok&&encoded.SequenceEqual(File.ReadAllBytes(file)),
                    $"{ext.ToUpperInvariant()} 方向 {d}，读入 {snapshot.PixelWidth} × {snapshot.PixelHeight}，两条导入路径及导出后重新打开均逐像素核对");
            }
        }
        var archive=Path.Combine(folder,"pages.tif");multi.Write(archive,MagickFormat.Tiff);
        var pages=FrameSet.Open(archive)!;
        var first=Argb(pages.Pictures[0]);
        for(int d=1;d<=8;d++){
            var b=pages.Pictures[d-1];
            Images.Save(Path.Combine(folder,$"pages-{d}.png"),b);
            Check($"pages.{d}",Aligned(b,d,first),$"多页 TIFF 第 {d} 页，独立方向 {d}，{b.PixelWidth} × {b.PixelHeight}");
        }
        if(failed>0)throw new InvalidDataException($"{failed} 批次的方向不符。");
    }
}
