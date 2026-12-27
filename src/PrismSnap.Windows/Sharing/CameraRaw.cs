using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
namespace PrismSnap;

// Import only. The exported image is a rendered 8-bit sRGB image, never an edited sensor file.
internal static partial class CameraRaw
{
    internal static BitmapSource Read(string path)
    {
        if(!Images.CameraSource(path)||!Enum.TryParse<MagickFormat>(Path.GetExtension(path)[1..],true,out var format))
            throw new InvalidDataException("未识别相机文件扩展名。");
        using var original=File.OpenRead(path);
        if(original.Length>1024L*1024*1024||original.Length<32)throw new InvalidDataException("请检查原片大小和文件完整性。");
        try{
            var orientation=SensorOrientation(original);
            using var frame=new MagickImage(original,format);
            if((long)frame.Width*frame.Height>100000000)throw new InvalidDataException("原片大于一亿像素，超出画布上限。");
            if(orientation.HasValue&&(format==MagickFormat.Dng||(orientation.Value,frame.Orientation) is
                (ImageMagick.Orientation.TopRight,ImageMagick.Orientation.TopLeft) or
                (ImageMagick.Orientation.BottomLeft,ImageMagick.Orientation.TopRight) or
                (ImageMagick.Orientation.LeftTop,ImageMagick.Orientation.BottomLeft)))
                frame.Orientation=orientation.Value;
            return ToDisplay(frame);
        }catch(MagickException ex){
            throw new InvalidDataException("此型号的原片解码失败。请检查相机型号、压缩方式和文件完整性。\n"+ex.Message,ex);
        }
    }

