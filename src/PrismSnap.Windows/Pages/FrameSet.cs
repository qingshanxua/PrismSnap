using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace PrismSnap;

// Decode delta frames before editing. Editors and undo stacks are created only for pages the user visits.
internal sealed class FrameSet
{
    internal readonly BitmapSource[] Pictures;
    internal readonly Artboard?[] Edited;
    internal readonly int[] Delay;
    internal readonly uint Loops;
    internal int Index;
    internal bool Animated;
    internal int Count=>Pictures.Length;
    internal bool Dirty=>Edited.Any(x=>x?.Dirty==true);
    internal FrameSet(BitmapSource[] pages,int[] delay,uint loops,bool animated)
    {
        Pictures=pages;Delay=delay;Loops=loops;Animated=animated;Edited=new Artboard?[pages.Length];
        if(pages.Length<1||delay.Length!=pages.Length)throw new InvalidDataException("页数异常。");
    }
    internal BitmapSource At(int page)=>Edited[page]?.Render()??Pictures[page];
    internal static FrameSet? Open(string filename)
    {
        var ext=Path.GetExtension(filename).ToLowerInvariant();
        if(ext is not(".tif" or ".tiff" or ".gif" or ".ico" or ".webp"))return null;
        var format=ext switch{".gif"=>MagickFormat.Gif,".ico"=>MagickFormat.Ico,".webp"=>MagickFormat.WebP,_=>MagickFormat.Tiff};
        bool animate=ext is ".gif" or ".webp";
        using var input=File.OpenRead(filename);
        using(var peek=new MagickImageCollection()){
            peek.Ping(input,new MagickReadSettings{Format=format});
            if(peek.Count<2)return null;
            if(peek.Count>6000||peek.Sum(frame=>animate?Math.Max((long)frame.Width*frame.Height,(long)(frame.Page?.Width??0)*(frame.Page?.Height??0)):(long)frame.Width*frame.Height)>140000000L)
                throw new InvalidDataException("帧数或总像素过大，请先分段处理。");
            input.Position=0;
        }
        using var frames=new MagickImageCollection();
        frames.Read(input,format);
        if(animate)frames.Coalesce();
        var pages=new BitmapSource[frames.Count];var times=new int[frames.Count];
        for(int i=0;i<frames.Count;i++)
        {
            var frame=frames[i];
            int ticks=(int)frame.AnimationTicksPerSecond;
            times[i]=ticks>0&&frame.AnimationDelay>0?Math.Max(10,(int)Math.Round(frame.AnimationDelay*1000d/ticks)):100;
            frame.AutoOrient();frame.ResetPage();
            using var png=new MemoryStream(frame.ToByteArray(MagickFormat.Png32));pages[i]=Images.Decode(png);
        }
        return new(pages,times,frames[0].AnimationIterations,animate);
    }
    internal void Write(string filename)
    {
        var ext=Path.GetExtension(filename).ToLowerInvariant();
        var format=ext switch{".gif"=>MagickFormat.Gif,".webp"=>MagickFormat.WebP,".tif" or ".tiff"=>MagickFormat.Tiff,_=>throw new InvalidDataException("请选择 GIF、WebP 或 TIFF 格式。")};
        var sources=Enumerable.Range(0,Count).Select(At).ToArray();
        int w=sources.Max(b=>b.PixelWidth),h=sources.Max(b=>b.PixelHeight);
        if(format!=MagickFormat.Tiff&&(long)w*h*Count>140000000L)throw new InvalidDataException("动画画布超出内存预算。请导出多页 TIFF。");
        using var frames=new MagickImageCollection();
        for(int i=0;i<Count;i++)
        {
            var b=sources[i];
            if(format!=MagickFormat.Tiff&&(b.PixelWidth!=w||b.PixelHeight!=h)){
                var origin=b;
                b=Images.Draw(w,h,d=>d.DrawImage(origin,new Rect((w-origin.PixelWidth)/2,(h-origin.PixelHeight)/2,origin.PixelWidth,origin.PixelHeight)));
            }
            var frame=new MagickImage(Images.Bytes(b),MagickFormat.Png);
            frames.Add(frame);
            frame.AnimationDelay=(uint)Math.Max(1,(int)Math.Round(Delay[i]/10d));frame.AnimationTicksPerSecond=100;frame.AnimationIterations=Loops;
            frame.GifDisposeMethod=GifDisposeMethod.Background;
            if(format==MagickFormat.Tiff)frame.Settings.Compression=CompressionMethod.Zip;
            if(format==MagickFormat.WebP)frame.Quality=100;
        }
        Images.Write(filename,tmp=>{using var output=File.Create(tmp);frames.Write(output,format);});
    }
}

// Only the metadata fields displayed in the inspector are read. Location data is not included.
internal static class PictureFacts
{
    static readonly Dictionary<string,string> Labels=new()
    {
        ["Make"]="相机厂商",["Model"]="相机型号",["Software"]="软件",["DateTime"]="修改时间",["DateTimeOriginal"]="拍摄时间",
        ["ExposureTime"]="曝光时间",["ExposureProgram"]="曝光程序",["ExposureBiasValue"]="曝光补偿",["FNumber"]="光圈",
        ["MaxApertureValue"]="最大光圈",["ISOSpeedRatings"]="ISO",["ISOSpeed"]="ISO",["Flash"]="闪光灯",
        ["FocalLength"]="焦距",["MeteringMode"]="测光模式",["LensModel"]="镜头",["Orientation"]="方向"
    };
    internal static List<(string Label,string Value)> Read(string? file,BitmapSource image)
    {
        var list=new List<(string,string)>{
            ("像素尺寸",$"{image.PixelWidth:N0} × {image.PixelHeight:N0}"),
            ("分辨率",$"{image.DpiX:0.##} × {image.DpiY:0.##} dpi"),
            ("画布色深",$"{image.Format.BitsPerPixel} 位 · {image.Format}")};
        if(!File.Exists(file))return list;
        var info=new FileInfo(file);
        list.Add(("文件名",info.Name));list.Add(("所在位置",info.DirectoryName??""));
        list.Add(("类型",info.Extension.TrimStart('.').ToUpperInvariant()));list.Add(("大小",info.Length.ToString("N0")+" 字节"));
        list.Add(("属性",info.Attributes.ToString()));list.Add(("最后写入",info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")));
        var format=info.Extension.ToLowerInvariant() switch{
            ".jpg" or ".jpeg"=>MagickFormat.Jpeg,".png"=>MagickFormat.Png,".tif" or ".tiff"=>MagickFormat.Tiff,".webp"=>MagickFormat.WebP,".avif"=>MagickFormat.Avif,_=>MagickFormat.Unknown};
        if(format==MagickFormat.Unknown)return list;
        try{
            using var stream=info.OpenRead();
            using var reader=new MagickImage();
            reader.Ping(stream,new MagickReadSettings{Format=format,FrameCount=1});
            var exif=reader.GetExifProfile();if(exif==null)return list;
            foreach(var item in exif.Values){
                if(!Labels.TryGetValue(item.Tag.ToString(),out var label))continue;
                object? value=item.GetValue();
                string text=value is Array a?string.Join(" ",a.Cast<object>().Take(16)):value?.ToString()??"";
                if(text.Length>500)text=text.Substring(0,500)+"…";
                if(!string.IsNullOrWhiteSpace(text))list.Add((label,text.Trim('\0',' ')));
            }
        }catch(Exception ex)when(ex is IOException or MagickException or ArgumentException){list.Add(("元数据","读取失败"));}
        return list;
    }
}
