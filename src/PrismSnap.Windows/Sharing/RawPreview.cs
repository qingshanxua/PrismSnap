using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace PrismSnap;

// Optional imports only. A simple CFA rendering has no model-specific color
// calibration and is never silently substituted for a camera profile.
internal sealed class RawPreview
{
    internal enum Kind { Camera, Jpeg, Bayer }
    internal sealed record Choice(Kind Mode,int Index=0,int Width=0,int Height=0);
    sealed record JpegEntry(long Offset,int Length,int Width,int Height,int Orientation);
    sealed record ArrayEntry(int W,int H,int Bits,int Orientation,int Rows,uint[] Starts,uint[] Lengths,
        byte[] Channels,int Black,int White);
    readonly List<JpegEntry> pictures=new();
    readonly List<ArrayEntry> arrays=new();
    readonly string filename;
    long length;
    DateTime modified;
    bool little;
    const long MaxPixels=60000000;
    internal IReadOnlyList<Choice> Choices { get; private set; }=Array.Empty<Choice>();
    RawPreview(string path){filename=path;}
    internal static RawPreview Find(string path)
    {
        if(!Images.CameraSource(path))throw new InvalidDataException("未识别相机文件扩展名。");
        var result=new RawPreview(path);
        using var raw=File.OpenRead(path);
        if(raw.Length>1024L*1024*1024||raw.Length<32)throw new InvalidDataException("请检查原片大小和文件完整性。");
        result.length=raw.Length;
        result.modified=File.GetLastWriteTimeUtc(raw.SafeFileHandle);
        result.Scan(raw);
        var list=new List<Choice>{new(Kind.Camera)};
        list.AddRange(result.pictures.Select((p,i)=>new Choice(Kind.Jpeg,i,p.Width,p.Height)).OrderByDescending(x=>(long)x.Width*x.Height));
        list.AddRange(result.arrays.Select((p,i)=>new Choice(Kind.Bayer,i,p.W,p.H)).OrderByDescending(x=>(long)x.Width*x.Height));
        result.Choices=list;
        return result;
    }
    int U16(ReadOnlySpan<byte> p)=>little?BinaryPrimitives.ReadUInt16LittleEndian(p):BinaryPrimitives.ReadUInt16BigEndian(p);
    uint U32(ReadOnlySpan<byte> p)=>little?BinaryPrimitives.ReadUInt32LittleEndian(p):BinaryPrimitives.ReadUInt32BigEndian(p);

