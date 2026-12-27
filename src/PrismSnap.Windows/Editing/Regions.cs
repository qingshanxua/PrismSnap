using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    internal bool HasArea => HasSelection;
    internal Artboard Duplicate() => new Artboard(source) { marks = new(marks), serial=serial, Dirty=true };
    private Geometry Region => mask ?? new RectangleGeometry(Selected);
    private Rect dragBox;
    private Geometry? dragShape;
    private int edge = -1;
    private const string MarkFormat="PrismSnap.Mark.v2";
    private static (string id,WeakReference<object> value)? localCopy;
    private bool IsAreaTool => tool is "move" or "selectrect" or "selectoval" or "selectround" or "crop";

    private void SetArea(Rect r,Geometry? shape=null)
    {
        picked=-1; area=Rect.Intersect(Page,r);mask=shape;
        if(!HasSelection) { area=Rect.Empty;mask=null; }
        SelectionTools();view.InvalidateVisual();
    }
    private void InvertArea()
    {
        if(!HasSelection){Run("select");return;}
        var inv=Geometry.Combine(new RectangleGeometry(Page),Region,GeometryCombineMode.Exclude,null);
        if(inv.IsEmpty()){PickTool("move");return;}
        SetArea(inv.Bounds,inv);
    }
    private static Geometry? Shape(string tool,Rect box)=>tool switch
    {
        "selectoval"=>new EllipseGeometry(box),
        "selectround"=>new RectangleGeometry(box,Math.Min(24,box.Width/5),Math.Min(24,box.Height/5)),
        _=>null
    };
    private static Point[] Corners(Rect r)=>new[]{
        r.TopLeft,new Point(r.Left+r.Width/2,r.Top),r.TopRight,new Point(r.Right,r.Top+r.Height/2),
        r.BottomRight,new Point(r.Left+r.Width/2,r.Bottom),r.BottomLeft,new Point(r.Left,r.Top+r.Height/2)
    };
    private void PaintArea(DrawingContext dc)
    {
        var geo=Region;
        var outer=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(Page),geo);
        if(dimOutside)dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(80,15,24,44)),null,outer);
        dc.DrawGeometry(null,new Pen(Brushes.White,2/zoom),geo);
        dc.DrawGeometry(null,new Pen(Brush("#365BDC"),1.25/zoom){ DashStyle=DashStyles.Dash },geo);
        double l=3.5/zoom;
        foreach(var p in Corners(Selected).Where((p,i)=>gripCount!=4||i%2==0))
            dc.DrawRectangle(Brushes.White,new Pen(Brush("#2464CE"),1/zoom),new Rect(p.X-l,p.Y-l,2*l,2*l));
    }
    private int AreaHit(Point p)
    {
        if(!HasSelection||!IsAreaTool) return -1;
        var points=Corners(Selected);
        for(int i=0;i<points.Length;i++) if((gripCount!=4||i%2==0)&&(p-points[i]).Length*zoom<6)return i;
        return Region.FillContains(p)?8:-1;
    }
    private bool StartAreaDrag(Point p,int clickCount)
    {
        edge=AreaHit(p);
        if(edge<0)return false;
        if(clickCount>1){edge=-1;Run("crop");return true;}
        dragBox=Selected;dragShape=mask;
        if(edge==8&&!PointerModifiers.HasFlag(ModifierKeys.Alt)&&(moveWithAlt||PointerModifiers.HasFlag(ModifierKeys.Control)))PrepareContent(PointerModifiers.HasFlag(ModifierKeys.Control));
        pressed=true;if(inputOverride==null)view.CaptureMouse();return true;
    }
    private void AlterArea(Vector d)
    {
        var r=dragBox;
        if(edge==8)r.Offset(Math.Clamp(Math.Round(d.X),-r.X,W-r.Right),Math.Clamp(Math.Round(d.Y),-r.Y,H-r.Bottom));
        else
        {
            double x1=r.Left,x2=r.Right,y1=r.Top,y2=r.Bottom;
            if(edge is 0 or 7 or 6)x1=Math.Clamp(Math.Round(x1+d.X),0,Math.Max(0,x2-1));
            if(edge is 2 or 3 or 4)x2=Math.Clamp(Math.Round(x2+d.X),Math.Min(W,x1+1),W);
            if(edge is 0 or 1 or 2)y1=Math.Clamp(Math.Round(y1+d.Y),0,Math.Max(0,y2-1));
            if(edge is 4 or 5 or 6)y2=Math.Clamp(Math.Round(y2+d.Y),Math.Min(H,y1+1),H);
            r=new Rect(x1,y1,x2-x1,y2-y1);
        }
        if(dragShape!=null)
        {
            var matrix=Matrix.Identity;matrix.Translate(-dragBox.X,-dragBox.Y);
            matrix.Scale(r.Width/dragBox.Width,r.Height/dragBox.Height);matrix.Translate(r.X,r.Y);
            mask=new GeometryGroup { Transform=new MatrixTransform(matrix), Children={dragShape} };
        }
        area=r;ShowArea();view.InvalidateVisual();
    }
    private void ShowArea()=>status.Text=$"位置  {(int)area.X}, {(int)area.Y}    尺寸  {Math.Ceiling(area.Width)} × {Math.Ceiling(area.Height)} px";
    private void ZoomArea()
    {
        var r=Selected;
        SetZoom(Math.Min(Math.Max(1,scroll.ActualWidth-68)/r.Width,Math.Max(1,scroll.ActualHeight-68)/r.Height));
        scroll.UpdateLayout();
        scroll.ScrollToHorizontalOffset((r.X+r.Width/2)*zoom+32-scroll.ViewportWidth/2);
        scroll.ScrollToVerticalOffset((r.Y+r.Height/2)*zoom+32-scroll.ViewportHeight/2);
    }
    private static TextBox Numeric(Panel root,string label,int initial)
    {
        var row=new DockPanel {Margin=new Thickness(0,5,0,5)};
        var title=Label(label);title.Width=174;title.VerticalAlignment=VerticalAlignment.Center;
        row.Children.Add(title);
        var field=new TextBox {Text=initial.ToString(),MinWidth=82,Padding=new Thickness(6,3,6,3)};
        row.Children.Add(field);root.Children.Add(row);return field;
    }
    internal static readonly (int w,int h)[] AreaSizes={(120,90),(160,120),(200,150),(320,240),(400,300),(640,480),(800,600),(1024,768),(1200,900),(1280,800),(1280,1024),(1600,1200),(1920,1080),(2560,1440),(3840,2160)};
    static (int w,int h)? previousArea;
    static bool Fits(int width,int height,int left,int top,int w,int h)=>left>=0&&top>=0&&left<width&&top<height&&w>0&&h>0&&w<=width-left&&h<=height-top;
    private void AreaDialog()
    {
        var panel=new StackPanel();
        var sheet=Sheet("精确选区",panel,Window.GetWindow(this));
        var r=PixelBox(Selected);
        var sizes=previousArea is {} old?new[]{old}.Concat(AreaSizes).ToArray():AreaSizes;
        var presets=new ComboBox{ItemsSource=new[]{"自定义尺寸"}.Concat(sizes.Select((s,i)=>(i==0&&previousArea!=null?"上次使用    ":"")+s.Item1+" × "+s.Item2)),SelectedIndex=0,Margin=new Thickness(0,0,0,7)};
        panel.Children.Add(presets);
        var x=Numeric(panel,"水平起点  X",r.X);var y=Numeric(panel,"垂直起点  Y",r.Y);
        var w=Numeric(panel,"宽度  px",r.Width);var h=Numeric(panel,"高度  px",r.Height);
        var shape=new ComboBox {ItemsSource=new[]{"矩形","椭圆","圆角矩形"},SelectedIndex=0,Margin=new Thickness(0,8,0,6)};
        panel.Children.Add(shape);
        panel.Children.Add(Label($"图像范围  {W} × {H} px",12));
        var hint=Label("",12);hint.Foreground=Brush("#B94B27");panel.Children.Add(hint);
        bool Valid(){
            bool ok=int.TryParse(x.Text,out int a)&&int.TryParse(y.Text,out int b)&&int.TryParse(w.Text,out int c)&&int.TryParse(h.Text,out int d)&&Fits(W,H,a,b,c,d);
            hint.Text=ok?"":"选区超出图像范围，请调整尺寸或起点。";return ok;
        }
        foreach(var f in new[]{x,y,w,h})f.TextChanged+=(_,_)=>Valid();
        presets.SelectionChanged+=(_,_)=>{
            if(presets.SelectedIndex<1)return;
            var (width,height)=sizes[presets.SelectedIndex-1];
            w.Text=width.ToString();h.Text=height.ToString();
            if(!int.TryParse(x.Text,out var a)||a>W-width)x.Text=Math.Max(0,W-width).ToString();
            if(!int.TryParse(y.Text,out var b)||b>H-height)y.Text=Math.Max(0,H-height).ToString();
        };
        Buttons(sheet,panel,"选择",Valid);
        if(sheet.ShowDialog()!=true)return;
        var box=new Rect(int.Parse(x.Text),int.Parse(y.Text),int.Parse(w.Text),int.Parse(h.Text));
        var id=new[]{"selectrect","selectoval","selectround"}[shape.SelectedIndex];
        previousArea=((int)box.Width,(int)box.Height);
        PickTool(id);SetArea(box,Shape(id,box));
    }
    private void CopyPixelsToClipboard(BitmapSource? content=null,string? token=null)
    {
        var bitmap=content??SelectionOrAll();
        if(token==null&&Images.PrepareClipboard!=null)bitmap=Images.PrepareClipboard(bitmap);
        var clipboard=ClipboardBitmap.Pack(bitmap);
        if(token!=null)clipboard.SetData(MarkFormat,token);
        Images.DeliverClipboard(clipboard);
        status.Text=token!=null?"已复制标注":HasSelection?"已复制选区":"已复制图像";
    }
    private static Mark? clipboardMark;
    private void CopyMark()
    {
        if(Active is not {} a) return;
        var token=Guid.NewGuid().ToString("N");var r=a.Box;r.Inflate(Math.Max(12,a.Line*3),Math.Max(12,a.Line*3));
        r.Intersect(Page);
        if(r.IsEmpty)return;
        var isolated=new Artboard(Pixels(new byte[4*W*H],W,H)){marks=new(){a}};
        var bitmap=new CroppedBitmap(isolated.Render(),PixelBox(r));bitmap.Freeze();
        CopyPixelsToClipboard(bitmap,token);
        clipboardMark=a;localCopy=(token,new WeakReference<object>(a));
    }
    internal bool PasteMark()
    {
        if(localCopy is not {} item||Images.Data(MarkFormat) is not string key||key!=item.id||clipboardMark is not {} m)return false;
        PickTool("move");
        var n=m.Translate(new Vector(14,14));
        if(!Page.IntersectsWith(n.Box)) n=m.Translate(new Vector(5-m.Box.X,5-m.Box.Y));
        Add(n);SelectMark(marks.Count-1);return true;
    }
    private void ClearArea(bool paint)
    {
        if(!HasSelection)return;
        var img=Render();var g=Region;
        var outside=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(Page),g);
        Replace(Raster(W,H,dc=>{
            dc.PushClip(outside);dc.DrawImage(img,Page);dc.Pop();
            if(paint)dc.DrawGeometry(Brush(ink),null,g);
        }));
    }
    private void FilterSelection(Func<BitmapSource,BitmapSource> apply)
    {
        var img=Render();
        if(!HasSelection){ Replace(apply(img));return; }
        var p=PixelBox(Selected);
        var result=apply(new CroppedBitmap(img,p));var g=Region;
        Replace(Raster(W,H,dc=>{
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(Page),g));
            dc.DrawImage(img,Page);dc.Pop();dc.PushClip(g);
            dc.DrawImage(result,new Rect(p.X,p.Y,p.Width,p.Height));dc.Pop();
        }));
    }
    internal static BitmapSource Splice(BitmapSource b,bool vertical,bool insert,int at,int count,Color color)
    {
        int w=b.PixelWidth,h=b.PixelHeight,n=vertical?w:h;
        if(at<0||at>n||count<1||count>125000000||(!insert&&(count>=n||count>n-at))) throw new ArgumentOutOfRangeException(nameof(count));
        int diff=insert?count:-count, nw=w+(vertical?diff:0),nh=h+(vertical?0:diff);
        CheckSize(nw,nh);
        var a=Pixels(b);var dest=new byte[nw*nh*4];
        void Fill(int offset,int n)
        {
            for(int k=offset;k<offset+n;k+=4){dest[k]=color.B;dest[k+1]=color.G;dest[k+2]=color.R;dest[k+3]=color.A;}
        }
        int rows=vertical?h:1, before=(vertical?at:w*at)*4,gap=(vertical?count:w*count)*4;
        int sourceStride=vertical?w*4:a.Length,outputStride=vertical?nw*4:dest.Length;
        for(int i=0;i<rows;i++)
        {
            Buffer.BlockCopy(a,i*sourceStride,dest,i*outputStride,before);
            if(insert)Fill(i*outputStride+before,gap);
            Buffer.BlockCopy(a,i*sourceStride+before+(insert?0:gap),dest,i*outputStride+before+(insert?gap:0),sourceStride-before-(insert?0:gap));
        }
        return Pixels(dest,nw,nh);
    }
    private void StripDialog(string command)
    {
        bool insert=command.StartsWith("insert",StringComparison.Ordinal), vertical=command.EndsWith("col",StringComparison.Ordinal);
        var panel=new StackPanel();
        var sheet=Sheet((insert?"插入":"移除")+(vertical?"垂直长条":"水平长条"),panel,Window.GetWindow(this));
        int n=vertical?W:H;var r=PixelBox(Selected);
        var pos=Numeric(panel,vertical?"起始列  X":"起始行  Y",HasSelection?(vertical?r.X:r.Y):n/2);
        var width=Numeric(panel,vertical?"宽度  px":"高度  px",HasSelection?(vertical?r.Width:r.Height):Math.Max(1,Math.Min(n/4,32)));
        var fill=BackgroundOptions(panel,insert);
        panel.Children.Add(Label($"当前位置以 0 为起点，图像{(vertical?"宽":"高")} {n} px",12));
        Buttons(sheet,panel,insert?"插入":"移除",()=>int.TryParse(pos.Text,out int p)&&p>=0&&p<=n&&int.TryParse(width.Text,out int k)&&k>0&&
            (insert?k<=125000000/(vertical?H:W)-n:k<n&&k<=n-p));
        if(sheet.ShowDialog()==true) Replace(Splice(Render(),vertical,insert,int.Parse(pos.Text),int.Parse(width.Text),FillColor(fill)));
    }
    private static ComboBox BackgroundOptions(Panel panel,bool visible=true)
    {
        var cbo=new ComboBox {ItemsSource=new[]{"白色","透明","当前画笔颜色","黑色"},SelectedIndex=0,Margin=new Thickness(0,8,0,10)};
        if(visible)panel.Children.Add(cbo);return cbo;
    }
    private Color FillColor(ComboBox c)=>c.SelectedIndex switch {1=>Colors.Transparent,2=>Brush(ink).Color,3=>Colors.Black,_=>Colors.White};
    internal static BitmapSource Expand(BitmapSource b,int left,int top,int right,int bottom,Color background)
    {
        int w=checked(b.PixelWidth+left+right),h=checked(b.PixelHeight+top+bottom);
        return Raster(w,h,dc=>{
            dc.DrawRectangle(new SolidColorBrush(background),null,new Rect(0,0,w,h));
            dc.DrawImage(b,new Rect(left,top,b.PixelWidth,b.PixelHeight));
        });
    }
    private void ExtendDialog()
    {
        var panel=new StackPanel();
        var sheet=Sheet("按边扩展画布",panel,Window.GetWindow(this),448);
        var sides=new[]{"左侧  px","顶部  px","右侧  px","底部  px"}.Select(s=>Numeric(panel,s,16)).ToArray();
        var fill=BackgroundOptions(panel);
        var original=Render();var sample=original;Color? custom=null;var instance=(App)Application.Current;
        var plan=instance.P.Trim with {};
        var useEdge=new CheckBox{Content="扩展前应用边缘效果",VerticalAlignment=VerticalAlignment.Center};
        var swatch=new Border{Background=Brushes.White,BorderBrush=Brush("#BACDD3"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Width=28,Height=23};
        var size=Label("",12);
        var standard=fill.Items.Cast<string>().ToArray();
        void Set(Color color){
            custom=color;
            fill.ItemsSource=standard.Append($"#{color.R:X2}{color.G:X2}{color.B:X2}").ToArray();
            fill.SelectedIndex=standard.Length;
        }
        fill.SelectionChanged+=(_,_)=>{
            if(fill.SelectedIndex>=0)swatch.Background=new SolidColorBrush(fill.SelectedIndex==standard.Length&&custom is {} c?c:FillColor(fill));
        };
        panel.Children.Add(Kit.Row(swatch,Btn("屏幕取色",()=>{
            if(Snip.SampleScreenColor() is {} c)Set(Color.FromRgb(c.R,c.G,c.B));
        }),Btn("更多颜色…",()=>{
            using var dialog=new System.Windows.Forms.ColorDialog{FullOpen=true};
            if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK){var c=dialog.Color;Set(Color.FromRgb(c.R,c.G,c.B));}
        })));
        void Update(){
            try{sample=useEdge.IsChecked==true?TrimImage(original,plan):original;}
            catch(Exception ex){sample=original;useEdge.IsChecked=false;Kit.Warn(ex.GetBaseException().Message);}
            Valid();
        }
        useEdge.Click+=(_,_)=>Update();
        var edit=Btn("边缘选项…",()=>{
            instance.DecorPanel(sheet,original,false,instance.P.Heading with {},plan with {},(_,change,_)=>{plan=change;useEdge.IsChecked=true;Update();}).ShowDialog();
        });
        panel.Children.Add(Kit.Row(useEdge,edit).Space(0,10,0,12));panel.Children.Add(size);
        int[] Read()=>sides.Select(t=>int.TryParse(t.Text,out int n)?Math.Clamp(n,-125000000,125000000):int.MinValue).ToArray();
        bool Valid(){
            var v=Read(); if(v.Any(n=>n==int.MinValue))return false;
            int w=sample.PixelWidth+v[0]+v[2],h=sample.PixelHeight+v[1]+v[3];size.Text=$"新尺寸  {w} × {h} px　负数向内裁切";
            return w>0&&h>0&&w<=32766&&h<=32766&&(long)w*h<=100000000;
        }
        foreach(var t in sides)t.TextChanged+=(_,_)=>Valid();Valid();
        Buttons(sheet,panel,"应用",Valid);
        if(sheet.ShowDialog()==true){var v=Read();Replace(Expand(sample,v[0],v[1],v[2],v[3],fill.SelectedIndex==standard.Length&&custom is {} c?c:FillColor(fill)));}
    }
}
