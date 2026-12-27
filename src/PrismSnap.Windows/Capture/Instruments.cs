using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace PrismSnap;
internal sealed class Instruments
{
    public double Magnification{get;set;}=3;
    public int Diameter{get;set;}=320;
    public int Shape{get;set;}=1;
    public int Cross{get;set;}=3;
    public bool ThinGuide{get;set;}
    public bool Border{get;set;}=true;
    // Keep the crosshair separate from the loupe and ruler. A zero loupe diameter
    // means full monitor. Store sizes as numbers so translations never affect them.
    internal static readonly int[] GlassSizes={100,200,240,300,320,400,480,500,600,700,800,900,0};
    internal static readonly int[] ScopeSizes={240,320,400,480};
    public double ScopeZoom{get;set;}=4;
    public int ScopeSize{get;set;}=240;
    public int ScopeLines{get;set;}=3;
    public bool ScopeLens{get;set;}=true;
    public bool ScopeThin{get;set;}=true;
    public bool ScopeCursor{get;set;}
    public bool ScopeSmooth{get;set;}
    public bool Smooth{get;set;}
    public bool Negative{get;set;}
    public bool HalfHeight{get;set;}
    public bool ShowCursor{get;set;}
    public bool ShowHints{get;set;}=true;
    public bool LensOnMeasure{get;set;}
    public int FocusStyle{get;set;}
    public int FocusShade{get;set;}=72;
    public int RulerOpacity{get;set;}=88;
    public double RulerPpi{get;set;}
    public int RulerUnit{get;set;}
    public bool CopyMeasure{get;set;}
    internal Action<string>? Measured {get;set;}
    internal void CopyResult(string text)
    {
        if(Measured!=null){Measured(text);return;}
        try{Clipboard.SetDataObject(text,true,5,50);}catch(System.Runtime.InteropServices.ExternalException){}
    }
    public string LineColor{get;set;}="#52EDC4";
    public int CopyColor{get;set;}
    public bool Bgr{get;set;}
    public string HexPrefix{get;set;}="#";
    public string HexSuffix{get;set;}="";
    public string DecimalPrefix{get;set;}="";
    public string DecimalSuffix{get;set;}="";
    public string RgbPrefix{get;set;}="rgb(";
    public string RgbSuffix{get;set;}=")";
    public bool Lower{get;set;}
    public bool PauseOnRepeat{get;set;}
    public bool ChooseLens{get;set;}
    public bool LensArrowNudge{get;set;}=true;
    public bool LargePointer{get;set;}
    internal string FormatColor(Color c,int mode)
    {
        int a=Bgr?c.B:c.R,b=c.G,d=Bgr?c.R:c.B;
        int value=(a<<16)|(b<<8)|d;
        return mode switch {
            2=>RgbPrefix+$"{a}, {b}, {d}"+RgbSuffix,
            3=>DecimalPrefix+value.ToString(CultureInfo.InvariantCulture)+DecimalSuffix,
            4=>$"hsl({Math.Round(c.GetHue())}, {Math.Round(100*c.GetSaturation())}%, {Math.Round(100*c.GetBrightness())}%)",
            _=>HexPrefix+value.ToString(Lower?"x6":"X6",CultureInfo.InvariantCulture)+HexSuffix
        };
    }
    internal double DistanceUnit(double pixels,double ppi,int code)=>code switch{1=>pixels*2.54/ppi,2=>pixels/ppi,_=>pixels};
}
internal sealed partial class CaptureOverlay
{
    Instruments Settings=>Snip.Instruments;
    private bool rectangularMeasure;
    internal void RectangleMode()=>rectangularMeasure=true;
    private bool toolPaused,waitingForLens;
    internal bool IsToolPaused=>toolPaused;
    internal bool WaitingForLens=>waitingForLens;
    internal bool Retrigger(string cmd)
    {
        if(!IsUtility||cmd!=mode||IsDisposed)return false;
        if(!Settings.PauseOnRepeat||mode=="picker"){Close();return true;}
        toolPaused=!toolPaused;
        if(!toolPaused)Track(Relative(Cursor.Position));
        Invalidate();return true;
    }
    private float mag;
    private int shade,opacity;
    internal Color? PickedColor;
    private void SetupTools()
    {
        waitingForLens=Settings.ChooseLens&&mode=="magnifier";
        units=Math.Clamp(Settings.RulerUnit,0,2);
        double preferred=mode=="crosshair"?Settings.ScopeZoom:Settings.Magnification;
        mag=(float)Math.Clamp(double.IsFinite(preferred)?preferred:3,1.5,24);
        shade=Math.Clamp(Settings.FocusShade,30,100);opacity=Math.Clamp(Settings.RulerOpacity,40,100);
    }
    internal static Rectangle LensBounds(Rectangle view, Point pointer, int diameter, int shape, bool half, float scale)
    {
        // All measurements are monitor-relative device pixels. A lens must stay on
        // the monitor that contains the sampled pixel, including a monitor at x < 0.
        if(view.Width<1 || view.Height<1)return Rectangle.Empty;
        if(diameter==0)return view;
        int S(int d)=>(int)Math.Round(d*Math.Clamp(scale,1,8));
        int size=S(Math.Clamp(diameter,100,900));
        int w=shape==3?view.Width:Math.Min(size,view.Width);
        int h=Math.Min(view.Height,shape==3||half?size/2:Math.Min(w,size));
        static int Axis(int point,int min,int max,int span,int gap){
            if(max-point>=span+gap)return point+gap;
            if(point-min>=span+gap)return point-gap-span;
            return max-point>=point-min?max-span:min;
        }
        return new(Axis(pointer.X,view.Left,view.Right,w,S(28)),Axis(pointer.Y,view.Top,view.Bottom,h,S(25)),w,h);
    }