    // Classic TIFF directory structure, only bounded numeric values. Follow
    // the image chain and explicit SubIFDs, never external references.
    void Scan(Stream f)
    {
        byte[]? Read(long at,int n){
            if(at<0||n<1||at>f.Length-n)return null;
            f.Position=at;var b=new byte[n];f.ReadExactly(b);return b;
        }
        var head=Read(0,8)!;little=head[0]==73;
        if((!little&&head[0]!=77)||head[0]!=head[1]||U16(head.AsSpan(2))!=42)return;
        var pending=new Queue<(uint offset,int direction)>();
        void Queue(uint address,int direction){
            if(address>=8&&address<f.Length-2&&pending.Count<64)pending.Enqueue((address,direction));
        }
        Queue(U32(head.AsSpan(4)),1);
        var visited=new HashSet<uint>();
        long jpegBudget=128L<<20;
        while(visited.Count<40&&pending.TryDequeue(out var at))
        {
            if(!visited.Add(at.offset))continue;
            int count=U16(Read(at.offset,2)!);
            if(count is <1 or >2048)continue;
            var entries=Read(at.offset+2L,count*12+4);if(entries==null)continue;
            var loc=new Dictionary<int,int>();
            for(int j=0;j<count;j++){
                int tag=U16(entries.AsSpan(j*12));
                if(!loc.TryAdd(tag,j*12))loc[tag]=-1;
            }
            uint[] Values(int tag,int limit=1)
            {
                if(!loc.TryGetValue(tag,out int p)||p<0)return Array.Empty<uint>();
                int type=U16(entries.AsSpan(p+2));
                int unit=type switch{1=>1,3=>2,4 or 13=>4,_=>0};
                uint amount=U32(entries.AsSpan(p+4));
                if(unit==0||amount<1||amount>limit)return Array.Empty<uint>();
                int bytes=(int)amount*unit;
                var b=bytes<=4?entries.AsSpan(p+8,bytes).ToArray():Read(U32(entries.AsSpan(p+8)),bytes);
                if(b==null)return Array.Empty<uint>();
                var a=new uint[amount];
                for(int i=0;i<a.Length;i++){
                    var field=b.AsSpan(i*unit);
                    a[i]=unit==1?field[0]:unit==2?(uint)U16(field):U32(field);
                }
                return a;
            }
            int One(int id,int fallback=0){
                var values=Values(id);
                return values.Length==1&&values[0]<=int.MaxValue?(int)values[0]:fallback;
            }
            int angle=One(274,at.direction);if(angle is <1 or >8)angle=at.direction;
            Queue(U32(entries.AsSpan(count*12)),angle);
            foreach(uint addr in Values(330,48))Queue(addr,angle);
            int compression=One(259,1),photo=One(262);
            int pos=One(513),length=One(514);
            if(pos==0&&compression is 6 or 7&&photo!=32803){pos=One(273);length=One(279);}
            if(pos>=8&&length>=64&&length<=48*1024*1024&&length<=jpegBudget&&pos<=f.Length-length&&
                !pictures.Any(p=>p.Offset==pos)&&pictures.Count<12&&Read(pos,3) is [255,216,255]){
                jpegBudget-=length;
                try{
                    using var file=new MemoryStream(Read(pos,length)!,false);
                    var info=new MagickImageInfo(file);
                    if(info.Format==MagickFormat.Jpeg&&info.Width>0&&info.Height>0&&(long)info.Width*info.Height<=MaxPixels)
                        pictures.Add(new(pos,length,(int)info.Width,(int)info.Height,angle));
                }
                catch(MagickException){/* A bad preview is independent of the camera data. */}
            }
            if(photo!=32803||compression!=1||One(277,1)!=1||One(284,1)!=1||One(266,1)!=1||One(339,1)!=1)continue;
            int w=One(256),h=One(257),bits=One(258);
            if(w is <2 or >32766||h is <2 or >32766||(long)w*h>MaxPixels||bits is not (8 or 10 or 12 or 14 or 16))continue;
            var layout=Values(33421,2);var colors=Values(33422,4);
            if(layout is not [2,2]||colors is not ([0,1,1,2] or [2,1,1,0] or [1,0,2,1] or [1,2,0,1]))continue;
            var strips=Values(273,4096);var sizes=Values(279,4096);
            int rows=Math.Min(One(278,h),h);int rowBytes=(w*bits+7)/8;
            if(rows<=0||strips.Length!=(h+rows-1)/rows||sizes.Length!=strips.Length)continue;
            if(strips.Where((start,i)=>start<8||sizes[i]!=Math.Min(rows,h-i*rows)*rowBytes||start>f.Length-sizes[i]).Any())continue;
            int low=One(50714),high=One(50717,(1<<bits)-1);
            if(low<0||high<=low||high>(1<<bits)-1)continue;
            arrays.Add(new(w,h,bits,angle,rows,strips,sizes,colors.Select(c=>(byte)c).ToArray(),low,high));
        }
    }
    internal BitmapSource Open(Choice choice,CancellationToken stop=default)
    {
        if(!Choices.Contains(choice))throw new ArgumentOutOfRangeException(nameof(choice));
        stop.ThrowIfCancellationRequested();
        using var f=File.OpenRead(filename);
        if(f.Length!=length||File.GetLastWriteTimeUtc(f.SafeFileHandle)!=modified)
            throw new InvalidDataException("预览图已改变，请重新打开文件。");
        if(choice.Mode==Kind.Camera)return CameraRaw.Read(filename);
        if(choice.Mode==Kind.Jpeg){
            var p=pictures[choice.Index];
            byte[] data=new byte[p.Length];f.Position=p.Offset;f.ReadExactly(data);
            using var stream=new MemoryStream(data,false);
            var header=new MagickImageInfo(stream);
            if(header.Width!=p.Width||header.Height!=p.Height||header.Format!=MagickFormat.Jpeg)throw new InvalidDataException("预览图已改变，请重新打开文件。");
            using var image=new MagickImage(data,MagickFormat.Jpeg);
            if(image.Orientation==ImageMagick.Orientation.Undefined)image.Orientation=(ImageMagick.Orientation)p.Orientation;
            return CameraRaw.ToDisplay(image);
        }
        return ReadArray(f,arrays[choice.Index],stop);
    }
    BitmapSource ReadArray(Stream file,ArrayEntry spec,CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        int w=spec.W,h=spec.H,bits=spec.Bits;
        int rw=spec.Orientation>=5?h:w,rh=spec.Orientation>=5?w:h;
        var pixels=new byte[checked(w*h*3)];
        var table=new byte[1<<bits];
        for(int i=0;i<table.Length;i++){
            double x=Math.Clamp((i-spec.Black)/(double)(spec.White-spec.Black),0,1);
            table[i]=(byte)Math.Round(255*(x<=.0031308?x*12.92:1.055*Math.Pow(x,1/2.4)-.055));
        }
        // Three rows suffice for this bilinear preview. Do not allocate a second
        // full-resolution buffer of sensor samples.
        ushort[][] cache={new ushort[w],new ushort[w],new ushort[w]};
        var row=new byte[(w*bits+7)/8];
        void ReadRow(int y)
        {
            if(y>=h)return;
            int strip=y/spec.Rows;
            file.Position=spec.Starts[strip]+(long)(y%spec.Rows)*row.Length;
            file.ReadExactly(row);var target=cache[y%3];
            if(bits==16){
                for(int x=0;x<w;x++)target[x]=(ushort)U16(row.AsSpan(x*2));
                return;
            }
            int left=0,offset=0;uint value=0;
            for(int x=0;x<w;x++){
                while(left<bits){value=(value<<8)|row[offset++];left+=8;}
                left-=bits;
                target[x]=(ushort)(value>>left);
                value&=(1u<<left)-1;
            }
        }
        ReadRow(0);
        Span<int> rgb=stackalloc int[3],count=stackalloc int[3];
        for(int y=0;y<h;y++){
            stop.ThrowIfCancellationRequested();
            ReadRow(y+1);
            for(int x=0;x<w;x++){
                rgb.Clear();count.Clear();
                for(int j=Math.Max(0,y-1);j<=Math.Min(h-1,y+1);j++){
                    var line=cache[j%3];
                    int colorBase=(j&1)*2;
                    for(int i=Math.Max(0,x-1);i<=Math.Min(w-1,x+1);i++){
                        int c=spec.Channels[colorBase+(i&1)];
                        rgb[c]+=line[i];count[c]++;
                    }
                }
                int own=spec.Channels[2*(y&1)+(x&1)];
                rgb[own]=cache[y%3][x];count[own]=1;
                (int dx,int dy)=spec.Orientation switch{
                    2=>(w-1-x,y),3=>(w-1-x,h-1-y),4=>(x,h-1-y),
                    5=>(y,x),6=>(h-1-y,x),7=>(h-1-y,w-1-x),8=>(y,w-1-x),_=>(x,y)
                };
                int k=3*(dy*rw+dx);
                for(int c=0;c<3;c++)pixels[k+2-c]=table[(rgb[c]+count[c]/2)/count[c]];
            }
        }
        var bitmap=BitmapSource.Create(rw,rh,96,96,PixelFormats.Bgr24,null,pixels,3*rw);
        bitmap.Freeze();return bitmap;
    }
}
