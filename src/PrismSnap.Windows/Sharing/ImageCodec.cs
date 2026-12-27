using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Imaging;
using ImageMagick;
using ImageMagick.Formats;

namespace PrismSnap;
internal sealed record CodecOptions(
    int Quality=95,int Sampling=0,bool Progressive=false,bool Huffman=true,int Dct=0,
    int Smoothing=0,bool Lossless=true,bool SharpYuv=true,int Compression=6,int Filter=5,
    int Colors=0,int Dither=1,int Tiff=0,bool Interlace=false,bool KeepTime=false,bool Gray=false,int Photometric=0);

internal sealed partial class Preferences
{
    public Dictionary<string,CodecOptions> EncodingPresets {get;set;}=new();
    internal CodecOptions SettingsFor(string ext)
    {
        string code=ImageCodec.Extension(ext);
        return EncodingPresets.GetValueOrDefault(code)??new CodecOptions(
            Quality:code=="pdf"?100:Quality,Colors:code=="gif"?256:0);
    }
}
internal static class ImageCodec
{
    internal static readonly string[] Types={"png","jpg","webp","bmp","gif","tif","tga","pcx","pdf","ico","jp2","avif","jxl","psd","fsc","fscx"};
    internal static string Extension(string ext)=>ext.TrimStart('.').ToLowerInvariant() switch{"jpeg"=>"jpg","tiff"=>"tif",var x=>x};
    internal static readonly string[] ExportTypes=Types.Append("prism").ToArray();
    internal static string ProjectFilter=>Filter+"|棱镜工程（保留标注）|*.prism";
    internal static string Filter=>string.Join("|",Types.Select(t=>t.ToUpperInvariant()+"|*."+t));
    static MagickFormat Format(string type)=>type switch{
        "png"=>MagickFormat.Png,"jpg"=>MagickFormat.Jpeg,"gif"=>MagickFormat.Gif,"bmp"=>MagickFormat.Bmp3,
        "tif"=>MagickFormat.Tiff,"webp"=>MagickFormat.WebP,"pcx"=>MagickFormat.Pcx,"tga"=>MagickFormat.Tga,
        "ico"=>MagickFormat.Ico,"jp2"=>MagickFormat.Jp2,"avif"=>MagickFormat.Avif,"jxl"=>MagickFormat.Jxl,"psd"=>MagickFormat.Psd,
        _=>throw new InvalidDataException("未识别的图片格式。")
    };
    internal static byte[] Encode(BitmapSource pixels,string extension,CodecOptions opt)
    {
        var ext=Extension(extension);
        if(ext is "fsc" or "fscx")return new CaptureFile(pixels,Array.Empty<CaptureShape>()).Bytes();
        if(ext=="pdf"){
            using var s=new MemoryStream();Images.WritePdf(s,new[]{pixels},Math.Clamp(opt.Quality,1,100),opt.Gray);return s.ToArray();
        }
        var format=Format(ext);
        using var img=new MagickImage(Images.Bytes(pixels,"png"));
        img.Strip();
        img.Density=new Density(pixels.DpiX,pixels.DpiY,DensityUnit.PixelsPerInch);
        if(ext is "bmp" or "jpg" or "pcx"||ext=="tif"&&opt.Tiff>=3){
            img.BackgroundColor=MagickColors.White;img.Alpha(AlphaAction.Remove);img.Alpha(AlphaAction.Off);
        }
        if(opt.Photometric==1){
            img.BackgroundColor=MagickColors.White;img.Alpha(AlphaAction.Remove);img.Alpha(AlphaAction.Off);
            img.ColorSpace=ColorSpace.sRGB;img.ColorType=ColorType.TrueColor;
        }
        if(opt.Gray||opt.Photometric==2)img.Grayscale(PixelIntensityMethod.Rec709Luminance);
        if(opt.Smoothing>0)img.GaussianBlur(0,Math.Clamp(opt.Smoothing/65d,.1,1.55));
        if(ext=="ico"&&(img.Width>256||img.Height>256))img.Resize(256,256);
        int limit=opt.Photometric switch{1 or 2=>0,3=>2,_=>opt.Colors};
        if(ext=="gif"&&limit==0)limit=256;
        if(ext=="tif"&&opt.Tiff is 3 or 4)limit=2;
        if(limit==2){
            img.BackgroundColor=MagickColors.White;img.Alpha(AlphaAction.Remove);img.Alpha(AlphaAction.Off);
            img.Threshold(new Percentage(50));img.ColorType=ColorType.Bilevel;img.Depth=1;
        }
        else if(limit>=4&&limit<=256){
            img.Quantize(new QuantizeSettings{Colors=(uint)limit,DitherMethod=opt.Dither switch{0=>DitherMethod.No,2=>DitherMethod.Riemersma,_=>DitherMethod.FloydSteinberg}});
        }
        img.Quality=(uint)Math.Clamp(opt.Quality,1,100);
        switch(ext){
            case "jpg":
                img.Settings.Interlace=opt.Progressive?Interlace.Jpeg:Interlace.NoInterlace;
                img.Settings.SetDefines(new JpegWriteDefines{
                    SamplingFactor=opt.Sampling switch{1=>JpegSamplingFactor.Ratio422,2=>JpegSamplingFactor.Ratio420,_=>JpegSamplingFactor.Ratio444},
                    DctMethod=opt.Dct switch{1=>JpegDctMethod.Fast,2=>JpegDctMethod.Float,_=>JpegDctMethod.Slow},
                    OptimizeCoding=opt.Huffman
                });break;
            case "png":
                img.Settings.Interlace=opt.Interlace?Interlace.Png:Interlace.NoInterlace;
                if(opt.Photometric==1)img.Settings.SetDefine(format,"color-type",2);
                img.Settings.SetDefine(format,"compression-level",Math.Clamp(opt.Compression,0,9));
                img.Settings.SetDefine(format,"compression-filter",Math.Clamp(opt.Filter,0,5));
                img.Settings.SetDefine(format,"exclude-chunk","date,time");
                break;
            case "webp":
                img.Settings.SetDefines(new WebPWriteDefines{Lossless=opt.Lossless,UseSharpYuv=opt.SharpYuv,Exact=true});
                break;
            case "tif":
                img.Settings.Compression=opt.Tiff switch{1=>CompressionMethod.Zip,2=>CompressionMethod.NoCompression,3=>CompressionMethod.Fax,4=>CompressionMethod.Group4,5=>CompressionMethod.JPEG,_=>CompressionMethod.LZW};
                break;
            case "gif":img.Settings.Interlace=opt.Interlace?Interlace.Gif:Interlace.NoInterlace;break;
            case "avif":img.Settings.SetDefine(format,"speed",7);break;
        }
        var bytes=img.ToByteArray(format);
        if(bytes.Length==0)throw new InvalidDataException("图片编码没有返回有效数据。");
        return bytes;
    }
    internal static BitmapSource Decode(byte[] encoded,string extension)
    {
        string ext=Extension(extension);
        if(ext is "fsc" or "fscx"){
            using var archive=new MemoryStream(encoded,false);
            var doc=CaptureFile.Read(archive);
            return doc.Objects.Count==0?doc.Background:Artboard.FromCapture(doc).Render();
        }
        if(ext is "png" or "jpg" or "bmp" or "gif" or "tif"){
            try{using var s=new MemoryStream(encoded);return Images.Decode(s);}catch(Exception ex)when(ex is NotSupportedException or FileFormatException or ArgumentException){}
        }
        using var image=new MagickImage(encoded,Format(ext));
        if((long)image.Width*image.Height>100000000)throw new InvalidDataException("图像超过编辑画布上限。");
        image.AutoOrient();
        using var stream=new MemoryStream(image.ToByteArray(MagickFormat.Png32));
        return Images.Decode(stream);
    }
    internal static BitmapSource Load(string path)=>CaptureFile.Supports(path)?Artboard.FromCapture(CaptureFile.Open(path)).Render():Images.CameraSource(path)?CameraRaw.Read(path):Decode(File.ReadAllBytes(path),Path.GetExtension(path));
    internal static void Write(string path,byte[] bytes,bool preserve=false)
    {
        var old=preserve&&File.Exists(path)?File.GetLastWriteTimeUtc(path):(DateTime?)null;
        Images.Write(path,tmp=>File.WriteAllBytes(tmp,bytes));
        if(old!=null)File.SetLastWriteTimeUtc(path,old.Value);
    }
    internal static void Save(string path,BitmapSource source,Preferences p)
    {
        if(Images.CameraSource(path))throw new InvalidOperationException("请使用 PNG、TIFF 等格式另存编辑结果，保留相机原片。");
        string ext=Extension(Path.GetExtension(path));
        if(ext=="pdf"&&p.PagePdf){SheetPrint.WritePdf(path,new[]{source},p.PdfStyle,new[]{Path.GetFileName(path)});return;}
        if(p.EncodingPresets.TryGetValue(ext,out var config)||!Images.Formats.Contains(ext)||ext is "webp" or "pcx" or "tga"){
            config??=p.SettingsFor(ext);Write(path,Encode(source,ext,config),config.KeepTime);
        }else Images.Save(path,source,p.Quality);
    }
}