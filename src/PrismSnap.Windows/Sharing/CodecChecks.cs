using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PrismSnap;

internal static class CodecChecks
{
    internal static BitmapSource Fixture()
    {
        return Images.Draw(232,124,dc=>{
            dc.DrawRectangle(new LinearGradientBrush(Colors.DarkSlateBlue,Colors.LightGreen,30),null,new System.Windows.Rect(0,0,232,124));
            dc.DrawEllipse(Brushes.Tomato,new Pen(Brushes.Gold,4),new System.Windows.Point(78,71),36,36);
            dc.DrawRoundedRectangle(Brushes.White,null,new System.Windows.Rect(116,23,96,72),9,9);
        });
    }
    static byte[] Rgb(BitmapSource src)
    {
        var conv=new FormatConvertedBitmap(src,PixelFormats.Bgr24,null,0);
        var raw=new byte[conv.PixelWidth*conv.PixelHeight*3];conv.CopyPixels(raw,conv.PixelWidth*3,0);return raw;
    }
    internal static void Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var reference=Images.WithResolution(Fixture(),180);
        var log=Path.Combine(folder,"codec.tsv");
        int failed=0;
        void Record(string key,bool ok,string note)
        {
            File.AppendAllText(log,$"codec.{key}\t{(ok?"PASS":"FAIL")}\t{note}\n");
            if(!ok)failed++;
        }
        foreach(var type in ImageCodec.Types.Where(t=>t!="pdf")){
            try{
                var data=ImageCodec.Encode(reference,type,new CodecOptions(90));
                File.WriteAllBytes(Path.Combine(folder,"basic."+type),data);
                var decoded=ImageCodec.Decode(data,type);
                var equal=Rgb(decoded).SequenceEqual(Rgb(reference));
                Record(type,decoded.PixelWidth==232&&decoded.PixelHeight==124&&(type is not ("png" or "webp" or "bmp" or "tif" or "tga" or "pcx")||equal),
                    $"{data.Length} 字节，{decoded.PixelWidth} × {decoded.PixelHeight}，RGB 逐像素相等 {equal}");
            }catch(Exception ex){Record(type,false,ex.GetBaseException().Message);}
        }
        foreach(var (i,sample) in new[]{(0,0x11),(1,0x21),(2,0x22)}){
            foreach(bool prog in new[]{true,false}){
                var data=ImageCodec.Encode(reference,"jpg",new(87,i,prog,i%2==0,i,2));
                int start=Enumerable.Range(0,data.Length-12).FirstOrDefault(k=>data[k]==255&&data[k+1]==(prog?194:192));
                Record($"jpeg{i}.{prog}",start>0&&data[start+11]==sample,$"SOF 帧头 0x{data[start+1]:X2} 采样 0x{data[start+11]:X2} DCT 方法 {i}");
                File.WriteAllBytes(Path.Combine(folder,$"sample{i}-{prog}.jpg"),data);
            }
        }
        for(int c=0;c<6;c++){
            try{
                var d=ImageCodec.Encode(reference,"tif",new(Tiff:c));
                File.WriteAllBytes(Path.Combine(folder,$"method{c}.tif"),d);
                var b=ImageCodec.Decode(d,"tif");
                Record("tiff"+c,b.PixelWidth==232&&b.PixelHeight==124,$"单页 TIFF {d.Length} 字节，解码位深 {b.Format.BitsPerPixel}");
            }catch(Exception ex){Record("tiff"+c,false,ex.GetBaseException().Message);}
        }
        byte[]? prior=null;
        foreach(bool interlace in new[]{false,true}){
            foreach(int level in new[]{0,9}){
                var data=ImageCodec.Encode(reference,"png",new(Compression:level,Interlace:interlace));
                var b=ImageCodec.Decode(data,"png");
                Record($"png.{interlace}.{level}",Rgb(reference).SequenceEqual(Rgb(b))&&data[28]==(interlace?1:0)&&(level==0||data.Length<prior!.Length),
                    $"PNG 隔行标记 {data[28]}，{level} 级压缩，{data.Length} 字节");
                prior=data;
            }
        }
        var web=ImageCodec.Encode(reference,"webp",new(48,Lossless:false));
        Record("webpLossy",!Rgb(reference).SequenceEqual(Rgb(ImageCodec.Decode(web,"webp"))),"有损 WebP，启用增强 YUV 转换");
        foreach(int count in new[]{4,8,16,32,64,128,256}){
            var data=ImageCodec.Encode(reference,"gif",new(Colors:count,Interlace:true));
            var b=ImageCodec.Decode(data,"gif");var pixels=Rgb(b);
            int colors=Enumerable.Range(0,pixels.Length/3).Select(i=>pixels[3*i]+pixels[3*i+1]*256+pixels[3*i+2]*65536).Distinct().Count();
            Record("gif"+count,colors<=count&&colors>1,$"上限 {count}，实测 {colors} 色");
        }
        var preserve=Path.Combine(folder,"filetime.png");
        File.WriteAllText(preserve,"other");
        var stamp=new DateTime(2017,6,8,12,0,0,DateTimeKind.Utc);File.SetLastWriteTimeUtc(preserve,stamp);
        ImageCodec.Write(preserve,ImageCodec.Encode(reference,"png",new()),true);
        Record("keepTime",File.GetLastWriteTimeUtc(preserve)==stamp,"保存后保留修改时间");
        if(failed>0)throw new InvalidDataException($"{failed} 个图像编码测试失败，详见 codec.tsv。");
    }
}