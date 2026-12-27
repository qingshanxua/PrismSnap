using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Reflection;
namespace PrismSnap;
partial class Test {
    static void SelectionTests()
    {
        using var bmp = new Bitmap(640,420,PixelFormat.Format32bppRgb);
        using var g=Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(133,57,74));
        Rectangle bounds = new Rectangle(-110,42,640,420);
        CaptureOverlay Make(string mode) => new CaptureOverlay(mode,bmp,bounds,new Size(240,130));
        void Down(CaptureOverlay f,int x,int y)=>Call(f,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
        void Drag(CaptureOverlay f,int x,int y)=>Call(f,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
        void Up(CaptureOverlay f,int x,int y)=>Call(f,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
        using(var f=Make("rect")) {
           Down(f,432,193); Drag(f,121,55); Up(f,121,55);
           Check(f.Result?.Area==new Rectangle(11,97,312,139),"reverse rectangle drag with offset");
        }
        using(var f=Make("rect")) {
           Down(f,105,23); Up(f,105,23);Down(f,105,23);
           Check(f.Result?.Area==new Rectangle(-5,65,1,1),"1 pixel capture");
        }
        void Type(CaptureOverlay f,Keys k)=>Call(f,"OnKeyDown",new KeyEventArgs(k));
        void Lift(CaptureOverlay f,Keys k)=>Call(f,"OnKeyUp",new KeyEventArgs(k));
        void Tap(CaptureOverlay f,int x,int y){Down(f,x,y);Up(f,x,y);}
        var instruments=Snip.Instruments;Snip.Instruments=new(){PauseOnRepeat=true,ChooseLens=true};
        try{
            using(var picker=Make("picker")){
                Type(picker,Keys.Space);Check((int)Pick(picker,"zoom")! == 14,"picker space zoom");
                Type(picker,Keys.Add);Check((int)Pick(picker,"zoom")! == 15,"picker plus zoom");
                Type(picker,Keys.OemMinus);Check((int)Pick(picker,"zoom")! == 14,"picker minus zoom");
            }
            using(var magnifier=Make("magnifier")){
                Check(magnifier.WaitingForLens,"magnifier waits for selected position");Tap(magnifier,211,99);
                Check(!magnifier.WaitingForLens,"magnifier starts after tap");
                Check(magnifier.Retrigger("magnifier")&&magnifier.IsToolPaused,"magnifier hotkey pause");
                Drag(magnifier,320,170);Check((Point)Pick(magnifier,"mouse")! == new Point(211,99),"pause freezes cursor");
                Check(magnifier.Retrigger("magnifier")&&!magnifier.IsToolPaused,"magnifier hotkey resumes");
                Type(magnifier,Keys.N);Type(magnifier,Keys.S);Type(magnifier,Keys.Tab);Type(magnifier,Keys.H);Type(magnifier,Keys.B);
                Check(Snip.Instruments.Negative&&Snip.Instruments.Smooth&&Snip.Instruments.Shape==2&&Snip.Instruments.HalfHeight&&!Snip.Instruments.Border,"magnifier live controls");
            }
            using(var cross=Make("crosshair")){
                Type(cross,Keys.X);Type(cross,Keys.L);
                Check(Snip.Instruments.ScopeLines==0&&!Snip.Instruments.ScopeLens&&Snip.Instruments.Cross==3&&!Snip.Instruments.LensOnMeasure,"cycle guide lines and measuring lens independently");
                Check(!cross.Retrigger("ruler")&&!cross.IsToolPaused,"unrelated tool key ignored");
                Type(cross,Keys.P);Check(cross.IsToolPaused,"pause from overlay P");
                Tap(cross,70,47);Check(!cross.IsToolPaused,"click to resume tracking");
            }
            using(var rectangle=Make("rect")){
                Tap(rectangle,121,45);Call(rectangle,"OnMouseDown",new MouseEventArgs(MouseButtons.Middle,1,217,144,0));
                Check(rectangle.IsDisposed&&rectangle.Result==null,"middle click cancels capture");
            }
        }finally{Snip.Instruments=instruments;}
        using(var f=Make("rect")){
            Type(f,Keys.F1);Check((bool)Pick(f,"skipHints")!,"F1 hide instructions");Type(f,Keys.F1);Check(!(bool)Pick(f,"skipHints")!,"F1 show instructions");
            Tap(f,194,273);Drag(f,41,13);Check(f.Result==null,"first click waits for opposite corner");
            Down(f,41,13);Check(f.Result?.Area==new Rectangle(-69,55,154,261),"two-click corner crop");
        }
        using(var f=Make("rect")){
            Drag(f,147,25);Type(f,Keys.Space);Drag(f,400,141);Type(f,Keys.Tab);
            Check((Point)Pick(f,"mouse")! == new Point(147,25),"Tab opposite corner");
            Type(f,Keys.Left);Type(f,Keys.Down);Type(f,Keys.Enter);
            Check(f.Result?.Area==new Rectangle(36,68,255,116),"Space plus arrows and enter");
        }
        using(var f=Make("rect")){
            Down(f,25,35);Drag(f,124,134);Type(f,Keys.ControlKey);Up(f,124,134);Lift(f,Keys.ControlKey);
            Type(f,Keys.Control|Keys.Right);Type(f,Keys.Shift|Keys.Up);Type(f,Keys.Enter);
            Check(f.Result?.Area==new Rectangle(-75,77,100,99),"Ctrl adjust position and Shift adjust height");
        }
        using(var f=Make("free")){
            Tap(f,13,13);Tap(f,112,14);Drag(f,75,25);Type(f,Keys.Space);Type(f,Keys.Back);Tap(f,13,92);Type(f,Keys.Enter);
            Check(f.Result?.Outline?.Length==3&&f.Result?.Area==new Rectangle(-97,55,100,80),"freehand point mode accepts, removes and closes");
        }
        using(var f=Make("free")){
            Tap(f,10,10);Tap(f,268,11);Tap(f,218,164);
            Call(f,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,2,218,164,0));
            Check(f.Result?.Outline?.Length==3,"freehand double click closes");
        }
        Rectangle Hit(Point pt,bool whole)=>pt.X<100?new Rectangle(-90,70,172,151):new Rectangle(126,99,202,86);
        using(var f=new CaptureOverlay("window",bmp,bounds,Size.Empty,Hit)){
            Type(f,Keys.ControlKey);Tap(f,74,66);Tap(f,323,90);Lift(f,Keys.ControlKey);Type(f,Keys.Enter);
            Check(f.Result?.Area==new Rectangle(-90,70,418,151)&&f.Result?.Islands?.Length==2,"Ctrl multi-window union with negative origin");
        }
        using(var f=new CaptureOverlay("window",bmp,bounds,Size.Empty,Hit)){
            Down(f,74,66);Check(f.Result?.Area==new Rectangle(-90,70,172,151)&&f.Result?.Islands==null,"single object selection");
        }
        using(var f=new CaptureOverlay("multi",bmp,bounds,Size.Empty,Hit)){
            Tap(f,74,66);Tap(f,323,90);Tap(f,74,66);Type(f,Keys.Enter);
            Check(f.Result?.Islands?.Length==1&&f.Result?.Area==new Rectangle(126,99,202,86),"toggle captured objects");
        }
        using(var f=new CaptureOverlay("pin",bmp,bounds,Size.Empty,Hit)){
            Type(f,Keys.ControlKey);Down(f,74,66);
            Check(f.Result?.Area==new Rectangle(-90,70,172,151),"pin Ctrl window");
        }
        using(var f=Make("pin")){
            Snip.PasteForPin=()=>Snip.Convert(bmp);Type(f,Keys.Control|Keys.V);Snip.PasteForPin=null;
            Check(f.Result==null&&f.PastedImage?.PixelWidth==640,"pin clipboard callback");
        }
        using(var f=Make("fixed")){
            Snip.ChooseFixed=_=>new Size(135,125);Type(f,Keys.ControlKey);Lift(f,Keys.ControlKey);Snip.ChooseFixed=null;
            Type(f,Keys.Shift|Keys.Left);Type(f,Keys.Shift|Keys.Down);Down(f,243,180);
            Check(f.Result?.Area.Size==new Size(134,126),"fixed size custom and keyboard");
        }
        using(var f=Make("fixed")){
            Snip.ChooseFixed=_=>new Size(82,71);Call(f,"OnMouseDown",new MouseEventArgs(MouseButtons.Right,1,250,195,0));Snip.ChooseFixed=null;
            Down(f,250,195);Check(f.Result?.Area.Size==new Size(82,71),"fixed size right-click preset");
        }
        foreach(bool byHand in new[]{true,false})using(var f=Make("scroll")){
            Type(f,Keys.ControlKey);Down(f,60,80);Drag(f,390,300);Up(f,390,300);Lift(f,Keys.ControlKey);
            Check(f.Result==null,"scroll area waits for confirmation "+byHand);
            if(byHand)Type(f,Keys.Space);else Down(f,110,180);
            Check(f.Result?.Manual==byHand&&f.Result?.Area==new Rectangle(-50,122,331,221),"confirm scroll mode "+byHand);
        }
        using(var f=Make("fixed")) {
           Down(f,24,389);
           Check(f.Result?.Area==new Rectangle(-110,332,240,130),"fixed-size clamp");
        }
        using(var f=Make("free")) {
           Down(f,10,15); Drag(f,37,182); Drag(f,288,65); Up(f,267,18);
           Check(f.Result?.Outline?.Length==4 && f.Result?.Area==new Rectangle(-100,57,279,168),"freehand drag");
        }
        using(var f=Make("scroll")) {
           Down(f,82,33); Drag(f,433,312); Up(f,433,312);
           Check(f.Result?.Area==new Rectangle(-28,75,352,280),"automatic scroll region");
        }
        using(var f=Make("picker")) {
           Down(f,521,87);
           Check(f.ClipboardResult=="#85394A","picker formatting");
        }
        using(var f=Make("angle")) {
           Down(f,100,100); Drag(f,200,100); Up(f,200,100); Down(f,100,200); Up(f,100,200);
           var text=(string)Call(f,"MeasureText")!;
           Check(text.EndsWith("90.0°"),"angle "+text);
        }
        using(var f=Make("ruler")) {
           Down(f,102,107); Drag(f,302,107); Up(f,302,107);
           var text=(string)Call(f,"MeasureText")!;
           Check(text.StartsWith("200 px"),"ruler "+text);
        }
        using(var f=Make("focus")) {
           Down(f,40,50); Drag(f,301,190); Up(f,301,190);
           Check((bool)Pick(f,"pinnedFocus")!,"fixed focus rectangle");
        }
    }
}

