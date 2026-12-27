using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static PrismSnap.DialogProof;

namespace PrismSnap;

public partial class Artboard
{
    internal static void CurveProof(string folder,Action<Window,string,int,int> picture)
    {
        var dir=Directory.CreateDirectory(Path.Combine(folder,"curves")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"lettering.tsv")){AutoFlush=true};
        void Test(string id,bool pass,string label){
            log.WriteLine($"curve.{id}\t{(pass?"PASS":"FAIL")}\t{label}");
            if(!pass)throw new InvalidDataException(id+" "+label);
        }
        var b=new Artboard(Raster(720,310,_=>{})){testing=true,font=42,ink="#086558"};
        b.Run("curved");
        Modal(()=>b.InsertText(new(30,25)),w=>{
            var box=App.UiTree(w).OfType<TextBox>().Single();
            box.Text="PrismSnap\r\n棱镜 · Café";w.Press("确定");
        });
        Test("insert",b.Active is {Kind:"curved",Text:"PrismSnap 棱镜 · Café",Style.Arc:90},"通过实际输入框插入两行文字，折成单行的上弧");
        var before=b.Render();
        Modal(()=>b.Run("style"),w=>{
            var angle=w.Field<TextBox>("ArcDegrees");
            w.Press("平直");Test("straight",angle.Text=="0","平直预设归零");
            w.Press("下弧");Test("down",angle.Text=="-90","下弧预设显示负角度");
            w.Press("上弧");Test("up",angle.Text=="90","上弧预设显示正角度");
            angle.Text="-132";w.Press("取消");
        });
        Test("cancel",b.Active!.Style.Arc==90&&Same(before,b.Render()),"取消修改，角度与像素一致");
        Modal(()=>b.Run("style"),w=>{
            w.Field<TextBox>("ArcDegrees").Text="-130";
            w.Record("curve-style",picture);w.Press("应用");
        });
        var after=b.Render();
        Test("change",b.Active!.Style.Arc==-130&&!Same(after,before),"输入负角度并应用，像素改变");
        b.Run("undo");Test("undo",Same(before,b.Render()),"撤销弧度修改还原首张图");
        b.Run("redo");Test("redo",Same(after,b.Render()),"重做弧度修改还原次图");
        var path=Path.Combine(dir,"lettering.prism");b.SaveProject(path);
        var read=LoadProject(path);
        Test("load",read.marks.Single().Style.Arc==-130&&Same(after,read.Render()),"读取带负角度的工程并对比每个像素");
        Test("range",!AdvancedValid(new(){Arc=221})&&!AdvancedValid(new(){Arc=-221}),"拒绝越界角度");
        var mark=b.marks[0];
        foreach(int arc in new[]{-220,-110,0,110,220}){
            var m=Relayout(mark with {Text="OOOOOOOOOOOO",Style=new(){Arc=arc,Outline=2,OutlineColor="#F75926",SeparateColors=true,Fore="#134691"}});
            var pos=new Vector((720-m.Box.Width)*.5-m.A.X,(310-m.Box.Height)*.5-m.A.Y);
            m=m.Translate(pos);b.marks[0]=m;
            var frame=b.Render();
            SavePreview(frame,Path.Combine(dir,"arc"+arc+".png"));
            var data=Pixels(frame);var seen=Rect.Empty;
            for(int i=0;i<data.Length;i+=4)if(data[i+3]!=0)seen.Union(new Point(i/4%720,i/4/720));
            Test("bounds"+arc,!seen.IsEmpty&&m.Box.Contains(seen)&&b.Page.Contains(m.Box)&&
                m.Box.Width-seen.Width<12&&m.Box.Height-seen.Height<12,"角度 "+arc+"° 的实际描边严格落在对象选框内");
        }
        var special=mark with {Text="Cafe\u0301 — 组合",Style=new(){Italic=true,Arc=72,Underline=true,Strike=true}};
        var precomposed=special with {Text="Café — 组合"};
        var p=Bend(special);var q=Bend(precomposed);
        Test("accent",!p.IsEmpty()&&!q.IsEmpty()&&Math.Abs(p.Bounds.Width-q.Bounds.Width)<2,"组合重音与预组合字符排版宽度一致");
        var cache=Bend(special);special.Style=special.Style with{Arc=-90};
        Test("cache",ReferenceEquals(p,cache)&&!ReferenceEquals(p,Bend(special)),"复用未变化的字形，修改角度后重新排版");
        foreach(var kind in new[]{"text","callout","boxtext","ovaltext"}){
            var v=Relayout(mark with{Kind=kind,Style=new(){OutlineColor="#EE2768"}});
            b.marks[0]=v;
            var first=b.Render();
            b.marks[0]=v with{Style=v.Style with{Outline=2}};
            var data=Pixels(b.Render());
            int pink=0;
            for(int i=0;i<data.Length;i+=4)if(data[i]==104&&data[i+1]==39&&data[i+2]==238&&data[i+3]==255)pink++;
            Test("outline."+kind,pink>40&&!Same(first,b.Render()),kind+" 实际文字轮廓色像素 "+pink);
        }
    }
}
