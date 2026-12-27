using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
namespace PrismSnap;
internal sealed partial class CaptureOverlay
{
    bool cornerMode,pointMode,skipHints,scrollReady,manualScroll,ctrlDown;
    bool wholeWindow,previewWindow,parentKeyHeld;
    bool WindowMode=>mode is "window" or "multi";
    bool IncludeParent=>WindowMode?wholeWindow:(ModifierKeys&Keys.Shift)!=0;
    bool CtrlHeld=>ctrlDown||(ModifierKeys&Keys.Control)!=0;
    bool IsBox=>mode is "rect" or "pin";
    internal BitmapSource? PastedImage;
    bool FixedDialog()
    {
        if(Snip.ChooseFixed==null)return false;
        var next=Snip.ChooseFixed(fixedSize);
        if(next.HasValue)
        {
            fixedSize=new Size(Clamp(next.Value.Width,1,desktop.Width),Clamp(next.Value.Height,1,desktop.Height));
            RefreshArea();
        }
        return true;
    }
    void SetPoint()
    {
        if(stroke.Count==0||stroke[^1]!=mouse)stroke.Add(mouse);
        pointMode=true;Invalidate();
    }
    void ToCursor(Point next)
    {
        var p=new Point(Clamp(next.X,0,desktop.Width-1),Clamp(next.Y,0,desktop.Height-1));
        Track(p);
        if(IsHandleCreated&&Visible&&ContainsFocus)Cursor.Position=Absolute(p);
    }
    void FirstCorner(){cornerMode=true;adjusted=false;origin=mouse;area=Box(origin,mouse);RefreshArea();}
    void OtherCorner()
    {
        var prev=origin;origin=mouse;ToCursor(prev);
    }
    bool PathKeys(KeyEventArgs e)
    {
        if(WindowMode&&e.KeyCode==Keys.Tab){if(!parentKeyHeld){parentKeyHeld=true;wholeWindow=!wholeWindow;RefreshArea();}return true;}
        if(WindowMode&&e.KeyCode is Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey){previewWindow=true;Invalidate();return true;}
        if(e.KeyCode==Keys.F1){skipHints=!skipHints;Invalidate();return true;}
        if(e.KeyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey){
            if(!ctrlDown&&mode=="fixed")FixedDialog();
            ctrlDown=true;RefreshArea();return true;
        }
        if(mode=="pin"&&e.Control&&e.KeyCode==Keys.V)
        {
            try{PastedImage=Snip.PasteForPin?.Invoke();}catch{}
            if(PastedImage!=null)Close();
            return true;
        }
        if(e.KeyCode==Keys.Tab&&IsBox&&cornerMode){OtherCorner();return true;}
        if(e.KeyCode==Keys.Tab&&adjusted&&IsBox)
        {
            origin=new Point(area.Right-1,area.Bottom-1);cornerMode=true;adjusted=false;ToCursor(area.Location);return true;
        }
        if(e.KeyCode is Keys.Enter or Keys.Space&&IsBox)
        {
            if(mode=="pin"&&CtrlHeld&&!cornerMode){Confirm();return true;}
            if(adjusted||cornerMode||dragging)Confirm();else FirstCorner();
            return true;
        }
        if(mode=="scroll"&&scrollReady&&e.KeyCode is Keys.Space or Keys.Enter){
            manualScroll=e.KeyCode==Keys.Space||e.Control;Confirm();return true;
        }
        if(mode=="free")
        {
            if(e.KeyCode==Keys.Space){SetPoint();return true;}
            if(e.KeyCode==Keys.Enter){if(stroke.Count>=3)Confirm();return true;}
            if(e.KeyCode==Keys.Back||e.Control&&e.KeyCode==Keys.Z){
                if(pointMode&&stroke.Count>0){stroke.RemoveAt(stroke.Count-1);pointMode=stroke.Count>0;Invalidate();return true;}
            }
        }
        if(e.KeyCode==Keys.Back||e.Control&&e.KeyCode==Keys.Z)cornerMode=pointMode=scrollReady=false;
        if(mode=="fixed"&&e.Shift&&e.KeyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right){
            int step=e.Control?10:1;
            int w=fixedSize.Width+(e.KeyCode==Keys.Left?-step:e.KeyCode==Keys.Right?step:0);
            int h=fixedSize.Height+(e.KeyCode==Keys.Up?-step:e.KeyCode==Keys.Down?step:0);
            fixedSize=new Size(Clamp(w,1,desktop.Width),Clamp(h,1,desktop.Height));RefreshArea();return true;
        }
        if(mode=="fixed"&&e.KeyCode==Keys.F2){FixedDialog();return true;}
        return false;
    }
    bool PathDown(MouseEventArgs e)
    {
        if(mode=="scroll"&&scrollReady){
            if(area.Contains(mouse)){manualScroll=CtrlHeld;Confirm();return true;}
            adjusted=scrollReady=false;
        }
        if(mode=="free"&&pointMode){
            if(e.Clicks>1){SetPoint();if(stroke.Count>=3)Confirm();return true;}
            if(stroke.Count>2&&Distance(mouse,stroke[0])<=Math.Max(3,S(4))){Confirm();return true;}
            SetPoint();return true;
        }
        if(mode=="window"&&(CtrlHeld||pieces.Count>0)){
            if(!pieces.Remove(area))pieces.Add(area);
            Invalidate();return true;
        }
        if(mode=="pin"&&CtrlHeld&&!cornerMode){Confirm();return true;}
        if(IsBox&&cornerMode)
        {
            if(CtrlHeld){adjusted=true;cornerMode=false;Invalidate();}
            else Confirm();
            return true;
        }
        return false;
    }
    bool PathUp()
    {
        if(mode=="free"&&stroke.Count<3){pointMode=true;Invalidate();return true;}
        if(IsBox&&mouse==origin&&!CtrlHeld){FirstCorner();return true;}
        if(IsBox&&CtrlHeld){adjusted=true;Invalidate();return true;}
        if(mode=="scroll"&&CtrlHeld){adjusted=scrollReady=true;Invalidate();return true;}
        return false;
    }
    void DrawPathGuide(Graphics g,Pen line)
    {
        if(mode=="free"&&pointMode&&stroke.Count>0)
        {
            using var dash=new Pen(mint,Math.Max(1,S(1))){DashStyle=DashStyle.Dash};
            if(stroke.Count>=2)g.DrawLines(line,stroke.ToArray());
            g.DrawLine(line,stroke[^1],mouse);
            if(stroke.Count>1)g.DrawLine(dash,mouse,stroke[0]);
            int r=Math.Max(2,S(3));
            using var fill=new SolidBrush(mint);
            foreach(var p in stroke)g.FillEllipse(fill,p.X-r,p.Y-r,r*2,r*2);
        }
    }
}
