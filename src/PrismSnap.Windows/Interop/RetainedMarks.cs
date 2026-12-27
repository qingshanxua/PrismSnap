using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PrismSnap;
public partial class Artboard
{
    internal bool RestoredEdits{get;private set;}
    internal bool IgnoredEdits{get;private set;}
    const int JsonLimit=12*1024*1024;
    static InvalidDataException EditLimit()=>CaptureFile.Bad("编辑信息过大，请关闭保留编辑信息或保存棱镜工程。");

    // No file names, device data, undo history or external references.
    // Native image objects reuse the ordinary PNG. An image that has been
    // transformed into an appearance layer needs its original as well.
    private byte[] RetainMarks()
    {
        foreach(var mark in marks){
            ValidateMark(mark);
            if(!AllowedObject(mark))throw CaptureFile.Bad("标注样式不正确");
        }
        using var output=new MemoryStream();
        using(var compressed=new ZLibStream(output,CompressionLevel.Optimal,true))
        using(var writer=new BinaryWriter(compressed,Encoding.UTF8,true)){
            var json=JsonSerializer.SerializeToUtf8Bytes(marks);
            if(json.Length>JsonLimit)throw EditLimit();
            writer.Write(json.Length);writer.Write(json);
            var extra=marks.Select((m,i)=>(m,i)).Where(t=>t.m.Kind=="image"&&VectorKind(t.m)==0).ToArray();
            writer.Write(extra.Length);
            long space=EditableBlock.Limit-8-json.Length;
            long pixels=24_000_000;
            foreach(var (m,i) in extra){
                var src=m.Picture??throw CaptureFile.Bad("图像对象缺少原始图层");
                if((pixels-=(long)src.PixelWidth*src.PixelHeight)<0)throw EditLimit();
                var bytes=Images.Bytes(src);
                if((space-=4+bytes.Length)<0)throw EditLimit();
                writer.Write(i);writer.Write(bytes);
            }
        }
        if(output.Length>EditableBlock.Limit)throw EditLimit();
        return output.ToArray();
    }

    static bool AllowedObject(Mark m)
    {
        if(m.Kind is not ("arrow" or "elbow" or "wave" or "bracket" or "line" or "pen" or "rect" or
            "ellipse" or "marker" or "highlight" or "magnify" or "text" or "boxtext" or "ovaltext" or
            "step" or "emoji" or "curved" or "callout" or "pointer" or "image" or "polyline" or "polygon"))return false;
        if(m.Kind is "pen" or "marker" or "polyline" or "polygon"&&m.Path is not {Count:>0})return false;
        if(m.Kind=="curved"&&m.Text.Length>16384)return false;
        if(m.Kind=="wave"&&(m.A-m.B).Length>250000)return false;
        return m.Style.Dash is >=0 and <=4&&m.Style.Ends is >=0 and <=2&&m.Style.Head is >=0 and <=4&&
            m.Style.Badge is >=0 and <=4&&m.Style.Cursor is >=0 and <=20&&m.Style.Click is >=0 and <=2&&
            m.Style.Align is >=0 and <=3&&m.Font.Length>0;
    }

    static List<Mark>? RecoverMarks(byte[]? packed,IReadOnlyList<CaptureShape> native)
    {
        if(packed==null||packed.Length>EditableBlock.Limit||native.Count==0)return null;
        try{
            using var input=new MemoryStream(packed,false);
            using var zip=new ZLibStream(input,CompressionMode.Decompress);
            using var raw=new MemoryStream();
            var buffer=new byte[32768];int n;
            while((n=zip.Read(buffer,0,buffer.Length))>0){
                if(raw.Length+n>EditableBlock.Limit)return null;
                raw.Write(buffer,0,n);
            }
            raw.Position=0;
            using var r=new BinaryReader(raw);
            int length=r.ReadInt32();
            if(length<2||length>JsonLimit||length>raw.Length-8)return null;
            var list=JsonSerializer.Deserialize<List<Mark>>(r.ReadBytes(length));
            if(list==null||list.Count!=native.Count)return null;
            int extras=r.ReadInt32();
            if(extras<0||extras>list.Count)return null;
            long pixels=24_000_000;
            for(int i=0;i<list.Count;i++){
                Mark m=list[i];var layer=native[i];
                ValidateMark(m);
                if(!AllowedObject(m))return null;
                int expected=VectorKindBeforeImage(m);
                if(layer.Kind==10&&expected==0&&m.Kind is "text" or "boxtext"&&m.Runs is {Length:>0}&&m.Text==layer.Text)continue;
                if(layer.Kind!=(expected==0?5:expected))return null;
                if(m.Kind!="image")continue;
                m.Picture=layer.Picture;
                if(m.Picture==null)return null;
                if(VectorKind(m)==0){
                    if(--extras<0||r.ReadInt32()!=i)return null;
                    m.Picture=CaptureFile.Png(r,ref pixels);
                }
            }
            return extras==0&&raw.Position==raw.Length?list:null;
        }catch(Exception e)when(e is IOException or InvalidDataException or JsonException or OverflowException or
              NotSupportedException or ArgumentException or FormatException or System.Runtime.InteropServices.COMException){return null;}
    }
    static int VectorKindBeforeImage(Mark m)=>m.Kind=="image"?5:VectorKind(m);
}
