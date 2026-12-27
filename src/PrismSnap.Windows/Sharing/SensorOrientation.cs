using System;
using System.Buffers.Binary;
using System.IO;
using ImageMagick;

namespace PrismSnap;

internal static partial class CameraRaw
{
    // With the bundled decoder the mosaic pixels still have their sensor orientation.
    // Its reported transform for TIFF orientations 2, 4 and 5 differs from the IFD0 tag.
    // Only trust an unambiguous, in-bounds inline SHORT in a classic TIFF header.
    internal static ImageMagick.Orientation? SensorOrientation(Stream s)
    {
        if(!s.CanSeek)return null;
        long start=s.Position;
        try{
            if(s.Length-start<10)return null;
            Span<byte> buffer=stackalloc byte[12];
            s.ReadExactly(buffer[..8]);
            bool little=buffer[0]==0x49;
            if((!little&&buffer[0]!=0x4d)||buffer[1]!=buffer[0])return null;
            ushort U16(ReadOnlySpan<byte> a)=>little?BinaryPrimitives.ReadUInt16LittleEndian(a):BinaryPrimitives.ReadUInt16BigEndian(a);
            uint U32(ReadOnlySpan<byte> a)=>little?BinaryPrimitives.ReadUInt32LittleEndian(a):BinaryPrimitives.ReadUInt32BigEndian(a);
            if(U16(buffer[2..])!=42)return null;
            uint offset=U32(buffer[4..]);
            if(offset<8||offset>s.Length-start-2)return null;
            s.Position=start+offset;
            s.ReadExactly(buffer[..2]);
            int count=U16(buffer);
            if(count<1||count>4096||count*12L+4>s.Length-s.Position)return null;
            ImageMagick.Orientation? result=null;
            for(int i=0;i<count;i++){
                s.ReadExactly(buffer);
                if(U16(buffer)!=274)continue;
                if(result.HasValue||U16(buffer[2..])!=3||U32(buffer[4..])!=1)return null;
                result=U16(buffer[8..]) switch{
                    1=>ImageMagick.Orientation.TopLeft,2=>ImageMagick.Orientation.TopRight,
                    3=>ImageMagick.Orientation.BottomRight,4=>ImageMagick.Orientation.BottomLeft,
                    5=>ImageMagick.Orientation.LeftTop,6=>ImageMagick.Orientation.RightTop,
                    7=>ImageMagick.Orientation.RightBottom,8=>ImageMagick.Orientation.LeftBottom,
                    _=>null
                };
                if(!result.HasValue)return null;
            }
            return result;
        }catch(EndOfStreamException){return null;}
        finally{s.Position=start;}
    }
}
