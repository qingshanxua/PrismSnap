using System;
using ImageMagick;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal static partial class CameraRaw
{
    static void MosaicChecks(string root,Action<string,bool,string> verify)
    {
        string[] arrangement={"RGGB","BGGR","GRBG","GBRG"};
        int failures=0;
        byte[] big=Convert.FromHexString("4D4D002A00000008000101120003000000010005000000000000");
        using(var t=new MemoryStream(big))
            verify("big",SensorOrientation(t)==ImageMagick.Orientation.LeftTop&&t.Position==0,"大端序方向 5，读取后恢复位置");
        bool guarded=true;
        foreach(var bad in new[]{big[..14],big[..7],big[..24],new byte[16],Convert.FromHexString("49492A00FFFFFFFF0001"),Convert.FromHexString("4D4D002A00000008000101120003000000010009000000000000")}){
            using var t=new MemoryStream(bad);guarded&=SensorOrientation(t)==null&&t.Position==0;
        }
        verify("guard",guarded,"截断、越界偏移、无效文件头和非法方向均保留解码器默认方向");
        void Chart(int pattern,int direction,int depth)
        {
            string key=$"{arrangement[pattern]}-{depth}-{direction}";
            string original=Path.Combine(root,key+".dng");
            var bytes=Sample(pattern,(ushort)direction,(ushort)depth);
            File.WriteAllBytes(original,bytes);
            try{
                var source=Images.Load(original);
                int w=source.PixelWidth,h=source.PixelHeight;
                Images.Save(Path.Combine(root,key+".png"),source);
                var pixels=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
                int Read(int x,int y,int c){
                    (int a,int b)=direction switch{
                        1=>(x,y),2=>(319-x,y),3=>(319-x,223-y),4=>(x,223-y),
                        5=>(y,x),6=>(223-y,x),7=>(223-y,319-x),_=>(y,319-x)
                    };
                    var data=new byte[4];pixels.CopyPixels(new System.Windows.Int32Rect(a,b,1,1),data,4,0);return data[c];
                }
                bool size=direction>=5?w==224&&h==320:w==320&&h==224;
                bool correct=size&&Read(290,40,1)-Read(20,40,1)>70&&
                    Read(48,168,2)>Read(160,168,2)&&Read(275,168,0)>Read(48,168,0)&&
                    Read(160,168,1)>Read(275,168,1);
                verify("mosaic."+key,correct&&bytes.SequenceEqual(File.ReadAllBytes(original)),
                    $"{arrangement[pattern]}，{depth} 位，方向 {direction}，输出 {w} × {h}，亮度渐变和三块颜色位置，原片字节比较");
            }catch(Exception e){
                File.AppendAllText(Path.Combine(root,"decode.txt"),key+" "+e.Message+"\n");++failures;
            }
        }
        for(int pattern=0;pattern<4;pattern++)
            foreach(int depth in new[]{10,12,14,16})Chart(pattern,1,depth);
        for(int direction=2;direction<=8;direction++)Chart(0,direction,16);
        verify("variants",failures==0,"23 个合成 RAW 文件分别解码、定位通道并另存");
    }
}
