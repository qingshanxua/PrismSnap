using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace PrismSnap;

internal record OcrLabel(int Start,int FlatStart,string Text,Rect Bounds)
{
    internal int At(bool joined)=>joined?FlatStart:Start;
}
internal sealed record OcrReading(string Text,string Joined,OcrLabel[] Words,int Tiles,string Language)
{
    internal static readonly OcrReading Empty=new("","",Array.Empty<OcrLabel>(),0,"");
    internal bool Matches(string content)=>content==Text||content==Joined;
    internal IEnumerable<OcrLabel> Locate(string content,int start,int count)
    {
        if(!Matches(content)||count<=0)yield break;
        bool flat=content==Joined;
        foreach(var word in Words){
            int pos=word.At(flat);
            if(pos>=start+count)yield break;
            if(pos+word.Text.Length>start)yield return word;
        }
    }
    internal OcrLabel? Hit(Point p,double margin)
    {
        OcrLabel? best=null;
        double nearest=margin*margin;
        foreach(var item in Words){
            Rect b=item.Bounds;
            double x=p.X-Math.Clamp(p.X,b.Left,b.Right),y=p.Y-Math.Clamp(p.Y,b.Top,b.Bottom);
            if(x*x+y*y>nearest)continue;
            best=item;nearest=x*x+y*y;
            if(nearest==0)break;
        }
        return best;
    }
}

internal static partial class TextLens
{
    // Tiles own their centers only. Context on every side lets the recognizer finish
    // words straddling a join. A tile never allocates a full-width copy of a long page.
    internal readonly record struct Tile(Int32Rect Pixels,Rect Own,int Row,int Column);
    internal static List<Tile> Tiles(int w,int h)
    {
        int max=Math.Min((int)OcrEngine.MaxImageDimension,2688);
        int pad=Math.Min(192,max/6),core=max-pad*2;
        int nx=w<=max?1:(w+core-1)/core,ny=h<=max?1:(h+core-1)/core;
        var cells=new List<Tile>();
        for(int r=0;r<ny;r++)for(int c=0;c<nx;c++){
            int x=(int)((long)c*w/nx),y=(int)((long)r*h/ny),right=(int)((long)(c+1)*w/nx),bottom=(int)((long)(r+1)*h/ny);
            int l=Math.Max(0,x-pad),t=Math.Max(0,y-pad);
            cells.Add(new(new Int32Rect(l,t,Math.Min(w,right+pad)-l,Math.Min(h,bottom+pad)-t),
                new Rect(x,y,right-x,bottom-y),r,c));
        }
        return cells;
    }
    static byte[] PixelsForReading(BitmapSource source,Int32Rect region)
    {
        var part=new CroppedBitmap(source,region);
        var bgra=new FormatConvertedBitmap(part,PixelFormats.Pbgra32,null,0);
        byte[] result=new byte[checked(region.Width*region.Height*4)];
        bgra.CopyPixels(result,region.Width*4,0);
        // White lettering copied from a dark application can have a fully transparent
        // background. In that case use its luminance against black and invert for OCR.
        if(OcrPixels.LightInk(result,true)){
            for(int k=0;k<result.Length;k+=4){
                result[k]=(byte)(255-result[k]);result[k+1]=(byte)(255-result[k+1]);
                result[k+2]=(byte)(255-result[k+2]);result[k+3]=255;
            }
            return result;
        }
        for(int i=0;i<result.Length;i+=4){
            int white=255-result[i+3];
            if(white==0)continue;
            for(int k=0;k<3;k++)result[i+k]=(byte)Math.Min(255,result[i+k]+white);
            result[i+3]=255;
        }
        return result;
    }
    // BoundingRect uses the de-rotated image. Return to source coordinates using TextAngle.
    // https://learn.microsoft.com/uwp/api/windows.media.ocr.ocrresult.textangle
    internal static Rect Original(Rect rectangle,double angle,Int32Rect crop,double scale)
    {
        if(angle!=0){
            var m=Matrix.Identity;
            m.RotateAt(angle,crop.Width/2d,crop.Height/2d);
            rectangle=Rect.Transform(rectangle,m);
        }
        rectangle.Offset(crop.X,crop.Y);rectangle.Scale(1/scale,1/scale);
        return rectangle;
    }
    readonly record struct Word(string Text,Rect Box);
    sealed record Line(int Row,int Column,string Label,Word[] Words,Rect Box);
    static string Tight(string value)=>Regex.Replace(value,@"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])","").Trim();
    static void Include(List<Line> lines,Tile tile,OcrResult reading)
    {
        var rect=tile.Own;
        foreach(var line in reading.Lines){
            var words=line.Words.Select(w=>{
                var r=w.BoundingRect;
                return new Word(w.Text,Original(new(r.X,r.Y,r.Width,r.Height),reading.TextAngle??0,tile.Pixels,1));
            }).Where(w=>w.Text.Length>0&&!w.Box.IsEmpty).ToArray();
            if(words.Length==0)continue;
            var whole=words.Select(w=>w.Box).Aggregate(Rect.Union);
            var middle=whole.Top+whole.Height/2;
            // OCR baseline estimates differ by a few pixels across tiles. Accept a small
            // overlap at the ownership boundary and deduplicate using actual ink bounds.
            if(middle<rect.Top-8||middle>=rect.Bottom+8)continue;
            var owned=words.Where(w=>w.Box.Left+w.Box.Width/2>=rect.Left-8&&w.Box.Left+w.Box.Width/2<rect.Right+8).ToArray();
            if(owned.Length==0)continue;
            var box=owned.Select(w=>w.Box).Aggregate(Rect.Union);
            string value=Tight(owned.Length==words.Length?line.Text:string.Join(" ",owned.Select(w=>w.Text)));
            if(value.Length>0)lines.Add(new(tile.Row,tile.Column,value,owned,box));
        }
    }
    static IEnumerable<Line> ReadingOrder(List<Line> lines,bool multiColumn,bool multiTile)
    {
        if(!multiTile)return lines;
        static bool Duplicate(Word a,Word b)
        {
            Rect x=a.Box,y=b.Box,common=Rect.Intersect(x,y);
            if(common.IsEmpty)return false;
            return common.Width*common.Height>=Math.Min(x.Width*x.Height,y.Width*y.Height)*.68;
        }
        var ordered=lines.OrderBy(a=>a.Box.Top+a.Box.Height/2).ThenBy(a=>a.Box.Left).ToList();
        var result=new List<Line>();
        foreach(var row in ordered){
            bool merged=false;
            for(int j=result.Count-1;j>=0;j--){
                Line test=result[j];
                var a=row.Box;var b=test.Box;
                if(a.Top>b.Bottom+Math.Max(a.Height,b.Height))break;
                if(test.Row==row.Row&&(!multiColumn||test.Column==row.Column))continue;
                var overlap=a.IntersectsWith(b)&&row.Words.Any(w=>test.Words.Any(p=>Duplicate(p,w)));
                // A prior line can span a wide gap between separate columns of text.
                // Its enclosing rectangle is not evidence that a word was already seen.
                if(!overlap&&(!multiColumn||Math.Abs((a.Top+a.Bottom)-(b.Top+b.Bottom))>.72*Math.Min(a.Height,b.Height)))continue;
                var extra=overlap?row.Words.Where(w=>!test.Words.Any(p=>Duplicate(p,w))).ToArray():row.Words;
                if(extra.Length>0){
                    var words=test.Words.Concat(extra).OrderBy(t=>t.Box.Left).ToArray();
                    string label=!overlap&&a.Left>=b.Right?test.Label+" "+row.Label:
                        !overlap&&b.Left>=a.Right?row.Label+" "+test.Label:string.Join(" ",words.Select(w=>w.Text));
                    result[j]=new(row.Row,-1,Tight(label),words,Rect.Union(a,b));
                }
                merged=true;break;
            }
            if(!merged)result.Add(row);
        }
        return result;
    }
    static OcrReading Document(IEnumerable<Line> rows,int tiles,int scale,string language)
    {
        var plain=new StringBuilder();var joined=new StringBuilder();var words=new List<OcrLabel>();
        foreach(var line in rows){
            if(plain.Length>0){plain.AppendLine();joined.Append(' ');}
            int from=0;
            foreach(var w in line.Words){
                int index=line.Label.IndexOf(w.Text,from,StringComparison.Ordinal);
                if(index<0)continue;
                var box=w.Box;box.Scale(1d/scale,1d/scale);
                words.Add(new(plain.Length+index,joined.Length+index,w.Text,box));
                from=index+w.Text.Length;
            }
            plain.Append(line.Label);joined.Append(line.Label);
        }
        return new(plain.ToString(),joined.ToString(),words.ToArray(),tiles,language);
    }

