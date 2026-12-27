using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace PrismSnap;

// Optional PrismSnap data, independent extension chunk. psMK is an ancillary,
// private, unsafe-to-copy PNG chunk. It precedes IEND. The packet binds to
// the entire ordinary file, including the original offset in the footer.
// https://www.w3.org/TR/png-3/#5Chunk-naming-conventions
internal static class EditableBlock
{
    public const int Limit=24*1024*1024;
    internal const uint Tag=0x70734d4b;
    const int Header=36;
    static readonly uint[] crcTable=BuildCrcTable();
    static uint[] BuildCrcTable()
    {
        var values=new uint[256];
        for(uint i=0;i<256;i++){
            uint x=i;
            for(int j=0;j<8;j++)x=(x&1)!=0?(x>>1)^0xedb88320u:x>>1;
            values[i]=x;
        }
        return values;
    }
    internal static uint Crc(ReadOnlySpan<byte> body)
    {
        uint x=uint.MaxValue;
        foreach(var item in body)x=(x>>8)^crcTable[(x^item)&255];
        return ~x;
    }
    internal static byte[] Add(byte[] ordinary,int offset,byte[] zip)
    {
        int count=checked(zip.Length+Header);
        if(zip.Length>Limit||offset<45||offset>ordinary.Length-12||ordinary.Length+count+12>CaptureFile.MaxData)
            throw CaptureFile.Bad("编辑信息过大，请关闭保留编辑信息或保存棱镜工程。");
        var output=new byte[ordinary.Length+count+12];
        var packet=output.AsSpan(offset-12,count+12);
        BinaryPrimitives.WriteInt32BigEndian(packet,count);
        BinaryPrimitives.WriteUInt32BigEndian(packet[4..],Tag);
        "PSE1"u8.CopyTo(packet[8..]);
        SHA256.HashData(ordinary,packet[12..44]);
        zip.CopyTo(packet[44..]);
        BinaryPrimitives.WriteUInt32BigEndian(packet[^4..],Crc(packet[4..^4]));
        ordinary.AsSpan(0,offset-12).CopyTo(output);
        ordinary.AsSpan(offset-12).CopyTo(output.AsSpan(offset-12+packet.Length));
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(output.Length-12),offset+packet.Length);
        return output;
    }
    internal sealed class Reader
    {
        internal int Location=-1,Length;
        byte[]? zip,expected;
        internal bool Seen=>Location>=0;
        internal void Found(int start,int count)
        {
            if(Seen){Length=-1;return;}
            Location=start;Length=count;
        }
        // Restore the ordinary PNG before calling the operating system's decoder.
        // Even a changed or unsupported private block must not obscure a good base.
        internal int Strip(byte[] source)
        {
            if(!Seen||Length<=0||Location<33||Location+Length+12!=source.Length)return source.Length;
            var data=source.AsSpan(Location,Length);
            if(Length>Header+12&&Length<=Limit+Header+12&&data[8..12].SequenceEqual("PSE1"u8)&&
               BinaryPrimitives.ReadUInt32BigEndian(data[^4..])==Crc(data[4..^4])){
                expected=data[12..44].ToArray();zip=data[44..^4].ToArray();
            }
            source.AsSpan(source.Length-12,12).CopyTo(source.AsSpan(Location));
            return source.Length-Length;
        }
        internal byte[]? Read(Stream file,int offset)
        {
            if(expected==null||zip==null||offset!=Location+Length+12)return null;
            long end=file.Position;
            try{
                using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer=new byte[65536];
                void Append(int start,long limit){
                    file.Position=start;
                    while(file.Position<limit){
                        int n=(int)Math.Min(buffer.Length,limit-file.Position);
                        file.ReadExactly(buffer,0,n);sha.AppendData(buffer,0,n);
                    }
                }
                Append(0,Location);
                Append(Location+Length,file.Length-12);
                BinaryPrimitives.WriteInt32LittleEndian(buffer,offset-Length);
                sha.AppendData(buffer,0,4);
                Append(checked((int)(file.Length-8)),file.Length);
                return sha.GetHashAndReset().AsSpan().SequenceEqual(expected)?zip:null;
            }finally{file.Position=end;}
        }
    }
}
