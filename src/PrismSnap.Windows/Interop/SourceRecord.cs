using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace PrismSnap;

// Keep the slice of one fully parsed IEVB drawing in this editing session.
// No original PNG, file name, EXIF, side data, or unrelated drawing is stored.
// The stream format, variable-length fields, picture references, point counts
// and all coordinates have already been checked by CaptureShape.Read.
internal sealed partial class SourceRecord
{
    readonly byte[] fields;
    readonly int detail,points;
    internal int Length=>fields.Length;
    internal byte Kind=>fields[20];
    internal ReadOnlySpan<byte> Bytes=>fields;
    internal SourceRecord(ReadOnlySpan<byte> data,int body,int count)
    {
        fields=data.ToArray();
        detail=body;points=count;
        if(body<166||body>fields.Length||points<0||
           (Kind==5&&body+4>fields.Length)||(Kind is 8 or 9&&PointStart+8L*points>fields.Length))
            throw CaptureFile.Bad("原始对象记录不完整");
    }
    int PointStart=>detail+(Kind==8?4:0);
    int Integer(int at)=>BinaryPrimitives.ReadInt32LittleEndian(fields.AsSpan(at));
    static bool Fits(double x)=>Math.Abs(x)<=1_000_000&&x==Math.Truncate(x);
    bool Bounds(int at,Vector delta)=>Fits(Integer(at)+delta.X)&&Fits(Integer(at+4)+delta.Y);

    // Only reassign the object's number, its image-table slot, and translated
    // coordinates. Do not copy old layout data after an appearance change.
    internal bool Matches(List<Point>? path,Vector delta)
    {
        if((path?.Count??0)!=points||!Bounds(4,delta)||!Bounds(12,delta))return false;
        for(int j=0;j<points;j++){
            int at=PointStart+8*j;
            if(!Bounds(at,delta)||path![j].X!=Integer(at)+delta.X||path[j].Y!=Integer(at+4)+delta.Y)return false;
        }
        return true;
    }

    internal void Emit(BinaryWriter output,int sequence,int picture,Vector delta,SourceChanges? changes)
    {
        if((Kind==5)!=(picture>=0))throw CaptureFile.Bad("图片对象未关联");
        var data=(byte[])fields.Clone();
        void Set(int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at),value);
        void Translate(int at){
            if(!Bounds(at,delta))throw CaptureFile.Bad("标注坐标越界");
            Set(at,Integer(at)+(int)delta.X);
            Set(at+4,Integer(at+4)+(int)delta.Y);
        }
        Set(0,sequence);
        if(Kind==5)Set(detail,picture);
        if(delta.X!=0||delta.Y!=0){
            Translate(4);Translate(12);
            for(int i=0;i<points;i++)Translate(PointStart+8*i);
        }
        if(changes!=null)Apply(data,changes);
        output.Write(data);
    }
}

public partial class Artboard
{
    // The record is never serialized into our project, clipboard, or edit packet.
    // With-expressions in Undo and Redo preserve the association. The snapshot
    // contains neither a duplicate path nor an extra reference to a replaced image.
    sealed partial class ImportedObject
    {
        readonly Mark before;
        readonly WeakReference<BitmapSource>? picture;
        internal SourceRecord Record {get;}
        internal long Footprint=>Record.Length+680L+2L*before.Text.Length;
        internal ImportedObject(Mark mark,SourceRecord record){
            before=mark with{Origin=null,Picture=null,Path=null};
            if(mark.Picture!=null)picture=new(mark.Picture);
            Record=record;
        }
        internal bool TryOffset(Mark now,out Vector delta,out SourceChanges? changes)
        {
            changes=null;
            delta=now.A-before.A;
            if(now.B-before.B!=delta)return false;
            if(picture==null?now.Picture!=null:!picture.TryGetTarget(out var original)||!ReferenceEquals(now.Picture,original))
                return false;
            var signature=now with{A=before.A,B=before.B,Origin=null,Picture=null,Path=null};
            return Record.Matches(now.Path,delta)&&(before==signature||TryChanges(signature,out changes));
        }
    }
    static bool Reusable(Mark m)=>m.Origin!=null&&m.Origin.TryOffset(m,out _,out _);
    internal int OriginalObjectCount=>marks.Count(m=>m.Origin!=null);
    internal int ReusableObjectCount=>marks.Count(Reusable);
    internal int AdjustedObjectCount=>marks.Count(m=>m.Origin!=null&&m.Origin.TryOffset(m,out _,out var changes)&&changes!=null);
    internal int RebuiltSubstitutions=>marks.Count(m=>!Reusable(m)&&VectorKind(m)==0);
}
