using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;

namespace PrismSnap;
public partial class RecorderWindow
{
    Window? boundary,sketch;
    bool wasDown;
    static Color Tone(string value)=>(Color)ColorConverter.ConvertFromString(RecordingPrefs.Hex(value));
    internal static Shape HaloShape(RecordingPrefs prefs)
    {
        var tone=Tone(prefs.Highlight);
        Shape shape;
        if(prefs.Star){
            var polygon=new Polygon{Stretch=Stretch.Fill,StrokeLineJoin=PenLineJoin.Round};
            for(int i=0;i<16;i++){
                double angle=i*Math.PI/8,dist=i%2==0?1:.6;
                polygon.Points.Add(new Point(1+Math.Cos(angle)*dist,1+Math.Sin(angle)*dist));
            }
            shape=polygon;
        }else shape=new Ellipse();
        shape.StrokeThickness=2;shape.Stroke=new SolidColorBrush(tone);
        shape.Fill=new SolidColorBrush(Color.FromArgb(86,tone.R,tone.G,tone.B));
        return shape;
    }
    Window Overlay(FrameworkElement content,Rect rect,bool passThrough)
    {
        var win=new Window{WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,
            Width=rect.Width,Height=rect.Height,Background=Brushes.Transparent,Topmost=true,ShowInTaskbar=false,ShowActivated=false,
            Focusable=!passThrough,Opacity=0,Content=content,WindowStartupLocation=WindowStartupLocation.Manual};
        win.Show();
        var handle=new WindowInteropHelper(win).Handle;
        if(passThrough)SetWindowLongW(handle,-20,GetWindowLongW(handle,-20)|0x20|0x08000000);
        SetWindowPos(handle,new IntPtr(-1),(int)rect.X,(int)rect.Y,(int)rect.Width,(int)rect.Height,16);
        return win;
    }
    void BeginEffects()
    {
        if(Halo.IsChecked==true||prefs.Follow){
            var r=prefs.CursorSize;
            ring=Overlay(HaloShape(prefs),new(0,0,r,r),true);
        }
        if(prefs.Boundary){
            int thickness=prefs.Thin?1:3;
            var rc=liveBounds;
            rc.Inflate(thickness,thickness);
            var border=new Border{BorderThickness=new Thickness(thickness),BorderBrush=new SolidColorBrush(Tone(prefs.BoundaryColor))};
            boundary=Overlay(border,rc,true);boundary.Opacity=1;
            SetWindowDisplayAffinity(new WindowInteropHelper(boundary).Handle,0x11);
        }
        wasDown=false;clickUntil=0;
    }
    void UpdateEffects()
    {
        bool down=GetAsyncKeyState(1)<0||GetAsyncKeyState(2)<0;
        var point=Forms.Cursor.Position;
        if(engine!=null&&sketch==null&&!IsMouseOver){
            var frame=engine.TrackPointer(point);
            if(liveBounds.X!=frame.X||liveBounds.Y!=frame.Y){
                liveBounds=new Rect(frame.X,frame.Y,frame.Width,frame.Height);
                int border=prefs.Thin?1:3;
                if(boundary!=null)SetWindowPos(new WindowInteropHelper(boundary).Handle,new IntPtr(-1),frame.X-border,frame.Y-border,frame.Width+2*border,frame.Height+2*border,16);
            }
        }
        bool inside=liveBounds.Contains(point.X,point.Y);
        if(down&&!wasDown&&inside){
            engine?.ClickAtCursor();if(Halo.IsChecked==true)clickUntil=Environment.TickCount64+350;
        }
        wasDown=down;
        if(boundary!=null)boundary.Opacity=prefs.Blink&&Environment.TickCount64%1200<440?.3:1;
        _=RefreshFocus();
        if(ring==null)return;
        double glow=Math.Clamp((clickUntil-Environment.TickCount64)/240d,0,1);
        int size=(int)Math.Round(prefs.CursorSize*(prefs.Follow?.72+glow*.28:1));
        if(inside&&(glow>0||prefs.Follow))
            SetWindowPos(new WindowInteropHelper(ring).Handle,new IntPtr(-1),point.X-size/2,point.Y-size/2,size,size,16);
        ring.Opacity=inside?Math.Max(prefs.Follow?.61:0,glow):0;
    }
    void ZoomClick(object sender,RoutedEventArgs e)
    {
        if(engine==null||busy||paused)return;
        var point=Forms.Cursor.Position;
        if(!liveBounds.Contains(point.X,point.Y)||IsMouseOver)point=new((int)(liveBounds.X+liveBounds.Width/2),(int)(liveBounds.Y+liveBounds.Height/2));
        engine.ChangeZoom(point.X,point.Y);
        hiddenFocus=false;
        ShowZoomStatus();
        if(engine.IsZoomed)_=RefreshFocus();
    }
    void EndSketch()
    {
        sketch?.Close();sketch=null;Sketch.Content="画笔";
    }
    void SketchClick(object sender,RoutedEventArgs e)
    {
        if(engine==null||busy||paused)return;
        if(sketch!=null){EndSketch();return;}
        var layer=new InkCanvas{Background=new SolidColorBrush(Color.FromArgb(1,0,0,0)),EditingMode=InkCanvasEditingMode.Ink};
        var pen=layer.DefaultDrawingAttributes;pen.Color=Colors.OrangeRed;pen.Width=pen.Height=4;pen.FitToCurve=true;
        var menu=new ContextMenu();
        void Option(string label,Action action){
            var item=new MenuItem{Header=label};item.Click+=(_,_)=>action();menu.Items.Add(item);
        }
        void Use(Color c,int width,bool high=false){
            layer.EditingMode=InkCanvasEditingMode.Ink;pen.Color=c;pen.Width=pen.Height=width;pen.IsHighlighter=high;
        }
        Option("红色画笔",()=>Use(Colors.OrangeRed,4));Option("蓝色画笔",()=>Use(Colors.DeepSkyBlue,5));Option("荧光笔",()=>Use(Colors.Gold,21,true));
        Option("橡皮",()=>layer.EditingMode=InkCanvasEditingMode.EraseByPoint);
        Option("撤销",()=>{if(layer.Strokes.Count>0)layer.Strokes.RemoveAt(layer.Strokes.Count-1);});
        Option("清除全部",layer.Strokes.Clear);Option("退出绘制    Esc",EndSketch);
        layer.ContextMenu=menu;
        sketch=Overlay(layer,liveBounds,false);sketch.Opacity=1;Sketch.Content="收笔";
        sketch.PreviewKeyDown+=(_,key)=>{if(key.Key==Key.Escape)EndSketch();};
        sketch.Activate();layer.Focus();
        SetWindowPos(handle,new IntPtr(-1),0,0,0,0,0x13);
    }
}
