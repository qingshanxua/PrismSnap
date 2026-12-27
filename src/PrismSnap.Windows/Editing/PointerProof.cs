using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;
namespace PrismSnap;

public partial class Artboard
{
    private void PointEvent(RoutedEvent route,Point at,ModifierKeys mods=ModifierKeys.None,int clicks=1)
    {
        bool right=route==PreviewMouseRightButtonDownEvent||route==PreviewMouseRightButtonUpEvent;
        if(!App.Testing)throw new InvalidOperationException();
        inputOverride=at;pointerOverride=mods;clicksOverride=clicks;
        try{
            MouseEventArgs e=route==Mouse.MouseMoveEvent?new MouseEventArgs(Mouse.PrimaryDevice,0):
                new MouseButtonEventArgs(Mouse.PrimaryDevice,0,right?MouseButton.Right:MouseButton.Left);
            e.RoutedEvent=route;view.RaiseEvent(e);
        }finally{inputOverride=null;pointerOverride=ModifierKeys.None;clicksOverride=null;}
    }
    private void PathProof(Point a,Point z,ModifierKeys keys)
    {
        PointEvent(Mouse.MouseDownEvent,a,keys);
        PointEvent(Mouse.MouseMoveEvent,a+(z-a)*.5,keys);
        PointEvent(Mouse.MouseMoveEvent,z,keys);
        PointEvent(Mouse.MouseUpEvent,z,keys);
    }
    internal static void PointerProof(string dir,Action<string,bool,string> test)
    {
        var picture=Images.Draw(300,180,dc=>dc.DrawRectangle(Brushes.Red,null,new Rect(20,30,60,40)),Brushes.Blue);
        const ModifierKeys ctrl=ModifierKeys.Control,alt=ModifierKeys.Alt,shift=ModifierKeys.Shift,none=ModifierKeys.None;
        Artboard Create(string kind){
            var b=new Artboard(picture){testing=true,auto=false,zoom=1};
            b.Configure(new(){FirstTool=kind,MoveRequiresAlt=true},true);
            return b;
        }
        void Check(string id,bool ok,string text)=>test("pointer."+id,ok,text);
        foreach(var (id,keys) in new[]{("move",none),("copy",ctrl),("border",alt),("both",ctrl|alt)}){
            var b=Create("selectrect");
            b.PathProof(new(20,30),new(80,70),none);
            b.PathProof(new(47,52),new(193,112),keys);
            var actual=b.Render();
            bool border=keys.HasFlag(alt);
            var expected=Images.Draw(300,180,dc=>{
                dc.DrawRectangle(Brushes.Blue,null,new Rect(0,0,300,30));
                dc.DrawRectangle(Brushes.Blue,null,new Rect(0,30,20,40));
                dc.DrawRectangle(Brushes.Blue,null,new Rect(80,30,220,40));
                dc.DrawRectangle(Brushes.Blue,null,new Rect(0,70,300,110));
                if(keys!=none)dc.DrawRectangle(Brushes.Red,null,new Rect(20,30,60,40));
                if(!border)dc.DrawRectangle(Brushes.Red,null,new Rect(166,90,60,40));
            });
            Images.Save(Path.Combine(dir,"drag-"+id+".png"),actual);
            Check(id,b.Selected==new Rect(166,90,60,40)&&Same(actual,expected)&&!b.pressed&&b.movingContent==null,
                (id switch{"move"=>"普通拖动剪移像素","copy"=>"Ctrl 拖动复制像素","border"=>"Alt 拖动只移选框",_=>"Ctrl+Alt 拖动保留原图"})+"，逐像素核对 300 × 180 结果");
            if(!border){b.Run("undo");Check(id+"Undo",Same(b.Render(),picture),"撤销拖动，所有像素恢复");}
        }
        var select=Create("selectrect");
        select.PathProof(new(20,30),new(80,70),none);
        select.PathProof(new(140,80),new(200,120),shift);
        Check("islands",select.Region.FillContains(new Point(55,50))&&select.Region.FillContains(new Point(155,100))&&!select.Region.FillContains(new Point(110,80))
            &&Math.Abs(select.Region.GetArea()-4800)<.1,"Shift 追加第二个选区，两部分合计 4800 像素，中间未选中");
        var pan=Create("pan");
        pan.PathProof(new(20,30),new(80,70),ctrl);
        Check("pan",pan.tool=="pan"&&!pan.temporarySelection&&pan.Selected==new Rect(20,30,60,40),
            "平移模式按住 Ctrl 框选，松开鼠标后仍是平移工具");
        var crop=Create("move");
        crop.PathProof(new(20,30),new(80,70),none);
        crop.PointEvent(Mouse.MouseDownEvent,new(50,52),none,2);
        Check("double",crop.W==60&&crop.H==40&&Same(crop.Render(),Images.Draw(60,40,_=>{},Brushes.Red)),"双击选区内部裁到红色区域，60 × 40 像素");
        foreach(var id in new[]{"line","arrow","wave","pen","marker","bracket","eraser"}){
            var b=Create(id);
            bool aligned=true;
            for(int axis=0;axis<2;axis++){
                var a=new Point(50,50);
                var tip=axis==0?new Point(170,83):new Point(88,152);
                b.PointEvent(Mouse.MouseDownEvent,a,ctrl);
                b.PointEvent(Mouse.MouseMoveEvent,tip,ctrl);
                if(b.draft==null)throw new InvalidDataException("no draft "+id);
                var d=b.draft;
                if(id=="bracket")aligned&=d.Style.HorizontalBracket==(axis==0)&&Math.Abs(axis==0?d.B.Y-69.2:d.B.X-66.32)<.01;
                else if(d.Path is {Count:>0} pts)aligned&=pts.All(p=>axis==0?p.Y==50:p.X==50)&&pts.Count>=2;
                else aligned&=d.B==(axis==0?new Point(170,50):new Point(50,152));
                b.PointEvent(Mouse.MouseUpEvent,tip,ctrl);
            }
            Check("straight."+id,aligned&&!Same(b.Render(),picture),"Ctrl 拖动 "+id+" 分别约束到水平、竖直并提交");
        }
        var clone=Create("clone");
        clone.PointEvent(Mouse.MouseDownEvent,new(52,51),ctrl);
        clone.PointEvent(Mouse.MouseDownEvent,new(55,51),ctrl);
        clone.PathProof(new(170,122),new(171,122),none);
        var result=Pixels(clone.Render());
        Check("sample",result[(122*300+170)*4+2]==255&&clone.clonePoint==new Point(55,51),"先后两次按 Ctrl 取样，再拖动绘制红色像素");
    }
}

