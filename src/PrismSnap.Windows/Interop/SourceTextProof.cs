using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using static PrismSnap.DialogProof;

namespace PrismSnap;
public partial class Artboard
{
    static void SectionProof(string folder,Action<string,bool,string> check)
    {
        void Test(string id,bool pass,string note)=>check("source.text."+id,pass,note);
        string FileOf(string name)=>Path.Combine(folder,name);
        var name=FileOf("ranges.fsc");
        var raw=File.ReadAllBytes(name);
        var import=CaptureFile.Open(name);
        var item=import.Objects.Single();
        var board=FromCapture(import);board.testing=true;board.SelectMark(0);
        var original=board.marks.Single();
        Test("load",item.Sections?.Length==5&&original.Text=="Q4 · Review 😀\r\n复核 ABC   42"&&
            original is {Kind:"text",Runs.Length:2,Style.Align:1}&&board.ReusableObjectCount==1,
            "独立样本中的三种样式按五段排列，跨 CRLF 与表情后仍为两处局部格式，整体居中");
        var r=original.Runs!;
        Test("first",r[0] is {At:5,Length:9,Face:{Family:"Calibri",Ink:"#00786A",Bold:null,Paper:null}}&&
            Math.Abs(r[0].Face.Scale!.Value*original.Size-35)<.0001,"表情占两个单元，前段绿色、35 px、继承粗体");
        Test("second",r[1] is {At:16,Length:6,Face:{Family:"Arial",Paper:"#FFE87B",Ink:"#D1433A",Bold:false,Italic:true,
            Strike:true,Underline:true}}&&Math.Abs(r[1].Face.Scale!.Value*original.Size-22)<.0001,"第二行复核区域叠加浅黄底色、红字、倾斜、下划线和删除线");
        var first=board.Render();Images.Save(FileOf("ranges-before.png"),first);
        board.SaveProject(FileOf("ranges.prism"));var recovered=LoadProject(FileOf("ranges.prism"));
        Test("prism",original.Runs!.SequenceEqual(recovered.marks[0].Runs!)&&Pixels(first).SequenceEqual(Pixels(recovered.Render())),
            "转入棱镜工程后逐像素比对，分段属性完整");
        Modal(board.EditText,w=>w.Press("确定"));
        board.Exchange(keepSource:true).Save(FileOf("ranges-kept.fscx"));
        Test("noop",board.Active==original&&!board.Dirty&&board.ReusableObjectCount==1&&
            CaptureFile.Open(FileOf("ranges-kept.fscx")).Objects.Single().Parsed!.Bytes.SequenceEqual(item.Parsed!.Bytes),
            "打开改字窗口直接确认，原始换行、样式序号及表项每个字节保留");
        Modal(board.EditText,w=>{
            var body=w.Field<RichTextBox>("RangeBody");
            for(TextPointer? p=body.Document.ContentStart;p!=null;p=p.GetNextContextPosition(LogicalDirection.Forward)){
                if(p.GetPointerContext(LogicalDirection.Forward)!=TextPointerContext.Text)continue;
                int offset=p.GetTextInRun(LogicalDirection.Forward).IndexOf("ABC",StringComparison.Ordinal);
                if(offset<0)continue;
                body.Selection.Select(p.GetPositionAtOffset(offset),p.GetPositionAtOffset(offset+3));
                Press(w.Field<Button>("RangeC5550CA"));
                Press(w.Field<Button>("RangeUnpaint"));
                w.Press("确定");return;
            }
            throw new InvalidDataException("ABC");
        });
        var fresh=board.Active!;
        Test("selection",board.ReusableObjectCount==0&&fresh.Runs is [{At:5,Length:9},{At:15,Length:3,Face.Paper:"#FFE87B"},
            {At:18,Length:3,Face:{Ink:"#5550CA",Paper:null,Strike:true,Underline:true}}],"选中 ABC 更新颜色并去掉底色，保留相邻中文标注与文字修饰");
        var after=board.Render();Images.Save(FileOf("ranges-after.png"),after);
        board.Exchange(true).Save(FileOf("ranges-local.fscx"));
        var edit=FromCapture(CaptureFile.Open(FileOf("ranges-local.fscx")));
        Test("local",edit.RestoredEdits&&edit.marks.Single().Runs!.SequenceEqual(fresh.Runs!)&&
            Pixels(edit.Render()).SequenceEqual(Pixels(after))&&!Pixels(first).SequenceEqual(Pixels(after)),
            "显式保留棱镜编辑信息，读回改过的颜色，画面与当前页相同");
        Test("eligible",board.EligibleText(false)==1&&board.EligibleText(true)==1&&board.PictureSubstitutions==1,
            "多样式对象初始按图片层另存，启用实验选项后按可编辑文字另存");
        var rebuilt=board.Exchange(writeText:true);
        rebuilt.Save(FileOf("ranges-rebuilt.fscx"));
        var layer=CaptureFile.Open(FileOf("ranges-rebuilt.fscx"));
        var rebuiltBoard=FromCapture(layer);
        var rendered=rebuiltBoard.Render();
        Images.Save(FileOf("ranges-rebuilt.png"),rendered);
        Test("write",layer.Objects.Single() is {Kind:10,Sections.Length:6}&&!layer.HadPacket&&
            rebuiltBoard.marks.Single().Runs!.SequenceEqual(fresh.Runs!)&&rebuiltBoard.marks[0].Text==fresh.Text&&
            rebuiltBoard.marks[0].Style.Align==1&&Pixels(rendered).SequenceEqual(Pixels(after)),
            "改色后存为组合文字对象，无棱镜私有段，重新读取六个片段并核对 184,704 个像素");
        board.Exchange(true,false,true).Save(FileOf("ranges-both.fsc"));
        var both=FromCapture(CaptureFile.Open(FileOf("ranges-both.fsc")));
        Test("both",both.RestoredEdits&&both.marks[0].Runs!.SequenceEqual(fresh.Runs!)&&
            Pixels(both.Render()).SequenceEqual(Pixels(after)),"保留本地编辑信息时也能生成独立的 IEVB 文字层");
        var frame=Relayout(fresh with{Kind="boxtext",Solid=true,Line=3,Style=fresh.Style with{SeparateColors=true,Radius=0,
            Fore=fresh.Ink,Border="#293D48",Background="#D0EFF0",Align=2,Padding=7,VerticalText=0}});
        var box=new Artboard(board.source){testing=true};box.Add(frame);
        box.Exchange(writeText:true).Save(FileOf("ranges-frame.fsc"));
        var boxView=FromCapture(CaptureFile.Open(FileOf("ranges-frame.fsc")));
        Test("frame",boxView.marks.Single() is {Kind:"boxtext",Runs.Length:3,Style:{Align:2,Border:"#293D48",Background:"#D0EFF0"}}&&
            boxView.marks[0].Runs!.SequenceEqual(fresh.Runs!),"直角文字框保留区段格式、右对齐、背景与独立边框色");
        Test("fallback",NativeTextLayer(fresh with{Font=new string('A',40)})==null&&
            NativeTextLayer(fresh with{Size=17.4})==null&&NativeTextLayer(fresh with{Style=fresh.Style with{Rotation=12}})==null&&
            NativeTextLayer(frame with{Style=frame.Style with{Padding=50}})==null&&NativeTextLayer(fresh with{Kind="ovaltext"})==null,
            "长字体名称、小数字号、旋转、特殊边距及椭圆框沿用图片层策略");
        board.Run("undo");
        Test("restore",board.marks.Single()==original&&!board.Dirty&&board.ReusableObjectCount==1&&Pixels(first).SequenceEqual(Pixels(board.Render()))&&File.ReadAllBytes(name).SequenceEqual(raw),"整次改字撤销后恢复 IEVB 记录，原件保持不变");
        var scaled=CaptureFile.Open(name);
        scaled.Objects[0].Scale(2,2);
        var larger=FromCapture(scaled);
        Test("scale",larger.OriginalObjectCount==0&&larger.marks[0].Size==34&&
            larger.marks[0].Runs!.SequenceEqual(r),"两倍尺寸导入时按比例换算分段字号，移除旧的坐标缓存");

        byte[] fields=item.Parsed!.Bytes.ToArray();
        int at=166+4+original.Text.Length*2+61;
        int sizeOffset=at+original.Text.Length*4;
        CaptureShape Changed(int position,int replacement){
            var bytes=(byte[])fields.Clone();
            BitConverter.GetBytes(replacement).CopyTo(bytes,position);
            using var reader=new BinaryReader(new MemoryStream(bytes));
            int paths=0,budget=4096;
            return CaptureShape.Read(reader,Array.Empty<System.Windows.Media.Imaging.BitmapSource>(),66,ref paths,ref budget);
        }
        Test("bounds",Changed(at,42) is {Sections:null,Parsed:null}&&Changed(at,-1) is {Sections:null,Parsed:null},
            "拒绝超范围和负数索引，保留正文并且不回填无效记录");
        Test("split",Changed(at+4*13,1).Sections==null,"拒绝将一个表情分成两种格式");
        Test("invalid",Changed(sizeOffset+4+260,int.MinValue).Sections==null&&Changed(sizeOffset+4+264,231).Sections==null,
            "非法高度和保留的样式位使用普通文字兜底");
        bool rejected=false;
        try{Changed(sizeOffset,100001);}catch(InvalidDataException){rejected=true;}
        Test("ceiling",rejected,"样式表长度超限时先停止解析");
    }
}
