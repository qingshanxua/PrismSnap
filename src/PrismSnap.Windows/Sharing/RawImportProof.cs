using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class Desk
{
    static byte[] RawWithTwoPreviews()
    {
        byte[] Jpeg(int width,int height){
            var frame=Images.Draw(width,height,dc=>{
                dc.PushTransform(new ScaleTransform(width/600d,height/380d));
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xA7,0xDF,0xDF),Color.FromRgb(0xEF,0xEE,0xD7),90),null,new Rect(0,0,600,380));
                dc.DrawEllipse(Kit.B("#FC9E50"),null,new Point(441,112),46,46);
                dc.DrawGeometry(Kit.B("#619898"),null,Geometry.Parse("M0 230 L95 136 137 180 248 76 390 224 472 154 600 259 600 380 0 380 Z"));
                dc.DrawGeometry(Kit.B("#F0FBFB"),null,Geometry.Parse("M182 138 L248 76 305 136 276 128 261 149 243 120 213 147 Z"));
                dc.DrawGeometry(Kit.B("#164D55"),null,Geometry.Parse("M0 192 Q110 240 198 210 Q310 172 399 218 Q524 280 600 185 L600 380 0 380 Z"));
                dc.DrawRectangle(Kit.B("#439A99"),null,new Rect(0,264,600,116));
                dc.DrawGeometry(Kit.B("#79C4B8"),null,Geometry.Parse("M0 289 Q160 276 280 300 T600 290 L600 380 0 380 Z"));
                dc.DrawGeometry(Kit.B("#205757"),null,Geometry.Parse("M0 337 Q330 389 600 310 L600 380 0 380 Z"));
                var pen=new Pen(Brushes.White,3);
                foreach(var q in new[]{(100,282,41),(187,320,81),(344,300,28),(456,285,38),(42,317,76)}){
                    dc.DrawLine(pen,new Point(q.Item1,q.Item2),new Point(q.Item1+q.Item3,q.Item2));
                }
                dc.Pop();
            });
            var encoder=new JpegBitmapEncoder{QualityLevel=95};
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var output=new MemoryStream();encoder.Save(output);return output.ToArray();
        }
        byte[] small=Jpeg(150,95),large=Jpeg(600,380);
        using var f=new MemoryStream();
        using var b=new BinaryWriter(f);
        void Tag(int id,uint value,int type=4){
            b.Write((ushort)id);b.Write((ushort)type);b.Write(1u);b.Write(value);
        }
        b.Write((ushort)0x4949);b.Write((ushort)42);b.Write(8u);
        b.Write((ushort)4);Tag(274,6,3);Tag(330,96);Tag(513,512);Tag(514,(uint)small.Length);b.Write(0u);
        f.Position=96;
        b.Write((ushort)5);Tag(259,6,3);Tag(262,2,3);Tag(273,(uint)(512+small.Length));Tag(274,1,3);Tag(279,(uint)large.Length);
        b.Write(0u);
        f.Position=512;b.Write(small);b.Write(large);return f.ToArray();
    }
    internal async Task RawWindowProof(string root,Action<Window,string,int,int> view)
    {
        if(!App.Testing)throw new InvalidOperationException();
        string folder=Path.Combine(root,"camera");
        var old=app.P;var oldOpen=TestOpenImages;
        app.P=new Preferences{Folder=folder,ConfirmClose=false,RememberFiles=false};
        using var log=new StreamWriter(Path.Combine(folder,"rawimport.tsv")){AutoFlush=true};
        void Check(string id,bool pass,string message){
            log.WriteLine($"rawui.{id}\t{(pass?"PASS":"FAIL")}\t{message}");
            if(!pass)throw new InvalidDataException(id+" "+message);
        }
        var card=RawWithTwoPreviews();
        var file=Path.Combine(folder,"Lake.nef");
        File.WriteAllBytes(file,card);
        try{
            var options=RawPreview.Find(file);
            Check("count",options.Choices.Count==3&&options.Choices[1].Width==600&&options.Choices[2].Width==150,
                "遍历测试 TIFF 的主目录和子目录，仅列出两张嵌入照片，大图在前");
            var small=options.Open(options.Choices[2]);var large=options.Open(options.Choices[1]);
            Check("rotate",small.PixelWidth==95&&small.PixelHeight==150,"按方向 6 旋转 150 × 95 的 JPEG 预览");
            Check("size",large.PixelWidth==600&&large.PixelHeight==380,"子目录 JPEG 使用自己的方向与长宽");
            Images.Save(Path.Combine(folder,"lake-large.png"),large);
            Images.Save(Path.Combine(folder,"lake-small.png"),small);
            int prior=Docs.Count;
            TestOpenImages=_=>null;RawImport();Check("none",Docs.Count==prior,"取消选择 RAW 不新增标签");
            TestOpenImages=dialog=>{
                if(!dialog.Filter.Contains("*.nef")||dialog.Multiselect)throw new InvalidDataException("RAW 文件筛选错误");
                return new[]{file};
            };
            void Menu()=>FileItems().RunItem("导入相机原片…");
            await ModalAsync(Menu,async win=>{
                var sources=win.Field<ComboBox>("RawSource");var result=win.Field<Image>("RawResult");
                var go=win.Field<Button>("RawAccept");var status=win.Field<TextBlock>("RawSummary");
                sources.SelectedIndex=2;
                await Until(()=>result.Source is BitmapSource{PixelWidth:95}&&go.IsEnabled,"缺少旋转预览");
                Check("picker",sources.Items.Count==3&&status.Text.Contains("95 × 150"),"选择小图后状态栏给出旋转后的实际尺寸");
                sources.SelectedIndex=1;sources.SelectedIndex=2;sources.SelectedIndex=1;
                await Until(()=>result.Source is BitmapSource{PixelWidth:600}&&go.IsEnabled,"大图切换超时");
                Check("change",Same((BitmapSource)result.Source,large)&&status.Text.Contains("600 × 380"),"快速切换时只接受最后一次请求的 600 × 380 结果");
                win.UpdateLayout();win.Record("raw-import",view);win.Press("导入到编辑器");
            });
            Check("doc",Docs.Count==prior+1&&Current?.Path==file&&Current.Title.Contains("内嵌 JPEG")&&Current.Title.Contains("RAW")&&Same(large,Current.Editor.Render()),
                "文件菜单把内嵌 JPEG 导入可编辑画布，保留只读标志与来源");
            Check("badge",Current!.RawBadge=="JPEG"&&Current.Tooltip.Contains("内嵌 JPEG")&&Current.Tooltip.EndsWith(file),"JPEG 来源在标签短标记和完整悬浮提示中均可辨认");
            RenameTabFile(Current,"LakeNew");
            Check("rename",Current.RawBadge=="JPEG"&&Current.Title.Contains("内嵌 JPEG")&&Current.Title.StartsWith("LakeNew.nef"),"原片重命名后来源标志保留");
            RenameTabFile(Current,"Lake");
            CloseDoc(Current);
            await ModalAsync(Menu,async win=>{
                win.Field<ComboBox>("RawSource").SelectedIndex=2;
                win.Press("取消");await Task.CompletedTask;
            });
            Check("cancel",Docs.Count==prior,"解码时取消，未创建标签");
            var basic=Path.Combine(folder,"classic","probe-12.rw2");
            TestOpenImages=_=>new[]{basic};
            await ModalAsync(Menu,async win=>{
                var select=win.Field<ComboBox>("RawSource");var preview=win.Field<Image>("RawResult");
                var go=win.Field<Button>("RawAccept");
                await Until(()=>go.IsEnabled&&preview.Source is BitmapSource,"常规 RAW 预览未就绪");
                Check("native",select.SelectedIndex==0,"默认仍然由相机解码器处理");
                select.SelectedIndex=1;
                await Until(()=>go.IsEnabled&&preview.Source!=null&&select.SelectedIndex==1,"通用预览未就绪");
                Check("generic",Same(Images.Load(basic+".cfa.png"),(BitmapSource)preview.Source!),"选择通用预览的图像与色阵列测试结果一致");
                win.UpdateLayout();win.Record("raw-bayer",view);win.Press("导入到编辑器");
            });
            Check("mark",Current!.RawBadge=="CFA"&&Current.Title.Contains("通用色阵列预览")&&Current.Title.Contains("RAW"),"编辑标签保留通用预览的来源标识");
            CloseDoc(Current);
            var reject=Path.Combine(folder,"classic","probe-16.orf");
            await ModalAsync(()=>OpenPaths(new[]{reject}),async win=>{
                await Until(()=>win.Field<Button>("RawAccept").IsEnabled,"原片解码失败后候选图未就绪");
                Check("offer",win.Field<ComboBox>("RawSource").SelectedIndex==1&&Docs.Count==prior,"普通打开遇到解码失败时先显示候选预览，等待用户确认");
                win.Press("取消");
            });
            Check("original",Docs.Count==prior&&card.SequenceEqual(File.ReadAllBytes(file)),"取消候选图，测试原片的每个字节保持不变");
            var interrupted=new CancellationToken(true);
            bool cancelled=false;
            try{options.Open(options.Choices[1],interrupted);}catch(OperationCanceledException){cancelled=true;}
            Check("stop",cancelled,"取消令牌有效时在读取 JPEG 前返回");
            var broken=Path.Combine(folder,"isolated.nef");
            var cycle=(byte[])card.Clone();
            BitConverter.GetBytes(8u).CopyTo(cycle,96+2+5*12);
            File.WriteAllBytes(broken,cycle);
            Check("cycle",RawPreview.Find(broken).Choices.Count==3,"子目录循环引用主目录时终止遍历，不重复列图");
            var stale=RawPreview.Find(broken);
            File.WriteAllBytes(broken,card[..520]);
            bool staleBlocked=false;
            try{stale.Open(stale.Choices[2]);}catch(InvalidDataException){staleBlocked=true;}
            Check("changed",staleBlocked,"原片在枚举后改变时终止导入，防止复用旧的图像位置");
            Check("truncated",RawPreview.Find(broken).Choices.Count==1,"文件截断时忽略无效预览位置");
            byte[] outOfRange=(byte[])card.Clone();
            Array.Fill(outOfRange,(byte)255,10+12+8,4);
            Array.Fill(outOfRange,(byte)255,10+24+8,4);
            File.WriteAllBytes(broken,outOfRange);
            Check("range",RawPreview.Find(broken).Choices.Count==1,"偏移超出文件时不读取其他来源");
        }
        finally{TestOpenImages=oldOpen;app.P=old;}
    }
}
