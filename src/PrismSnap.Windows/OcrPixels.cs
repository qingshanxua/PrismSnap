using System;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using Windows.Media.Ocr;

namespace PrismSnap;

// The original bitmap belongs to the editor. Only the OCR copy is resampled.
internal static class OcrPixels
{
    internal static bool LightInk(byte[] bgra,bool premultiplied)
    {
        int bright=0,opaque=0,clear=0;
        for(int i=0;i<bgra.Length;i+=4){
            int alpha=bgra[i+3];
            if(alpha==0)clear++;
            if(alpha<80)continue;
            opaque++;
            int luminance=bgra[i]*19+bgra[i+1]*183+bgra[i+2]*54;
            if(luminance>(premultiplied?alpha:255)*180)bright++;
        }
        return clear>bgra.Length/16&&opaque>12&&bright>.85*opaque;
    }
    internal static int Scale(int width,int height,int mode)
    {
        long total=(long)width*height;
        if(width<1||height<1||mode==1||mode==0&&(total>420000||Math.Max(width,height)>1100))return 1;
        for(int factor=3;factor>=2;factor--)
            if(total<=12000000/(factor*factor)&&Math.Max(width,height)<=OcrEngine.MaxImageDimension/factor)
                return factor;
        return 1;
    }
    internal static async Task<BitmapSource> Prepare(BitmapSource input,int mode)
    {
        int scale=Scale(input.PixelWidth,input.PixelHeight,mode);
        bool contrast=mode==3;
        if(scale==1&&(!contrast||(long)input.PixelWidth*input.PixelHeight>12000000L))return input;
        var source=Images.ForWorker(input);
        return await Task.Run(()=>{
            using var image=new MagickImage(Images.Bytes(source),MagickFormat.Png);
            bool invert=false;
            if(image.HasAlpha){
                using var before=image.GetPixels();
                invert=LightInk(before.ToByteArray(PixelMapping.BGRA)!,false);
            }
            image.BackgroundColor=invert?MagickColors.Black:MagickColors.White;
            image.Alpha(AlphaAction.Remove);image.Alpha(AlphaAction.Off);
            image.ColorType=ColorType.TrueColor;
            if(invert)image.Negate();
            if(scale>1){
                image.FilterType=FilterType.Lanczos;
                image.Resize((uint)(source.PixelWidth*scale),(uint)(source.PixelHeight*scale));
            }
            int w=(int)image.Width,h=(int)image.Height;
            using var pixels=image.GetPixels();
            var values=pixels.ToByteArray(PixelMapping.BGR)!;
            if(contrast)for(int i=0;i<values.Length;i++)values[i]=(byte)Math.Clamp((values[i]-148)*2+148,0,255);
            var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr24,null,values,checked(w*3));
            result.Freeze();return result;
        });
    }
}
