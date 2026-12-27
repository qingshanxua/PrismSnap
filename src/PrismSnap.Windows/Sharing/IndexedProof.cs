using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal sealed partial class App
{
    internal static void IndexedProof(string root)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"palette")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"palette.tsv")){AutoFlush=true};
        void Assert(string id,bool ok,string note){
            log.WriteLine($"palette.{id}\t{(ok?"PASS":"FAIL")}\t{note}");if(!ok)throw new InvalidDataException(id+" "+note);
        }
        foreach(int n in new[]{2,4,16,256}){
            const int w=263,h=23;
            PixelFormat format=n switch{2=>PixelFormats.Indexed1,4=>PixelFormats.Indexed2,16=>PixelFormats.Indexed4,_=>PixelFormats.Indexed8};
            int bits=format.BitsPerPixel;
            var palette=Enumerable.Range(0,n).Select(i=>Color.FromArgb((byte)(i==3?0:i==6?127:255),(byte)i,(byte)((i*97)%256),(byte)(255-i))).ToArray();
            palette[0]=Colors.White;palette[1]=Color.FromRgb(248,248,248);
            int stride=(w*bits+7)/8;
            byte[] indexed=new byte[stride*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int i=(x+y*5)%n;
                indexed[y*stride+x*bits/8]|=(byte)(i<<(8-bits-(x*bits%8)));
            }
            var bitmap=BitmapSource.Create(w,h,144,144,format,new BitmapPalette(palette),indexed,stride);
            bitmap.Freeze();
            var prefix=Path.Combine(dir,"colors"+n);
            Images.Save(prefix+".png",bitmap);
            var reread=Images.Load(prefix+".png");
            Assert(n+".png",DialogProof.Same(bitmap,reread)&&Math.Abs(reread.DpiX-144)<.1,$"{bits} 位索引，白与浅灰、行尾对齐、透明度和 144 DPI");
            var editor=new Artboard(bitmap);editor.SaveProject(prefix+".prism");
            var restored=Artboard.LoadProject(prefix+".prism");
            Assert(n+".project",DialogProof.Same(bitmap,restored.Render()),$"{n} 色工程读回与原始 BGRA 预乘值一致");
            editor.Exchange().Save(prefix+".fsc");
            Assert(n+".exchange",DialogProof.Same(bitmap,CaptureFile.Open(prefix+".fsc").Background),$"{n} 色兼容副本底图保持");
            using var buf=new MemoryStream(Send.Png(bitmap));
            Assert(n+".office",DialogProof.Same(bitmap,Images.Decode(buf)),$"{n} 色办公附件的编码保留浅灰色阶");
        }
    }
}