    internal static BitmapSource ToDisplay(MagickImage frame)
    {
        frame.AutoOrient();
        frame.ColorSpace=ColorSpace.sRGB;
        frame.Strip();
        using var pixels=frame.GetPixels();
        int w=checked((int)frame.Width),h=checked((int)frame.Height);
        var buffer=pixels.ToByteArray(PixelMapping.BGR)!;
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr24,null,buffer,checked(w*3));
        result.Freeze();return result;
    }

    // A small public-format fixture with 16-bit RGGB samples and no JPEG preview.
    internal static byte[] Sample(int pattern=0,ushort orientation=1,ushort depth=16,string? make=null)
    {
        byte[] mosaic=pattern switch{
            0=>new byte[]{0,1,1,2},1=>new byte[]{2,1,1,0},2=>new byte[]{1,0,2,1},3=>new byte[]{1,2,0,1},
            _=>throw new ArgumentOutOfRangeException(nameof(pattern))};
        if(depth is not (10 or 12 or 14 or 16)||orientation is <1 or >8)throw new ArgumentOutOfRangeException();
        const int w=320,h=224, start=1024;
        var tags=new SortedDictionary<ushort,(ushort t,uint n,byte[] data)>();
        void Short(ushort id,params ushort[] a)=>tags[id]=(3,(uint)a.Length,a.SelectMany(x=>BitConverter.GetBytes(x)).ToArray());
        void Long(ushort id,params uint[] a)=>tags[id]=(4,(uint)a.Length,a.SelectMany(x=>BitConverter.GetBytes(x)).ToArray());
        void Bytes(ushort id,params byte[] a)=>tags[id]=(1,(uint)a.Length,a);
        void Label(ushort id,string value){var b=Encoding.ASCII.GetBytes(value+"\0");tags[id]=(2,(uint)b.Length,b);}
        Long(254,0);Long(256,w);Long(257,h);Short(258,depth);Short(259,1);Short(262,32803);
        Label(271,make??"Prism");Label(272,make==null?"Sensor chart":"Prism synthetic");
        if(make!=null)Label(305,"PrismSnap synthetic CFA");
        Long(273,start);Short(274,orientation);Short(277,1);
        Long(278,h);Long(279,(uint)(w*h*depth/8));Short(284,1);Short(33421,2,2);Bytes(33422,mosaic);
        if(make==null){
        Bytes(50706,1,4,0,0);Bytes(50707,1,1,0,0);Label(50708,"Prism Sensor chart");
        Bytes(50710,0,1,2);Short(50711,1);Short(50713,1,1);Short(50714,0);Long(50717,(1u<<depth)-1);
        Long(50719,0,0);Long(50720,w,h);Short(50778,21);
        tags[50721]=(10,9,new[]{1,1,0,1,0,1,0,1,1,1,0,1,0,1,0,1,1,1}.SelectMany(x=>BitConverter.GetBytes(x)).ToArray());
        tags[50728]=(5,3,new[]{1,1,1,1,1,1}.SelectMany(x=>BitConverter.GetBytes(x)).ToArray());
        }
        using var stream=new MemoryStream();
        using var bw=new BinaryWriter(stream);
        bw.Write((ushort)0x4949);bw.Write((ushort)42);bw.Write(8U);bw.Write((ushort)tags.Count);
        uint next=(uint)(8+2+tags.Count*12+4);
        foreach(var pair in tags){
            var(t,n,data)=pair.Value;bw.Write(pair.Key);bw.Write(t);bw.Write(n);
            if(data.Length<=4){bw.Write(data);bw.Write(new byte[4-data.Length]);}
            else{
                bw.Write(next);var p=stream.Position;stream.Position=next;bw.Write(data);next+=(uint)((data.Length+1)&~1);
                if(next>start)throw new InvalidDataException();stream.Position=p;
            }
        }
        bw.Write(0U);stream.Position=start;
        uint pending=0;int used=0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int index=mosaic[2*(y&1)+(x&1)];
            int gain=y<112?1:index==(x/108)?4:1;
            int brightness=y<112?2000+175*x:13500;
            int sample=brightness*gain;
            if(depth==16)bw.Write((ushort)sample);
            else{
                // Uncompressed, non-byte-aligned samples are packed MSB first in each row.
                pending=(pending<<depth)|(uint)(sample>>(16-depth));used+=depth;
                while(used>=8){used-=8;bw.Write((byte)(pending>>used));pending&=(1u<<used)-1;}
            }
        }
        return stream.ToArray();
    }
    internal static void Check(string root)
    {
        Directory.CreateDirectory(root);
        using var log=new StreamWriter(Path.Combine(root,"camera.tsv")){AutoFlush=true};
        void Verify(string id,bool ok,string text){log.WriteLine($"raw.{id}\t{(ok?"PASS":"FAIL")}\t{text}");if(!ok)throw new InvalidDataException(text);}
        var bytes=Sample();var file=Path.Combine(root,"chart.DNG");File.WriteAllBytes(file,bytes);
        Verify("filters",Images.RawPatterns.Split(';').All(x=>Images.CameraSource(x)&&Enum.TryParse<MagickFormat>(x[2..],true,out _))&&!Images.CameraSource("frame.png"),"相机筛选扩展名映射到解码器类型");
        var frame=Images.Load(file);
        Verify("size",frame.PixelWidth==320&&frame.PixelHeight==224,$"无缩略图合成 DNG 解码为 {frame.PixelWidth}×{frame.PixelHeight}");
        var samples=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
        byte[] Pixel(int x,int y){var b=new byte[4];samples.CopyPixels(new System.Windows.Int32Rect(x,y,1,1),b,4,0);return b;}
        var l=Pixel(20,40);var r=Pixel(290,40);
        Verify("range",r[1]-l[1]>70,$"水平渐变两端绿色通道 {l[1]} 到 {r[1]}");
        Verify("color",Pixel(48,168)[2]>Pixel(160,168)[2]&&Pixel(275,168)[0]>Pixel(48,168)[0],"RGGB 阵列的红蓝区域分别显色");
        bool declined=false;
        try{ImageCodec.Save(file,frame,new Preferences());}catch(InvalidOperationException){declined=true;}
        Verify("protect",declined&&File.ReadAllBytes(file).SequenceEqual(bytes),"保护传感器原始数据，比较文件全部字节");
        var rendered=Path.Combine(root,"chart.png");ImageCodec.Save(rendered,frame,new Preferences());
        var result=Images.Load(rendered);Verify("export",result.PixelWidth==320&&result.PixelHeight==224,"另存 PNG 重新打开");
        MosaicChecks(root,Verify);
        NonDngChecks(root,Verify);
        StripChecks(root,Verify);
    }
}
