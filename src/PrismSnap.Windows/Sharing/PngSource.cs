using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal static class PngSource
{
    // WIC's unpremultiplication can truncate half-transparent edges. Pick
    // the nearest straight channel so premultiplying it restores its source.
    internal static byte[] Straight(BitmapSource b)
    {
        var bytes=new byte[checked(b.PixelWidth*b.PixelHeight*4)];
        if(b.Format!=PixelFormats.Bgra32&&b.Format!=PixelFormats.Pbgra32)
            b=new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
        b.CopyPixels(bytes,b.PixelWidth*4,0);
        if(b.Format==PixelFormats.Pbgra32)Unpack(bytes,bytes.Length);
        return bytes;
    }
    internal static void Unpack(byte[] bytes,int length)
    {
            for(int i=0;i<length;i+=4){
                int a=bytes[i+3];
                if(a==255)continue;
                if(a==0){bytes[i]=bytes[i+1]=bytes[i+2]=0;continue;}
                for(int j=0;j<3;j++)
                    bytes[i+j]=(byte)System.Math.Min(255,(bytes[i+j]*255+(a>>1))/a);
            }
    }
    static BitmapSource StraightBitmap(BitmapSource src)
    {
        int width=src.PixelWidth,height=src.PixelHeight;
        int stride=checked(width*4);
        int batch=System.Math.Min(height,System.Math.Max(1,2_097_152/stride));
        // Bound scratch allocation when exporting a long scrolling capture.
        var bytes=new byte[stride*batch];
        var image=new WriteableBitmap(width,height,src.DpiX,src.DpiY,PixelFormats.Bgra32,null);
        for(int y=0;y<height;y+=batch){
            int rows=System.Math.Min(batch,height-y);
            var block=new System.Windows.Int32Rect(0,y,width,rows);
            src.CopyPixels(block,bytes,stride,0);
            Unpack(bytes,stride*rows);
            image.WritePixels(block,bytes,stride,0);
        }
        image.Freeze();return image;
    }

    // WIC may merge similar entries in an indexed palette when transcoding,
    // even when the selected output is lossless. Resolve the indices first.
    internal static BitmapSource Exact(BitmapSource source)
    {
        var format=source.Format;
        if(format==PixelFormats.Pbgra32)return StraightBitmap(source);
        if(format!=PixelFormats.Indexed8&&format!=PixelFormats.Indexed4&&format!=PixelFormats.Indexed2&&format!=PixelFormats.Indexed1)return source;
        var resolved=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        if(resolved.CanFreeze)resolved.Freeze();
        return resolved;
    }
}
