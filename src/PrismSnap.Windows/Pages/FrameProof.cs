using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
namespace PrismSnap;
internal sealed partial class Desk
{
    internal void FrameProof(string root,Action<Window,string,int,int> view)
    {
        string folder=Path.Combine(root,"frames");Directory.CreateDirectory(folder);
        using var log=new StreamWriter(Path.Combine(folder,"frames.tsv"));
        void Check(bool pass,string id,string msg=""){log.WriteLine($"{id}\t{(pass?"PASS":"FAIL")}\t{msg}");if(!pass)throw new InvalidDataException(id+" "+msg);}
        static Color Sample(BitmapSource b){
            var bytes=new byte[4];
            new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(8,6,1,1),bytes,4,0);
            return Color.FromArgb(bytes[3],bytes[2],bytes[1],bytes[0]);
        }
        var pigments=new[]{Colors.Red,Colors.Lime,Colors.Blue};var delays=new[]{80,130,210};
        var pages=pigments.Select((color,i)=>Images.Draw(174,108,d=>d.DrawEllipse(Brushes.White,null,new Point(34+i*51,56),22,22),new SolidColorBrush(color))).ToArray();
        var book=new FrameSet(pages,delays,0,true);
        foreach(string ext in new[]{"tif","gif","webp"})
        {
            string file=Path.Combine(folder,"sequence."+ext);
            book.Write(file);var again=FrameSet.Open(file)!;
            Check(again!=null&&again.Count==3,"decode."+ext);
            for(int i=0;i<3;i++){
                var pixel=Sample(again!.At(i));var expected=pigments[i];
                Check(Math.Abs((int)pixel.R-expected.R)+Math.Abs((int)pixel.G-expected.G)+Math.Abs((int)pixel.B-expected.B)<13,"frame."+ext+"."+i,pixel.ToString());
            }
            if(ext!="tif")Check(again!.Delay.SequenceEqual(delays),"delay."+ext,string.Join(",",again.Delay));
        }
        var path=Path.Combine(folder,"sequence.tif");var before=File.ReadAllBytes(path);
        OpenPaths(new[]{path});var original=Current!;
        Check(original.Frames?.Count==3&&Sample(original.Editor.Render())==Colors.Red,"desk.multipage");
        PageBy(1);var second=original.Editor;
        second.Run("invert");Check(Sample(second.Render())==Colors.Magenta,"edit.frame2");
        PageBy(1);Check(original.Dirty&&Sample(original.Editor.Render())==Colors.Blue&&!original.Editor.Dirty,"edit.independent");
        PageBy(-1);Check(second==original.Editor&&Sample(original.Editor.Render())==Colors.Magenta,"edit.return");
        second.Run("undo");Check(Sample(original.Editor.Render())==Colors.Lime,"edit.undo");
        second.Run("redo");Check(Sample(original.Editor.Render())==Colors.Magenta,"edit.redo");
        string copy=Path.Combine(folder,"changed.tif");
        Check(Save(original,dest:copy)&&!original.Dirty&&before.SequenceEqual(File.ReadAllBytes(path)),"save.multiframe");
        var read=FrameSet.Open(copy)!;
        Check(read.Count==3&&Sample(read.At(1))==Colors.Magenta&&Sample(read.At(0))==Colors.Red&&Sample(read.At(2))==Colors.Blue,"save.readback");
        PageBy(2);Check(original.Frames!.Index==0,"page.wrap");
        OpenPaths(new[]{Path.Combine(folder,"sequence.gif")});
        view(this,"animation-editor",1068,660);
        var player=FramePreview(Current!);
        Check(player.Interval==80&&player.Index==0,"play.start");
        player.Advance();Check(player.Index==1&&player.Interval==130,"play.next");
        player.Advance();Check(player.Index==2&&player.Interval==210,"play.duration");
        player.Advance();Check(player.Index==0,"play.wrap");
        player.Seek(-1);Check(player.Index==2,"play.previous");
        view(player,"animation",830,453);player.Close();
        string photo=Path.Combine(folder,"fixture.jpg");
        using(var image=new MagickImage(Images.Bytes(pages[0]),MagickFormat.Png))
        {
            var tags=new ExifProfile();
            tags.SetValue(ExifTag.Make,"Studio Demo");tags.SetValue(ExifTag.Model,"PS-3");tags.SetValue(ExifTag.Software,"PrismSnap test");
            tags.SetValue(ExifTag.DateTimeOriginal,"2025:02:25 18:40:20");tags.SetValue(ExifTag.ExposureTime,new Rational(1,250));
            tags.SetValue(ExifTag.ISOSpeedRatings,new ushort[]{640});tags.SetValue(ExifTag.FocalLength,new Rational(50));
            tags.SetValue(ExifTag.FNumber,new Rational(28,10));tags.SetValue(ExifTag.MeteringMode,(ushort)5);
            tags.SetValue(ExifTag.ExposureProgram,(ushort)2);tags.SetValue(ExifTag.Flash,(ushort)0);
            tags.SetValue(ExifTag.MaxApertureValue,new Rational(28,10));tags.SetValue(ExifTag.ExposureBiasValue,new SignedRational(-1,3));
            image.SetProfile(tags);image.Write(photo,MagickFormat.Jpeg);
        }
        var facts=PictureFacts.Read(photo,pages[0]);log.WriteLine("exif.fields\tINFO\t"+string.Join(" ",facts.Skip(9).Select(k=>k.Label+"="+k.Value)));
        foreach(var (key,id) in new[]{("相机厂商","make"),("相机型号","model"),("软件","software"),("拍摄时间","time"),("曝光时间","exposure"),("ISO","iso"),("焦距","focal"),("光圈","aperture"),("测光模式","meter"),("曝光程序","program"),("闪光灯","flash"),("最大光圈","maxAperture"),("曝光补偿","exposureBias")})
            Check(facts.Any(x=>x.Label==key&&!string.IsNullOrEmpty(x.Value)),"exif."+id);
        Check(facts.Any(x=>x.Value=="640")&&facts.Any(x=>x.Value=="PS-3"),"exif.values");
        Check(FrameSet.Open(photo)==null,"plain.single");
        string ico=Path.Combine(folder,"sizes.ico");
        using(var icons=new MagickImageCollection()){
            foreach(int size in new[]{16,32,64})icons.Add(new MagickImage(MagickColors.Orange,(uint)size,(uint)size));
            icons.Write(ico,MagickFormat.Ico);
        }
        var multiple=FrameSet.Open(ico);Check(multiple!=null&&multiple.Pictures.Select(b=>b.PixelWidth).Order().SequenceEqual(new[]{16,32,64}),"icon.sizes");
    }
}
