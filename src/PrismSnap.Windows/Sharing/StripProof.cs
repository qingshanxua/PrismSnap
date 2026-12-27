using System;
using System.IO;
using System.Linq;
using System.Threading;
namespace PrismSnap;
internal static partial class CameraRaw
{
    // An odd width keeps each row's packed 10/12/14-bit tail independent.
    // Strip order on disk is reversed and each strip has 13 bytes of padding.
    static void StripChecks(string root,Action<string,bool,string> verify)
    {
        const int w=61,h=37,nRows=7,count=(h+nRows-1)/nRows;
        string dir=Directory.CreateDirectory(Path.Combine(root,"strips")).FullName;
        foreach(int bits in new[]{8,10,12,14,16}){
            int stride=(w*bits+7)/8,high=(1<<bits)-1;
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            void Tag(ushort id,uint value,ushort type=4,uint n=1){
                writer.Write(id);writer.Write(type);writer.Write(n);writer.Write(value);
            }
            writer.Write((ushort)0x4949);writer.Write((ushort)42);writer.Write(8u);
            writer.Write((ushort)15);
            Tag(256,w);Tag(257,h);Tag(258,(uint)bits,3);Tag(259,1,3);Tag(262,32803,3);
            Tag(273,264,4,count);Tag(274,7,3);Tag(277,1,3);
            Tag(278,nRows);Tag(279,300,4,count);Tag(284,1,3);
            Tag(33421,0x20002,3,2);Tag(33422,0x01000201,1,4);
            Tag(50714,(uint)(high/12),3);Tag(50717,(uint)(high*9/10));
            writer.Write(0u);
            for(int strip=0;strip<count;strip++){
                int start=400+(count-1-strip)*(nRows*stride+13);
                int lines=Math.Min(nRows,h-strip*nRows);
                stream.Position=264+4*strip;writer.Write(start);
                stream.Position=300+4*strip;writer.Write(lines*stride);
                stream.Position=start;
                for(int dy=0;dy<lines;dy++){
                    int y=nRows*strip+dy;
                    var line=new byte[stride];
                    int used=0;
                    for(int x=0;x<w;x++){
                        int sample=(x*271+y*191+x*y*709+33)&high;
                        if(bits==16){
                            line[x*2]=(byte)sample;
                            line[x*2+1]=(byte)(sample>>8);
                        }else for(int bit=bits-1;bit>=0;bit--,used++)
                            line[used/8]|=(byte)(((sample>>bit)&1)<<(7-(used%8)));
                    }
                    writer.Write(line);
                }
                writer.Write(Enumerable.Repeat((byte)0xB3,13).ToArray());
            }
            string path=Path.Combine(dir,$"strips-{bits}.dng");
            var exact=stream.ToArray();
            File.WriteAllBytes(path,exact);
            var source=RawPreview.Find(path);
            var option=source.Choices.Single(c=>c.Mode==RawPreview.Kind.Bayer);
            var result=source.Open(option);
            verify($"strips.{bits}",result.PixelWidth==h&&result.PixelHeight==w&&File.ReadAllBytes(path).SequenceEqual(exact),
                $"未压缩色阵列，{bits} 位，61 × 37，6 个逆序条带，方向 7，自定义黑白电平，奇数行宽");
            Images.Save(path+".cfa.png",result);
            if(bits!=12)continue;
            bool cancelled=false;
            try{source.Open(option,new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
            verify("strips.cancel",cancelled,"通用色阵列可取消，不继续解码");
            bool OnlyCamera(byte[] file){
                string bad=Path.Combine(dir,"skipped.dng");
                File.WriteAllBytes(bad,file);
                return RawPreview.Find(bad).Choices.Count==1;
            }
            byte[] Modify(int at,int v){
                byte[] file=(byte[])exact.Clone();
                BitConverter.GetBytes(v).CopyTo(file,at);
                return file;
            }
            verify("strips.range",OnlyCamera(Modify(264,exact.Length-10))&&OnlyCamera(Modify(300,stride*nRows+1))&&
                OnlyCamera(Modify(18+12*8,0))&&OnlyCamera(Modify(18+12*14,0)),"条带越界、字节数不匹配、行数为零和白电平无效时均不列为可用预览");
            verify("strips.skip",OnlyCamera(Modify(18+12*3,7))&&OnlyCamera(Modify(18+12*12,0x01010101))&&
                OnlyCamera(Modify(18,int.MaxValue))&&OnlyCamera(Modify(18+12*11,0x30003)),"压缩、无效色阵列、过大宽度和错误阵列尺寸时不列出通用预览");
        }
    }
}
