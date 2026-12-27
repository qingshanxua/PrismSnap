using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PrismSnap;
public partial class Artboard
{
    internal static string[] VerifyCaptureFiles(string folder,Action<string,bool,string> check)
    {
        var source=SampleImage();
        var families=new[]{"宋体","新細明體","ＭＳ ゴシック","맑은 고딕","Шрифт","Ζήτα","Café Sans","Segoe UI","微軟正黑體"};
        var labels=families.Select((family,n)=>new CaptureShape{
            Kind=6,A=new(12,20+44*n),B=new(656,54+44*n),Text="图层 Ω "+(n+1),Font=family,Size=26,Bold=n%2==0,
            Italic=n%3==0,Underline=n%4==0,Strike=n%5==0
        }).ToArray();
        string names=Path.Combine(folder,"fonts.fscx");
        new CaptureFile(source,labels).Save(names);
        var fontLayers=CaptureFile.Open(names);
        var importedFonts=FromCapture(fontLayers);
        check("fontNames",fontLayers.Objects.Select(x=>x.Font).SequenceEqual(families)&&importedFonts.marks.Select(x=>x.Font).SequenceEqual(families),
            "混合中日韩、希腊文、西里尔文及拉丁扩展字体，九个名称保留至可编辑图层");
        check("fontFlags",fontLayers.Objects.Zip(labels).All(t=>t.First.Bold==t.Second.Bold&&t.First.Italic==t.Second.Italic&&
            t.First.Underline==t.Second.Underline&&t.First.Strike==t.Second.Strike&&t.First.Text==t.Second.Text),
            "九个字体的粗体、斜体、下划线、删除线和 Unicode 正文独立保存");
        byte[] face=new byte[60];
        bool invalid=!FontFamilyRecord.Write(face,"..\\path")&&FontFamilyRecord.Read(face)=="Microsoft YaHei UI";
        bool boundary=FontFamilyRecord.Write(face,new string('A',31))&&face[59]==0&&!FontFamilyRecord.Write(face,new string('字',16));
        face[23]=134;face[28]=0x81;face[29]=0;
        check("fontLimit",invalid&&boundary&&FontFamilyRecord.Read(face)==null,"31 字节上限、路径字符、超长多字节字体与截断字符");
        var lines=new Artboard(source){testing=true};
        var square=new Appearance{Radius=0};
        lines.Add(new Mark{Kind="arrow",A=new(525,120),B=new(635,240),Ink="#ED493E",Style=square});
        lines.Add(new Mark{Kind="rect",A=new(50,134),B=new(280,211),Style=square});
        lines.Add(new Mark{Kind="ellipse",A=new(585,242),B=new(671,294),Style=square,Ink="#187264",Line=3});
        lines.Add(Relayout(new Mark{Kind="text",A=new(420,52),Text="同比  +18.4%",Ink="#136F63",Style=square}));
        lines.Add(Relayout(new Mark{Kind="step",Text="7",A=new(55,127),B=new(55,127),Style=square}));
        lines.Add(new Mark{Kind="polyline",A=new(362,313),B=new(706,400),Path=new(){new(362,383),new(457,343),new(600,400),new(706,313)},Ink="#EE9645",Style=square});
        var first=Path.Combine(folder,"vectors.fsc");
        lines.Exchange().Save(first);
        check("native",lines.PictureSubstitutions==0,"六个常用对象独立写入，未转成图片层");
        var saved=CaptureFile.Open(first);
        var second=FromCapture(saved);second.testing=true;
        check("kinds",string.Join(",",second.marks.Select(m=>m.Kind))=="arrow,rect,ellipse,text,step,polyline","箭头、矩形、椭圆、文字、编号、折线的类型与顺序");
        check("color",second.marks[0].Ink=="#ED493E"&&second.marks[2].Line==3&&second.marks[2].Ink=="#187264","红蓝通道顺序、描边和线宽");
        check("string",second.marks[3].Text=="同比  +18.4%"&&second.marks[3].Bold&&second.marks[3].Size==26,"UTF-16 文字、粗体与字号");
        check("path",second.marks[5].Path!.SequenceEqual(lines.marks[5].Path!)&&second.serial==8,"独立顶点与编号延续");
        check("bitmap",Pixels(second.source).SequenceEqual(Pixels(source))&&!Pixels(second.Render()).SequenceEqual(Pixels(source)),"底图逐像素一致，编辑层与底图分离");
        var basePixels=Pixels(second.Render());
        var number=second.marks[4].Box;
        int contrastPixels=0;
        for(int y=118;y<=135;y++)for(int x=48;x<=62;x++)
            if(basePixels[(y*second.W+x)*4+1]>190)contrastPixels++;
        check("step",number.Contains(new Point(55,127))&&contrastPixels>15,"数字 7 内部有可见的浅色笔画，文字与底色分离");
        second.picked=0;second.Edit(second.marks[0].Translate(new(17,33)));
        check("move",second.marks[0].A==new Point(542,153)&&!basePixels.SequenceEqual(Pixels(second.Render())),"导入后移动对象，画布发生实际变化");
        second.Run("undo");check("undo",basePixels.SequenceEqual(Pixels(second.Render())),"撤销移动，画布逐像素还原");
        second.picked=3;second.Edit(second.marks[3] with{Text="第二版　Ω 42"});
        second.picked=2;second.Run("delete");
        var modified=Path.Combine(folder,"edited.fscx");second.Exchange().Save(modified);
        var reopened=FromCapture(CaptureFile.Open(modified));
        check("rewrite",reopened.marks.Count==5&&reopened.marks[2].Text=="第二版　Ω 42"&&reopened.marks.All(m=>m.Kind!="ellipse"),"修改文字、删除椭圆，另存 FSCX 后回读");
        second.SaveProject(Path.Combine(folder,"editable.prism"));
        var restored=LoadProject(Path.Combine(folder,"editable.prism"));
        check("prism",Pixels(restored.Render()).SequenceEqual(Pixels(second.Render()))&&restored.marks.Count==5,"转入 PRISM 继续编辑并逐像素复核");
        lines.Add(Relayout(new Mark{Kind="callout",A=new(440,275),Ink="#14796E",Text="透明批注"}));
        lines.Add(new Mark{Kind="image",A=new(723,107),B=new(809,151),Picture=Images.Draw(86,44,dc=>{dc.DrawRoundedRectangle(Brush("#FFB948"),null,new Rect(6,6,74,32),8,8);var pen=Stroke(Brush("#163D47"),3);dc.DrawLine(pen,new Point(29,23),new Point(37,30));dc.DrawLine(pen,new Point(37,30),new Point(56,14));},Brushes.Transparent)});
        var mixed=Path.Combine(folder,"mixed.fscx");lines.Exchange().Save(mixed);
        var objects=CaptureFile.Open(mixed);var imported=FromCapture(objects);
        check("picture",lines.PictureSubstitutions==1&&objects.Objects.Count==8&&imported.marks.TakeLast(2).All(m=>m.Kind=="image"&&m.Picture!=null),"特殊外观转成单独透明图片，同时保留原有图片对象");
        check("alpha",Pixels(imported.marks[^1].Picture!).SequenceEqual(Pixels(lines.marks[^1].Picture!)),"透明图层逐像素回读");
        check("public",Images.Bytes(Images.Load(mixed)).SequenceEqual(Images.Bytes(imported.Render())),"普通图片入口合成标注层");
        Images.Save(Path.Combine(folder,"rendered.png"),imported.Render());
        string flat=Path.Combine(folder,"flat.fsc");
        App.SaveOutput(flat,source,92);
        var still=CaptureFile.Open(flat);
        check("flat",still.Objects.Count==0&&Pixels(still.Background).SequenceEqual(Pixels(source)),"单层工程保存与回读");
        foreach(string ext in new[]{"fsc","fscx"}){
            string encoded=Path.Combine(folder,"automatic."+ext);
            ImageCodec.Write(encoded,ImageCodec.Encode(source,ext,new CodecOptions()));
            check("auto."+ext,CaptureFile.Open(encoded).Objects.Count==0&&Images.Load(encoded).PixelWidth==source.PixelWidth,"定时、批量与附件的 "+ext.ToUpperInvariant()+" 封装");
        }
        byte[] bytes=File.ReadAllBytes(first);
        int offset=BitConverter.ToInt32(bytes,bytes.Length-12);
        check("footer",offset==Images.Bytes(source).Length&&bytes[offset+28]=='I'&&bytes[offset+31]=='B'&&BitConverter.ToInt32(bytes,offset+24)==bytes.Length-12-(offset+28),"PNG 分界、IEVB 段长和末尾位置");
        var older=(byte[])bytes.Clone();older[offset+12]=65;older[offset+31]=65;
        var oldpath=Path.Combine(folder,"ieva.fsc");File.WriteAllBytes(oldpath,older);
        check("a",CaptureFile.Open(oldpath).Objects.Count==6,"模拟 IEVA 常用对象");
        string broken=Path.Combine(folder,"malformed.fsc");
        void Reject(string id,int position,int value,string note){
            var altered=(byte[])bytes.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(altered.AsSpan(position,4),value);
            File.WriteAllBytes(broken,altered);
            bool rejected=false;
            try{CaptureFile.Open(broken);}catch(Exception e)when(e is InvalidDataException or EndOfStreamException){rejected=true;}
            check("reject."+id,rejected,note);
        }
        Reject("size",16,int.MaxValue,"超大 PNG 尺寸");
        Reject("footer",bytes.Length-4,0,"错误结束标记");
        Reject("seek",bytes.Length-12,int.MaxValue,"图层偏移越界");
        Reject("version",offset+12,70,"未知绘图版本");
        Reject("block",offset+24,int.MaxValue,"超过文件大小的绘图分段");
        Reject("inner",offset+32,0,"内外长度不一致");
        Reject("images",offset+44,int.MaxValue,"异常图片数量");
        Reject("zlib",offset+48,0,"损坏的压缩对象流");
        check("only",Pixels(CaptureFile.Open(broken,true).Background).SequenceEqual(Pixels(source)),"明确选择仅提取底图时忽略损坏的标注段");
        File.Delete(broken);
        return new[]{first,modified,mixed};
    }
    internal static void InspectIndependent(string folder,Action<string,bool,string> check)
    {
        var input=Path.Combine(folder,"independent.fsc");
        if(!File.Exists(input))return;
        var proof=FromCapture(CaptureFile.Open(input));
        check("independent",proof.marks.Count==11&&proof.marks[0].A==new Point(12,24)&&proof.marks[1].Ink=="#349873"&&
            proof.marks[4].Picture?.PixelWidth==18&&proof.marks[5].Text=="标注 Δ"&&proof.marks[7].Path?.Count==3&&
            proof.marks[9].Text=="Test"&&proof.marks[10].Text=="18","第二套写入器构造的 11 类对象及独立图片表");
        Images.Save(Path.Combine(folder,"independent.png"),proof.Render());
        proof.SaveProject(Path.Combine(folder,"independent.prism"));
        check("convert",LoadProject(Path.Combine(folder,"independent.prism")).marks.Count==11,"从独立样本转换 11 个对象后再打开 PRISM");
    }
}

