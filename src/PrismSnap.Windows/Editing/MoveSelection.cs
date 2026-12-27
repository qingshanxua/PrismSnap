using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    sealed record Cutout(BitmapSource Image,Geometry Shape,Rect Start,bool Copy);
    Cutout? movingContent;
    bool rightArm,rightMoving;
    Point rightPoint;
    Vector rightOrigin;
    bool temporarySelection;
    static bool WantZoom(bool defaultZoom,ModifierKeys keys)=>keys.HasFlag(ModifierKeys.Shift)||keys.HasFlag(ModifierKeys.Control)!=defaultZoom;
    void NudgeArea(Vector v,bool resize)
    {
        if(!HasSelection)return;
        dragBox=Selected;dragShape=mask;edge=resize?4:8;AlterArea(v);edge=-1;
    }
    void PrepareContent(bool copy)
    {
        if(!HasSelection||videoPlate!=null)return;
        movingContent=new(Render(),Region,Selected,copy);
    }
    private void PaintTransfer(DrawingContext dc,Cutout part)
    {
        if(!part.Copy)dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(Page),part.Shape));
        dc.DrawImage(part.Image,Page);
        if(!part.Copy)dc.Pop();
        var v=Selected.TopLeft-part.Start.TopLeft;
        dc.PushTransform(new TranslateTransform(v.X,v.Y));dc.PushClip(part.Shape);dc.DrawImage(part.Image,Page);dc.Pop();dc.Pop();
    }
    void TransferNow()
    {
        if(movingContent is not {} part)return;
        var r=Selected;var shape=mask;
        movingContent=null;
        if(part.Start==r)return;
        var rendered=Raster(W,H,dc=>PaintTransfer(dc,part));
        Replace(rendered);SetArea(r,shape);
    }
    void StartRight(object sender,MouseButtonEventArgs e)
    {
        if(pressed||draft!=null){Cancel();e.Handled=true;return;}
        rightPoint=ReadPoint(e,scroll);rightOrigin=new Vector(scroll.HorizontalOffset,scroll.VerticalOffset);
        rightArm=true;rightMoving=false;if(inputOverride==null)view.CaptureMouse();e.Handled=true;
    }
    bool MoveRight(MouseEventArgs e)
    {
        if(!rightArm)return false;
        var d=ReadPoint(e,scroll)-rightPoint;
        if(!rightMoving&&d.Length<SystemParameters.MinimumHorizontalDragDistance)return true;
        rightMoving=true;view.Cursor=Cursors.Hand;
        if(Window.GetWindow(this) is Desk desk&&desk.OverWorkspace(ReadPoint(e,desk))!=null){view.Cursor=Cursors.UpArrow;return true;}
        scroll.ScrollToHorizontalOffset(rightOrigin.X-d.X);scroll.ScrollToVerticalOffset(rightOrigin.Y-d.Y);return true;
    }
    Action? afterReleaseInTest;
    void EndRight(object sender,MouseButtonEventArgs e)
    {
        if(!rightArm)return;
        // Releasing capture can synchronously clear rightMoving in LostMouseCapture.
        bool dragged=rightMoving;
        rightArm=rightMoving=false;
        view.ReleaseMouseCapture();
        if(inputOverride!=null)afterReleaseInTest?.Invoke();
        view.Cursor=Cursors.Arrow;e.Handled=true;
        if(!dragged){Right(sender,e);return;}
        if(Window.GetWindow(this) is Desk desk&&desk.OverWorkspace(ReadPoint(e,desk)) is {} name)
            desk.Transfer(name,false,PointerModifiers.HasFlag(ModifierKeys.Control));
    }

    internal static void MoveProof(string folder)
    {
        using var log=new StreamWriter(Path.Combine(folder,"movement.tsv")){AutoFlush=true};
        void Check(string id,bool good){log.WriteLine(id+"\t"+(good?"PASS":"FAIL"));if(!good)throw new InvalidDataException(id);}
        var data=Images.Draw(160,90,d=>d.DrawRectangle(Brushes.Red,null,new Rect(10,10,40,30)),Brushes.Blue);
        var src=Pixels(data);
        foreach(bool copy in new[]{false,true})foreach(bool oval in new[]{false,true})
        {
            var a=new Artboard(data);var selected=new Rect(10,10,40,30);
            a.SetArea(selected,oval?new EllipseGeometry(selected):null);
            a.PrepareContent(copy);
            a.NudgeArea(new Vector(76,29),false);a.TransferNow();
            string id=(copy?"copy":"move")+(oval?".oval":".rect");
            var result=Pixels(a.Render());
            bool Red(int x,int y)=>result[(y*160+x)*4+2]==255;
            Check(id+".target",Red(106,54)&&Red(86,39)!=oval&&a.Selected==new Rect(86,39,40,30));
            Check(id+".source",Red(30,25)==copy&&result[(25*160+30)*4+3]==(copy?255:0));
            a.Run("undo");Check(id+".undo",Pixels(a.Render()).SequenceEqual(src));
            a.Run("redo");Check(id+".redo",Pixels(a.Render()).SequenceEqual(result));
        }
        var frame=new Artboard(data);frame.SetArea(new Rect(50,20,60,36));
        frame.NudgeArea(new Vector(-1,0),false);Check("nudge.move",frame.Selected==new Rect(49,20,60,36)&&!frame.Dirty);
        frame.NudgeArea(new Vector(0,1),true);Check("nudge.resize",frame.Selected==new Rect(49,20,60,37)&&!frame.Dirty);
        frame.NudgeArea(new Vector(500,0),true);Check("nudge.clamp",frame.Selected.Right==160);
        frame.Run("move");Check("selection.cancel",!frame.HasArea);
        Check("mouse.wheel.zoom",WantZoom(true,ModifierKeys.None)&&!WantZoom(true,ModifierKeys.Control)&&WantZoom(true,ModifierKeys.Shift));
        Check("mouse.wheel.scroll",!WantZoom(false,ModifierKeys.None)&&WantZoom(false,ModifierKeys.Control)&&WantZoom(false,ModifierKeys.Shift));
    }
}
