using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal static partial class CameraRaw
{
    // These are classic TIFF/CFA charts, not vendor files. The make tag invokes
    // the appropriate branch of the decoder but the chart has NO camera profile,
    // private compression or model-specific offsets. Keep every observed outcome.
    static void NonDngChecks(string root,Action<string,bool,string> verify)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"classic")).FullName;
        static void ToBigEndian(byte[] f)
        {
            int count=BitConverter.ToUInt16(f,8);
            for(int i=0;i<count;i++){
                int p=10+i*12,t=BitConverter.ToUInt16(f,p+2);
                int n=(int)BitConverter.ToUInt32(f,p+4);
                if(t==3&&n<=2){for(int j=0;j<n;j++)Array.Reverse(f,p+8+j*2,2);}
                else if(t==4||n>4)Array.Reverse(f,p+8,4);
                Array.Reverse(f,p,2);Array.Reverse(f,p+2,2);Array.Reverse(f,p+4,4);
            }
            Array.Reverse(f,2,2);Array.Reverse(f,4,4);Array.Reverse(f,8,2);
            f[0]=f[1]=(byte)'M';
            for(int i=1024;i<f.Length;i+=2)(f[i],f[i+1])=(f[i+1],f[i]);
        }
        static int[] SampleRgb(BitmapSource frame,int x,int y)
        {
            var c=new byte[3];
            frame.CopyPixels(new Int32Rect(x,y,1,1),c,3,0);
            return new[]{(int)c[2],c[1],c[0]};
        }
        static string Measure(BitmapSource image,out string detail)
        {
            detail=$"{image.PixelWidth} × {image.PixelHeight}";
            if(image.PixelWidth!=320||image.PixelHeight!=224||image.Format!=PixelFormats.Bgr24)return "尺寸或输出格式不同";
            var left=SampleRgb(image,20,40);var right=SampleRgb(image,290,40);
            int[][] chart={SampleRgb(image,48,168),SampleRgb(image,161,168),SampleRgb(image,270,168)};
            detail+=$"，灰阶 G {left[1]}→{right[1]}，三色 "+string.Join("  ",chart.Select(c=>string.Join("/",c)));
            if(right[1]-left[1]<=70)return "灰阶差异不足";
            for(int i=0;i<3;i++)if(chart[i][i]<=chart[i][(i+1)%3]||chart[i][i]<=chart[i][(i+2)%3])return "色块排列不符";
            return "尺寸、灰阶方向与主色位置相符";
        }
        var requests=new[]{("nef","NIKON CORPORATION"),("arw","SONY"),("cr2","Canon"),("orf","OLYMPUS IMAGING CORP."),
            ("rw2","Panasonic"),("pef","PENTAX"),("srw","SAMSUNG"),("nrw","NIKON"),("dcr","Kodak")};
        BitmapSource Generic(string path){
            var info=RawPreview.Find(path);
            var frame=info.Open(info.Choices.Single(c=>c.Mode==RawPreview.Kind.Bayer));
            Images.Save(path+".cfa.png",frame);
            return frame;
        }
        var summary=new List<object>();
        foreach(var (ext,make) in requests)foreach(ushort bits in new ushort[]{12,16})
        {
            string tag=$"probe-{bits}.{ext}";
            byte[] raw=Sample(0,1,bits,make);
            string path=Path.Combine(dir,tag);
            File.WriteAllBytes(path,raw);
            string state,details;
            try{
                var pic=Images.Load(path);
                state=Measure(pic,out details);
                Images.Save(path+".png",pic);
            }catch(InvalidDataException){state="未解码";details="该通用图缺少厂商私有结构，保留源文件";}
            if(!File.ReadAllBytes(path).SequenceEqual(raw))throw new InvalidDataException("读入过程改写了测试源");
            var standard=Generic(path);
            var gs=Measure(standard,out var values);
            verify($"basic.{ext}{bits}",gs.StartsWith("尺寸、灰阶方向")&&raw.SequenceEqual(File.ReadAllBytes(path)),
                "手动选择通用色阵列，"+tag+"，"+values);
            summary.Add(new{Ext=ext,Make=make,Bits=bits,State=state,Details=details,Generic=gs,Sample=values});
        }
        File.WriteAllText(Path.Combine(dir,"results.json"),JsonSerializer.Serialize(summary));
        foreach(string layout in new[]{"RGGB","BGGR","GRBG","GBRG"})foreach(int bits in new[]{10,12,14,16}){
            var filename=Path.Combine(root,$"{layout}-{bits}-1.dng");
            var standard=Generic(filename);
            verify($"generic.{layout}.{bits}",Measure(standard,out var note).StartsWith("尺寸、灰阶方向"),"标准 "+layout+" / "+bits+" 位，"+note);
        }
        verify("intact",summary.Count==18,"18 份无 DNG 标签测试图的原始文件逐字节未变。解码观察另见 RAW 探索表，异常不计为解码通过。");
        foreach(var (ext,make,bits,big) in new[]{("nef","NIKON CORPORATION",12,false),("arw","SONY",12,false),("pef","PENTAX",16,true)})
        {
            for(ushort i=1;i<=8;i++){
                var raw=Sample(0,i,(ushort)bits,make);
                if(big)ToBigEndian(raw);
                var path=Path.Combine(dir,$"view-{i}.{ext}");
                File.WriteAllBytes(path,raw);
                var pic=Images.Load(path);
                bool valid=i>=5?pic.PixelWidth==224&&pic.PixelHeight==320:pic.PixelWidth==320&&pic.PixelHeight==224;
                if(i==1)valid&=Measure(pic,out _).StartsWith("尺寸、灰阶方向");
                verify($"classic.{ext}.{i}",valid&&File.ReadAllBytes(path).SequenceEqual(raw),
                    $"合成 TIFF 色卡，{ext.ToUpperInvariant()} 解码入口，{bits} 位，{(big?"大端":"小端")}，方向 {i}，{pic.PixelWidth} × {pic.PixelHeight}");
                Images.Save(path+".png",pic);
                Generic(path);
            }
        }
    }
}