internal sealed partial class App
{
    async System.Threading.Tasks.Task CaptureExchangeProof(string root,Action<Window,string,int,int> view)
    {
        string folder=Path.Combine(root,"interchange");Directory.CreateDirectory(folder);
        string log=Path.Combine(folder,"interchange.tsv");
        void Check(string key,bool ok,string note){
            File.AppendAllText(log,$"interop.{key}\t{(ok?"PASS":"FAIL")}\t{note}\n");
            if(!ok)throw new InvalidDataException(key+" "+note);
        }
        var files=Artboard.VerifyCaptureFiles(folder,Check);
        Artboard.InspectIndependent(folder,Check);
        Artboard.SourceProof(folder,Check);
        await Artboard.RetainedProof(this,folder,Check,view);
        var desk=new Desk(this);var initial=P.AutoProject;var ext=P.CompanionType;
        var spaces=P.Spaces.ToArray();var recent=P.Recent.ToList();var active=P.Space;
        try{
            desk.ExerciseSourceExport(folder,Check,view);
            var original=File.ReadAllBytes(files[0]);desk.OpenPaths(files);
            Check("tabs",desk.Docs.Count==3&&desk.Docs.All(d=>d.Editor.HasMarks&&d.Title.Contains("导入副本")),"通过编辑器打开三份工程，保持独立标签");
            view(desk,"interop",1240,812);
            var d=desk.Docs[0];d.Editor.Dirty=true;
            var studio=new ExportStudio(null,P,d.Editor.Render(),"png",files[0],false,files[0],d.Editor);
            try{
                studio.Show();
                foreach(string extType in new[]{"fsc","fscx"}){
                    var result=await studio.Inspect(extType);
                    string export=Path.Combine(folder,"preview-layer."+extType);
                    ImageCodec.Write(export,result.Bytes);
                    var copy=CaptureFile.Open(export);
                    Check("preview."+extType,studio.ProtectPath==files[0]&&result.Type==extType&&copy.Objects.Count==6&&
                        Images.Bytes(result.Preview).SequenceEqual(Images.Bytes(Artboard.FromCapture(copy).Render())),
                        "高级导出 "+extType.ToUpperInvariant()+" 保留六个绘图对象，解码图像和窗口预览逐字节一致");
                }
                var panel=(FrameworkElement)studio.Content;
                view(studio,"interchange-preview",(int)Math.Ceiling(panel.ActualWidth+36),(int)Math.Ceiling(panel.ActualHeight+30));
            }finally{studio.Close();}
            var flattened=d.Editor.Render();
            var mail=new ExportStudio(null,P,flattened,"png",files[0],true,files[0],d.Editor);
            try{
                mail.Show();
                var result=await mail.Inspect("fscx");
                string export=Path.Combine(folder,"attachment-clean.fscx");ImageCodec.Write(export,result.Bytes);
                var copy=CaptureFile.Open(export);
                Check("flatmail",copy.Objects.Count==0&&Images.Bytes(flattened).SequenceEqual(Images.Bytes(copy.Background)),
                    "附件保留合成后像素，不附带可拆除的遮挡对象或未遮挡底图");
            }finally{mail.Close();}
            bool refused=false;
            try{Desk.SaveInterchange(d,files[0]);}catch(IOException){refused=true;}
            Check("readonly",refused&&!desk.Save(d)&&!desk.Save(d,dest:files[0])&&d.Dirty&&File.ReadAllBytes(files[0]).SequenceEqual(original),"普通保存、批量保存与兼容副本均保留导入原件");
            string png=Path.Combine(folder,"preview.png");
            P.AutoProject=true;P.CompanionType="fscx";
            Check("companion",desk.Save(d,dest:png)&&CaptureFile.Open(Path.ChangeExtension(png,"fscx")).Objects.Count==6,"保存 PNG 同时写入 FSCX 可编辑副本");
            Check("unique",desk.Save(d,dest:png)&&File.Exists(Path.Combine(folder,"preview_2.fscx")),"副本同名自动编号");
            Check("intact",File.ReadAllBytes(files[0]).SequenceEqual(original),"导出及关闭前原文件字节未变化");
        }finally{
            P.AutoProject=initial;P.CompanionType=ext;
            desk.Docs.ForEach(x=>x.Editor.Dirty=false);desk.Close();
            P.Spaces.Clear();foreach(var pair in spaces)P.Spaces[pair.Key]=pair.Value;
            P.Space=active;P.Recent.Clear();P.Recent.AddRange(recent);
        }
    }
}