    private void GuideLines(Graphics g,Rectangle r,Point center,int style,bool thin,bool outline)
    {
        // Filled rectangles keep a one-device-pixel guide sharp even when the
        // drawing surface was previously used for anti-aliased annotation.
        g.SmoothingMode=SmoothingMode.None;
        g.PixelOffsetMode=PixelOffsetMode.None;
        void Lines(Color color,int thickness){
            using var ink=new SolidBrush(color);
            if(style is 1 or 3)g.FillRectangle(ink,r.Left,center.Y-thickness/2,r.Width,thickness);
            if(style is 2 or 3)g.FillRectangle(ink,center.X-thickness/2,r.Top,thickness,r.Height);
        }
        int width=thin?1:Math.Max(2,S(1.5f));
        if(outline&&!thin)Lines(ink,width+2);
        Lines(mint,width);
    }

    private void DrawSamplePointer(Graphics g,int x,int y)
    {
        // A pointer inside the magnified view should still indicate its sample when
        // the system's native cursor icon is transparent (pen and remote sessions).
        var state=g.Save();
        g.TranslateTransform(x+1,y+1);g.ScaleTransform(Dpi,Dpi);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        PointF[] arrow={new(0,0),new(1,22),new(6.5f,17),new(11,26),new(15,24),new(10.5f,15),new(18,14)};
        using var outline=new Pen(Color.FromArgb(15,27,39),2){LineJoin=LineJoin.Round};
        g.FillPolygon(Brushes.White,arrow);g.DrawPolygon(outline,arrow);g.Restore(state);
    }