    internal static async Task<OcrReading> Scan(BitmapSource image,string? language=null,int scale=1,
        CancellationToken token=default,Action<int,int>? progress=null)
    {
        token.ThrowIfCancellationRequested();
        var engine=language==null?OcrEngine.TryCreateFromUserProfileLanguages():OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(language));
        engine??=OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault();
        if(engine==null)throw new InvalidOperationException("请在 Windows 语言选项中安装相应的光学字符识别语言包。");
        var source=Images.ForWorker(image);
        var tiles=Tiles(source.PixelWidth,source.PixelHeight);
        var lines=new List<Line>();
        for(int i=0;i<tiles.Count;i++){
            token.ThrowIfCancellationRequested();
            if(tiles.Count>1)progress?.Invoke(i+1,tiles.Count);
            var current=tiles[i];var rect=current.Pixels;
            var data=await Task.Run(()=>PixelsForReading(source,rect),token);
            token.ThrowIfCancellationRequested();
            using var writer=new DataWriter();writer.WriteBytes(data);
            using var bitmap=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,rect.Width,rect.Height,BitmapAlphaMode.Ignore);
            var recognized=await engine.RecognizeAsync(bitmap).AsTask(token);
            token.ThrowIfCancellationRequested();
            Include(lines,current,recognized);
        }
        return Document(ReadingOrder(lines,tiles.Any(t=>t.Column!=0),tiles.Count>1),tiles.Count,scale,engine.RecognizerLanguage.LanguageTag);
    }
}