public partial class Artboard
{
    internal int RightDragProof(Point a,Point z,ModifierKeys m,bool lost=false)
    {
        if(!App.Testing)throw new InvalidOperationException();
        int count=0;
        void Lose(){
            count++;
            view.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.LostMouseCaptureEvent});
        }
        try{
            afterReleaseInTest=Lose;
            PointEvent(PreviewMouseRightButtonDownEvent,a,m);
            PointEvent(Mouse.MouseMoveEvent,z,m);
            if(!rightArm||!rightMoving)throw new InvalidDataException("right drag not armed");
            if(lost)Lose();
            PointEvent(PreviewMouseRightButtonUpEvent,z,m);
            if(rightArm||rightMoving)throw new InvalidDataException("right drag still armed");
            return count;
        }finally{afterReleaseInTest=null;}
    }
    internal void PanProof(Desk w,Action<string,bool,string> check)
    {
        SetZoom(10);w.UpdateLayout();
        scroll.ScrollToHorizontalOffset(60);scroll.ScrollToVerticalOffset(70);w.UpdateLayout();
        int n=RightDragProof(new(500,440),new(465,390),ModifierKeys.None);w.UpdateLayout();
        check("pointer.rightPan",n==1&&Math.Abs(scroll.HorizontalOffset-95)<1.01&&Math.Abs(scroll.VerticalOffset-120)<1.01,
            $"右键平移 35 × 50，实际滚动位置 ({scroll.HorizontalOffset:N1}, {scroll.VerticalOffset:N1})，没有弹出菜单");
        Fit();
    }
}
internal sealed partial class Desk
{
    internal void CheckRightTransfer(Action<string,bool,string> check)
    {
        var current=Current!;var art=current.Editor;
        var start=new Point(490,355);
        var places=P.Spaces.Keys.ToArray();
        var dest=places[2];var count=Docs.Count;
        Point Target(){
            UpdateLayout();
            var target=workStrip.Children.OfType<Button>().Single(x=>Equals(x.DataContext,dest));
            return target.TranslatePoint(new Point(target.ActualWidth/2,target.ActualHeight/2),this);
        }
        P.FollowSpace=false;P.RightDrag=true;
        var pos=Target();
        check("pointer.rightHit",OverWorkspace(pos)==dest,"按工作区栏上第三个按钮的实际位置核对落点");
        art.PanProof(this,check);
        check("pointer.rightCancel",art.RightDragProof(start,pos,ModifierKeys.None,true)==1&&Docs.Count==count&&Current==current&&current.Space==places[0],
            "右键移动到工作区后先失去捕获，晚到的松开事件不应提交");
        P.RightDrag=false;
        check("pointer.rightDisabled",art.RightDragProof(start,pos,ModifierKeys.None)==1&&Docs.Count==count&&Current==current&&current.Space==places[0],
            "禁用右键转移时原稿不移动");
        P.RightDrag=true;
        check("pointer.rightCopy",art.RightDragProof(start,pos,ModifierKeys.Control)==1&&Docs.Count==count+1&&Current==current&&current.Space==places[0]&&
            Docs[^1].Space==dest&&Docs[^1].Path==null&&Same(art.Render(),Docs[^1].Editor.Render()),"右键拖向第三工作区，松开时按住 Ctrl，复制到新位置并保留当前标签");
        P.FollowSpace=true;
        check("pointer.rightMove",art.RightDragProof(start,Target(),ModifierKeys.None)==1&&current.Space==dest&&Current==current&&P.Space==dest&&Docs.Count==count+1,
            "右键拖动并松开时触发失去捕获，仍移动原稿并切换到目标工作区");
    }
}