    private void DrawGlass(Graphics g)
    {
        bool scope=mode=="crosshair";
        int diameter=scope?Math.Clamp(Settings.ScopeSize,240,480):Settings.Diameter;
        int shape=scope?1:diameter==0?0:Settings.Shape;
        Rectangle window=LensBounds(ScreenHere,mouse,diameter,shape,!scope&&Settings.HalfHeight,Dpi);
        int x=window.X,y=window.Y,w=window.Width,h=window.Height;
        if(w<1||h<1)return;
        int cx=x+w/2,cy=y+h/2;
        using var clip=new GraphicsPath();
        if(shape==2)clip.AddEllipse(window);
        else if(shape==1&&w>=40&&h>=40){
            int arc=Math.Min(Math.Min(w,h)-1,S(25));
            clip.AddArc(x,y,arc,arc,180,90);clip.AddArc(window.Right-arc,y,arc,arc,270,90);
            clip.AddArc(window.Right-arc,window.Bottom-arc,arc,arc,0,90);clip.AddArc(x,window.Bottom-arc,arc,arc,90,90);clip.CloseFigure();
        }else clip.AddRectangle(window);
        var state=g.Save();
        try{
            g.SetClip(clip,CombineMode.Intersect);
            g.FillRectangle(Brushes.Black,window);
            using var attrs=new ImageAttributes();
            if(!scope&&Settings.Negative)attrs.SetColorMatrix(new ColorMatrix(new[]{new float[]{-1,0,0,0,0},new float[]{0,-1,0,0,0},
                new float[]{0,0,-1,0,0},new float[]{0,0,0,1,0},new float[]{1,1,1,0,1}}));
            // Use an odd number of source pixels and clip to the lens. On an
            // exact 4x zoom, each source pixel must occupy four device pixels.
            int sw=2*(int)Math.Ceiling(w*.5/mag)+1,sh=2*(int)Math.Ceiling(h*.5/mag)+1;
            int dw=(int)Math.Round(sw*mag),dh=(int)Math.Round(sh*mag);
            var dest=new Rectangle(cx-dw/2,cy-dh/2,dw,dh);
            g.InterpolationMode=(scope?Settings.ScopeSmooth:Settings.Smooth)?InterpolationMode.HighQualityBicubic:InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(initial,dest,mouse.X-sw/2,mouse.Y-sh/2,sw,sh,GraphicsUnit.Pixel,attrs);
            GuideLines(g,window,new Point(cx,cy),scope?Settings.ScopeLines:Settings.Cross,scope?Settings.ScopeThin:Settings.ThinGuide,false);
            if(scope?Settings.ScopeCursor:Settings.ShowCursor)DrawSamplePointer(g,cx,cy);
        }finally{g.Restore(state);}
        if(scope||Settings.Border){
            using var rim=new Pen(ink,S(5));
            using var pen=new Pen(mint,1);
            g.DrawPath(rim,clip);g.DrawPath(pen,clip);
        }
    }
    private void FocusPath(GraphicsPath selected)
    {
        if(Settings.FocusStyle==1)selected.AddRectangle(new RectangleF(mouse.X-radius,mouse.Y-radius*.7f,2*radius,1.4f*radius));
        else if(Settings.FocusStyle==2)selected.AddRectangle(new RectangleF(0,mouse.Y-radius*.25f,Width,radius*.5f));
        else selected.AddEllipse(mouse.X-radius,mouse.Y-radius,radius*2,radius*2);
    }
    private string RectangleSize(double ppi)
    {
        var a=Settings.DistanceUnit(Math.Abs(origin.X-arm.X),ppi,units);
        var b=Settings.DistanceUnit(Math.Abs(origin.Y-arm.Y),ppi,units);
        var u=units switch{1=>"cm",2=>"in",_=>"px"};
        return $"{a:0.##} × {b:0.##} {u}    ·    {a*b:0.##} {u}²";
    }
    private bool ToolKey(KeyEventArgs e)
    {
        if(!IsUtility || e.Control || e.Alt)return false;
        if(mode=="picker"&&e.KeyCode==Keys.Space){zoom=zoom>=20?4:Math.Min(24,zoom+4);Invalidate();return true;}
        if(e.KeyCode==Keys.P&&mode!="picker"){toolPaused=!toolPaused;Invalidate();return true;}
        if(e.KeyCode==Keys.B&&mode=="magnifier"){Settings.Border=!Settings.Border;Invalidate();return true;}
        if(e.KeyCode==Keys.H&&mode=="magnifier"){Settings.HalfHeight=!Settings.HalfHeight;Invalidate();return true;}
        if(e.KeyCode is Keys.L or Keys.M && IsMeasure){
            if(mode=="crosshair")Settings.ScopeLens=!Settings.ScopeLens;
            else Settings.LensOnMeasure=!Settings.LensOnMeasure;
            Invalidate();return true;
        }
        if(e.KeyCode==Keys.X&&mode is "magnifier" or "crosshair"){
            if(mode=="crosshair")Settings.ScopeLines=(Settings.ScopeLines+1)%4;
            else Settings.Cross=(Settings.Cross+1)%4;
            Invalidate();return true;
        }
        if(e.KeyCode==Keys.I&&mode is "magnifier" or "crosshair"){
            if(mode=="crosshair")Settings.ScopeThin=!Settings.ScopeThin;
            else Settings.ThinGuide=!Settings.ThinGuide;
            Invalidate();return true;
        }
        if(e.KeyCode==Keys.H)Settings.ShowHints=!Settings.ShowHints;
        else if(e.KeyCode==Keys.S&&mode=="crosshair")Settings.ScopeSmooth=!Settings.ScopeSmooth;
        else if(e.KeyCode==Keys.C&&!e.Control&&mode=="crosshair")Settings.ScopeCursor=!Settings.ScopeCursor;
        else if(e.KeyCode==Keys.N&&mode=="magnifier")Settings.Negative=!Settings.Negative;
        else if(e.KeyCode==Keys.S&&mode=="magnifier")Settings.Smooth=!Settings.Smooth;
        else if(e.KeyCode==Keys.Tab&&mode=="magnifier")Settings.Shape=(Settings.Shape+1)%4;
        else if(e.KeyCode==Keys.Tab&&mode=="focus")Settings.FocusStyle=(Settings.FocusStyle+1)%3;
        else if(e.KeyCode==Keys.R&&mode=="ruler"){ClearMeasurement();rectangularMeasure=!rectangularMeasure;}
        else if(e.KeyCode is Keys.Oemplus or Keys.Add or Keys.OemMinus or Keys.Subtract){
            int n=e.KeyCode is Keys.Oemplus or Keys.Add?1:-1;
            if(mode=="picker")zoom=Math.Clamp(zoom+n,4,24);
            else if(mode=="focus")Settings.FocusShade=shade=Math.Clamp(shade+5*n,30,100);
            else if(mode is "magnifier" or "crosshair")mag=Math.Clamp(mag+n*.5f,1.5f,24);
            else Settings.RulerOpacity=opacity=Math.Clamp(opacity+5*n,40,100);
        }else if(e.KeyCode==Keys.Home){hasLine=twoArms=pinnedFocus=dragging=false;area=Rectangle.Empty;}
        else return false;
        Invalidate();return true;
    }
}
