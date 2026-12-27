using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using static PrismSnap.DialogProof;
using Path=System.IO.Path;

namespace PrismSnap;
public partial class Artboard
{
    internal static async System.Threading.Tasks.Task RichProof(string root,Action<Window,string,int,int> picture)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var dir=Directory.CreateDirectory(Path.Combine(root,"text-ranges")).FullName;
        string FileOf(string name)=>Path.Combine(dir,name);
        using var log=new StreamWriter(FileOf("ranges.tsv")){AutoFlush=true};
        void Test(string id,bool pass,string label)
        {
            log.WriteLine($"rich.{id}\t{(pass?"PASS":"FAIL")}\t{label}");
            if(!pass)throw new InvalidDataException(id+" "+label);
        }
        static void Choose(RichTextBox editor,string value)
        {
            for(TextPointer? p=editor.Document.ContentStart;p!=null;p=p.GetNextContextPosition(LogicalDirection.Forward)){
                if(p.GetPointerContext(LogicalDirection.Forward)!=TextPointerContext.Text)continue;
                int i=p.GetTextInRun(LogicalDirection.Forward).IndexOf(value,StringComparison.Ordinal);
                if(i<0)continue;
                editor.Selection.Select(p.GetPositionAtOffset(i),p.GetPositionAtOffset(i+value.Length));return;
            }
            throw new InvalidDataException("Missing range "+value);
        }
        static void RunButton(Window window,string tag)=>Press(window.Field<Button>("Range"+tag));
        var board=new Artboard(Images.Draw(960,412,_=>{},Brushes.White)){testing=true,font=26,bold=false,ink="#233745"};
        board.Run("text");
        string wording="导出检查  04\n画面尺寸   384 × 216 px\n图层可编辑   •   待复核";
        Modal(()=>board.InsertText(new(55,42)),w=>{
            var body=w.Field<RichTextBox>("RangeBody");
            body.SelectAll();body.Selection.Text=wording.ReplaceLineEndings("\r\n");
            Choose(body,"导出检查");RunButton(w,"Bold");RunButton(w,"C007D69");
            w.Field<ComboBox>("RangeSize").SelectedItem="36";
            Choose(body,"384 × 216");RunButton(w,"C5550CA");RunButton(w,"Underline");
            w.Field<ComboBox>("RangeFamily").SelectedItem="Segoe UI";
            Choose(body,"待复核");RunButton(w,"CD1433A");RunButton(w,"Italic");
            w.UpdateLayout();w.Record("rich-text",picture);w.Press("确定");
        });
        Test("insert",board.marks.Count==1&&board.Active is {Runs.Length:3}&&board.Active.Text==wording,
            "新增窗口在三行中按选区应用颜色、字体及字号，生成三个分段");
        var original=board.marks[0];
        StyledRange Range(string body)=>original.Runs!.Single(t=>original.Text.Substring(t.At,t.Length)==body);
        Test("heading",Range("导出检查").Face is {Bold:true,Ink:"#007D69",Scale:>1}&&
            Math.Abs(Range("导出检查").Face.Scale!.Value*original.Size-36)<.001,"标题局部 36 像素、粗体、深绿");
        Test("numbers",Range("384 × 216").Face is {Underline:true,Ink:"#5550CA",Family:"Segoe UI"},"数字和乘号单设字体及下划线");
        Test("warning",Range("待复核").Face is {Italic:true,Ink:"#D1433A"},"中文局部斜体和红色保留");
        var first=board.Render();Images.Save(FileOf("styled.png"),first);
        var file=FileOf("styled.prism");board.SaveProject(file);
        var reopened=LoadProject(file);
        var second=reopened.Render();Images.Save(FileOf("restored.png"),second);
        Test("reopen",Same(first,second)&&reopened.marks[0].Runs!.SequenceEqual(original.Runs!),"工程重开后分段字段和 395,520 个像素逐一相同");
        board.SelectMark(0);
        Modal(board.EditText,w=>{
            var body=w.Field<RichTextBox>("RangeBody");
            Choose(body,"待复核");RunButton(w,"Clear");w.Press("取消");
        });
        Test("cancel",Same(first,board.Render())&&board.Active==original,"清除局部格式后取消，原对象保持不变");
        Modal(board.EditText,w=>w.Press("确定"));
        Test("noop",board.Active==original&&!board.Dirty,"编辑窗口直接确认，不增加一次虚假修改");
        Modal(board.EditText,w=>{
            var body=w.Field<RichTextBox>("RangeBody");
            Choose(body,"待复核");RunButton(w,"Clear");
            Choose(body,"导出检查");RunButton(w,"Strike");
            w.Field<ComboBox>("RangeAlign").SelectedIndex=1;w.Press("确定");
        });
        var changed=board.Render();
        Test("edit",!Same(first,changed)&&board.Active is {Runs.Length:2,Style.Align:1}&&board.Active.Runs[0].Face.Strike==true,"清除一段格式，为另一段添加删除线，设置居中");
        board.Run("undo");Test("undo",Same(first,board.Render())&&!board.Dirty,"整次改字操作一次撤销回到已保存版本");
        board.Run("redo");Test("redo",Same(changed,board.Render()),"重做后像素与应用时一致");
        var via=reopened.Exchange(true);
        var bridge=FileOf("styled.fscx");via.Save(bridge);
        var layered=FromCapture(CaptureFile.Open(bridge));
        Test("fsc",via.Objects.Single().Kind==5&&layered.RestoredEdits&&layered.marks[0].Runs!.SequenceEqual(original.Runs!)&&
            Same(first,layered.Render()),"普通兼容层是独立图像，明确保留棱镜信息后可恢复全部样式");
        var plain=FileOf("flat-layer.fsc");reopened.Exchange().Save(plain);
        var read=FromCapture(CaptureFile.Open(plain));
        var bitmap=read.Render();Images.Save(FileOf("flat-layer.png"),bitmap);
        var p=read.marks[0];Images.Save(FileOf("stored.png"),p.Picture!);
        var dx=Pixels(first).Zip(Pixels(bitmap)).Select(t=>Math.Abs(t.Second-t.First)).ToArray();
        var proof=$"不带编辑扩展的兼容副本，透明图层边界 {p.Box}，最大差 {dx.Max()}，有差异的通道值 {dx.Count(x=>x!=0)}";
        Test("bitmap",read.marks.Single().Kind=="image"&&Same(first,bitmap),proof);
        var movie=NewMovieBoard(Images.Draw(960,412,_=>{},Brushes.White),null);
        movie.Add(original);
        var overlay=movie.PackMovie();
        var art=MovieMark.From(overlay.Display(960,412),.4,1.6);
        string project=FileOf("ranges.psvideo");
        new MovieProject(3,"white.mkv",960,412,2,0,2,0,0,1,false,1,.5,.5,new(){art},new(),new(),false,"","",0,1,null,960,412).Write(project);
        var restored=MovieProject.Read(project).Marks.Single();
        var drawing=(MovieOverlay)restored.Element().Tag;
        var scene=NewMovieBoard(board.source,drawing);
        Test("movie",restored.Start==.4&&restored.End==1.6&&Same(scene.Render(),movie.Render())&&
            scene.marks.Single().Runs!.SequenceEqual(original.Runs!)&&Pixels(scene.source).All(c=>c==0),
            "视频工程回读分段文字和区间，标注底板透明，保留修改能力");
        File.WriteAllBytes(FileOf("movie.png"),drawing.Png);
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-f","lavfi","-i","color=white:s=960x412:r=30:d=2","-pix_fmt","yuv420p","-c:v","ffv1","-n",FileOf("white.mkv")});
        var info=await MovieTools.Inspect(FileOf("white.mkv"));
        await MovieTools.Render(new MovieEdit(FileOf("white.mkv"),FileOf("captioned.mp4"),0,2,0,0,1,.5,.5,0,15,false,
            new(){new TimedLayer(FileOf("movie.png"),restored.Start,restored.End)}),info,null,default);
        var output=await MovieTools.Inspect(FileOf("captioned.mp4"));
        Test("encode",output.Width==960&&output.Height==412&&output.Fps==30&&Math.Abs(output.Duration-2)<.0001,"使用回读分段文字导出 30 fps、2 秒成片");
        var baseMark=original with{Text="字形 😀  Café  A\u0301",Runs=null};
        var editor=new TypeEditor(baseMark,null);
        try{
            Choose(editor.body,"😀");
            Test("keys",editor.Shortcut(Key.B,ModifierKeys.Control)&&editor.Shortcut(Key.I,ModifierKeys.Control)&&
                editor.Shortcut(Key.U,ModifierKeys.Control)&&editor.Shortcut(Key.X,ModifierKeys.Control|ModifierKeys.Shift)&&
                !editor.Shortcut(Key.X,ModifierKeys.Control),"选中代理项对，Ctrl+B、I、U 及 Ctrl+Shift+X 生效，Ctrl+X 交给文本剪切");
            var style=editor.Extract();
            Test("unicode",style.Text==baseMark.Text&&style.Runs is [{At:3,Length:2,Face:{Bold:true,Italic:true,Strike:true,Underline:true}}],
                "表情采用两个 UTF-16 单元，四项文字修饰同时存在，相邻组合字符保留");
            editor.ResetFace();
            Test("reset",editor.Extract().Runs==null,"清除格式后移除冗余样式字段");
        }finally{editor.Window.Close();}
        var mixed=new TypeEditor(baseMark with{Text="mixed format",Runs=null},null);
        Modal(()=>mixed.Window.ShowDialog(),dialog=>{
            Choose(mixed.body,"mixed");
            mixed.Shortcut(Key.U,ModifierKeys.Control);
            mixed.SetPaper("#FFE87B");
            mixed.body.SelectAll();mixed.Shortcut(Key.X,ModifierKeys.Control|ModifierKeys.Shift);
            Mark rendered=mixed.Extract();
            Test("mixed",rendered.Runs is [{At:0,Length:5,Face:{Strike:true,Underline:true,Paper:"#FFE87B"}},
                {At:5,Length:7,Face:{Strike:true,Underline:null,Paper:null}}],
                "跨样式设置删除线时仅保留首段原有的下划线和底色");
            var highlight=new Artboard(board.source){testing=true};highlight.Add(rendered);
            var bitmapHint=highlight.Render();Images.Save(FileOf("highlight.png"),bitmapHint);
            highlight.SaveProject(FileOf("highlight.prism"));
            Test("paper",Same(bitmapHint,LoadProject(FileOf("highlight.prism")).Render())&&
                Pixels(bitmapHint).Where((v,n)=>n%4==0&&v==123).Count()>32,"分段底色保存、渲染并重开，覆盖标题第一段");
            RunButton(dialog,"Undo");
            Test("mixedUndo",mixed.Extract().Runs is [{At:0,Length:5,Face:{Strike:null,Underline:true,Paper:"#FFE87B"}}],
                "跨三项格式撤销一次只移除删除线");
            mixed.body.SelectAll();mixed.SetPaper(null);
            Test("unpaint",mixed.Extract().Runs is [{At:0,Length:5,Face:{Underline:true,Paper:null}}],"清除背景时保留其他字体修饰");
            dialog.Press("确定");
        });
        var legacy=baseMark with{Text="first\r\nsecond",Runs=new[]{new StyledRange(7,6,new(Underline:true))}};
        var untouched=new TypeEditor(legacy,null);
        try{Test("lineend",untouched.Extract()==legacy,"不修改即确认时保留原始 CRLF 和分段编号");}
        finally{untouched.Window.Close();}
        foreach(var kind in new[]{"boxtext","ovaltext","callout"}){
            var textFrame=Relayout(original with{Kind=kind,Style=original.Style with{Align=3,VerticalText=1,Background="#E3F6F2"}});
            var b=new Artboard(board.source){testing=true};b.Add(textFrame);
            var path=FileOf(kind+".prism");b.SaveProject(path);
            Test(kind,Same(b.Render(),LoadProject(path).Render()),"多行分段文字工程往返 "+kind);
        }
        var face=new SpanFace(Ink:"#FF0033");
        int rejected=0;
        foreach(var ranges in new[]{
            new[]{new StyledRange(-1,2,face)},new[]{new StyledRange(1,100,face)},
            new[]{new StyledRange(3,1,face)},new[]{new StyledRange(0,2,face),new StyledRange(1,1,face)},
            new[]{new StyledRange(0,2,face with{Family="x:/a.ttf#Face"})},new[]{new StyledRange(0,2,face with{Scale=0})},
            new[]{new StyledRange(0,2,face with{Ink="red"})},new[]{new StyledRange(0,int.MaxValue,face)}})
        {
            try{ValidateMark(baseMark with{Runs=ranges});}catch(InvalidDataException){rejected++;}
        }
        Test("bounds",rejected==8,"拒绝越界、重叠、拆分代理项、文件字体路径、无效字号及颜色等八种异常记录");
    }
}
