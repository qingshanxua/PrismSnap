using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using static PrismSnap.DialogProof;
namespace PrismSnap;

public partial class Artboard
{
    internal static void HandleProof(string folder)
    {
        var dir=Directory.CreateDirectory(Path.Combine(folder,"grips")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"handles.tsv")){AutoFlush=true};
        void Test(string id,bool pass,string note){
            log.WriteLine($"handle.{id}\t{(pass?"PASS":"FAIL")}\t{note}");
            if(!pass)throw new InvalidDataException(id+" "+note);
        }
        static bool Near(Point a,Point z)=>(a-z).Length<1e-5;
        var b=new Artboard(Raster(600,400,_=>{})){testing=true,auto=false,zoom=1};
        void Event(RoutedEvent evt,Point p){
            b.inputOverride=p;
            try{
                MouseEventArgs e=evt==Mouse.MouseMoveEvent?new MouseEventArgs(Mouse.PrimaryDevice,0):new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left);
                e.RoutedEvent=evt;b.view.RaiseEvent(e);
            }finally{b.inputOverride=null;}
        }
        void Move(Point a,Point z){
            Event(Mouse.MouseDownEvent,a);Event(Mouse.MouseMoveEvent,z);Event(Mouse.MouseUpEvent,z);
        }
        Point At(Mark m,int n)=>b.ObjectHandles(m).Single(e=>e.Index==n).Position;
        var original=new Mark{Kind="rect",Ink="#166C9F",A=new(190,164),B=new(410,236),Solid=true,Line=2,
                               Style=new(){Rotation=90,Radius=0}};
        b.Add(original);
        Test("hit",b.Hit(new(300,115))==0&&b.Hit(new(212,200))==-1&&b.Hit(new(300,200))==0,"90° 后命中竖条，原来的水平条空白位置不再选中");
        Test("real",Near(At(original,0),new(336,90))&&Near(At(original,6),new(264,90))&&Near(At(original,4),new(264,310)),
            "旋转后按独立坐标核对三个角的位置");
        SavePreview(b.Render(),Path.Combine(dir,"rotated.png"));
        int j=0;
        foreach(int angle in new[]{0,32,90,-147})
        foreach(bool mx in new[]{false,true})
        foreach(bool my in new[]{false,true}){
            var item=original with{Style=original.Style with{MirrorX=mx,MirrorY=my,Rotation=angle}};
            var matrix=ObjectMatrix(item);
            var c=Center(item.Box);
            bool all=true;
            for(int i=0;i<8;i++){
                b.marks[0]=item;
                int opposite=(i+4)%8;
                var before=At(item,i);var fixedPt=At(item,opposite);
                var next=before+(before-c)*.22;
                all&=b.ObjectHandle(before)==i;Move(before,next);
                var result=b.marks[0];
                all&=Near(At(result,i),next)&&Near(At(result,opposite),fixedPt);
            }
            Test("scale"+(++j),all,$"{angle}°，水平镜像 {mx}，垂直镜像 {my}。拖动八个控制点，逐个检查目标点和对侧固定点");
        }
        b.marks[0]=original with{Style=new()};
        var turn=At(b.Active!,8);
        var center=Center(original.Box);var spin=new RotateTransform(37,center.X,center.Y);
        Event(Mouse.MouseDownEvent,turn);Event(Mouse.MouseMoveEvent,spin.Transform(turn));
        Test("rotatePreview",b.draft?.Style.Rotation==37&&b.Active!.Style.Rotation==0,"旋转拖动预览与对象分离");
        b.Cancel();Test("cancel",b.draft==null&&b.Active!.Style.Rotation==0&&b.objectGrip==-1,"取消后原角度、对象与手柄不变");
        Move(turn,spin.Transform(turn));
        Test("commit",b.Active!.Style.Rotation==37&&Center(b.Active.Box)==center,"按鼠标方向旋转 37°，原中心不变");
        b.Run("undo");Test("undo",b.marks[0].Style.Rotation==0,"撤销旋转");
        b.Run("redo");Test("redo",b.marks[0].Style.Rotation==37,"重做旋转");
        b.SelectMark(0);
        Test("snap",DragObject(original,8,turn,spin.Transform(turn),true).Style.Rotation==120,"Shift 按 15° 量化旋转");
        var text=Relayout(original with{Kind="curved",Text="棱镜 · 编辑",Size=32,Style=new(){Rotation=-23}});
        b.marks[0]=text;var corner=At(text,2);var oppositeText=At(text,6);
        Move(corner,corner+(oppositeText-corner)*.25);
        Test("text",b.marks[0].Size==24&&Near(At(b.marks[0],6),oppositeText),"旋转弧形文字等比缩小 25%，对侧锚点保留");
        foreach(var kind in new[]{"line","arrow","elbow","wave"}){
            var line=original with{Kind=kind,Style=new(){Rotation=-34,MirrorX=true}};
            b.marks[0]=line;
            var a=At(line,9);var z=At(line,10);var a2=a+new Vector(-52,31);var z2=z+new Vector(20,17);
            Move(a,a2);var mid=b.marks[0];
            Move(z,z2);var end=b.marks[0];
            Test("end."+kind,Near(At(mid,9),a2)&&Near(At(mid,10),z)&&Near(At(end,9),a2)&&Near(At(end,10),z2),
                kind+" 旋转和镜像后先后移动两端，另一个端点都保持原位");
        }
        var second=original with{A=new(55,142),B=new(169,250),Style=new(){Rotation=-29}};
        b.marks[0]=original;b.Add(second);b.SelectMark(0);b.ToggleMark(1);
        b.TransformGroup("left");
        Test("align",Math.Abs(VisualBox(b.marks[1]).Left-264)<.001,"按旋转后的画面左边缘进行跨对象对齐");
        b.marks[1]=second;
        var offset=new Vector(40,42);
        Event(Mouse.MouseDownEvent,center);Event(Mouse.MouseMoveEvent,center+offset);
        Test("groupPreview",b.LiveMark(1).A==second.A+offset&&b.marks[1]==second,"多选位移时所有选中对象同步预览");
        Event(Mouse.MouseUpEvent,center+offset);
        Test("group",b.marks[0].A==original.A+offset&&b.marks[1].A==second.A+offset,"多选拖动同步提交");
        var prev=b.marks[1];var grip=At(b.marks[0],4);
        Move(grip,grip+new Vector(-18,26));
        Test("keep",b.marks[1]==prev&&Near(At(b.marks[0],4),grip+new Vector(-18,26)),"单独调整主对象不拖动其他选中对象");
        SavePreview(Raster(600,400,dc=>b.Paint(dc,true)),Path.Combine(dir,"live.png"));
        SavePreview(b.Render(),Path.Combine(dir,"final.png"));
        var file=Path.Combine(dir,"transformed.prism");b.SaveProject(file);
        var reload=LoadProject(file);
        Test("reload",Same(reload.Render(),b.Render())&&reload.marks.SequenceEqual(b.marks),"工程重新打开后坐标、角度与全部像素一致");
    }
}
