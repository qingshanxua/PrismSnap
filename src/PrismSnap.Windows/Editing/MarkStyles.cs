using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public partial class Artboard
{
    private sealed partial record Appearance
    {
        public int Dash {get;init;}
        public int Ends {get;init;}
        public int Head {get;init;}
        public int Badge {get;init;}
        public int Cursor {get;init;}
        public int Click {get;init;}
        public bool Smooth {get;init;}
        public bool Italic {get;init;}
        public bool Underline {get;init;}
        public bool Strike {get;init;}
        public int Align {get;init;}
        public int Padding {get;init;}=7;
        public int Radius {get;init;}=7;
        public double Magnification {get;init;}=2;
        public double Leading {get;init;}=1.2;
        public bool Shadow {get;init;}
        public int Depth {get;init;}=3;
        public int ShadowStrength {get;init;}=32;
        public string OutlineColor {get;init;}="#FFFFFF";
        public int Outline {get;init;}
        public string Background {get;init;}="#DFF3F0";
        public int Rotation {get;init;}
        public bool MirrorX {get;init;}
        public bool MirrorY {get;init;}
    }
    private Appearance look=new();
    private string StepText(int index,int kind)
    {
        if(kind==0)return index.ToString();
        string letters="";int n=Math.Max(1,index);
        while(n>0){n--;letters=(char)((kind==2?'a':'A')+n%26)+letters;n/=26;}
        return letters;
    }
    private int sequence;
    private static Pen StyledPen(Brush b,Mark m)
    {
        var p=Stroke(b,m.Line);
        p.DashStyle=m.Style.Dash switch{1=>DashStyles.Dash,2=>DashStyles.Dot,3=>DashStyles.DashDot,4=>DashStyles.DashDotDot,_=>DashStyles.Solid};
        p.LineJoin=m.Style.Join switch{1=>PenLineJoin.Miter,2=>PenLineJoin.Bevel,_=>PenLineJoin.Round};
        p.StartLineCap=p.EndLineCap=p.DashCap=m.Style.Ends switch{1=>PenLineCap.Flat,2=>PenLineCap.Square,_=>PenLineCap.Round};
        return p;
    }
    private static StreamGeometry SmoothPath(IList<Point> pts,bool closed=false)
    {
        if(pts.Count<3)return PathGeometry(pts,closed);
        var curve=new StreamGeometry();
        using(var g=curve.Open()){
            g.BeginFigure(pts[0],closed,closed);
            for(int i=1;i<pts.Count-1;i++)
            {
                Point p=pts[i];var end=p+(pts[i+1]-p)*.5;
                g.QuadraticBezierTo(p,end,true,true);
            }
            g.LineTo(pts[^1],true,true);
        }
        curve.Freeze();return curve;
    }
    private static void DrawLineHead(DrawingContext dc,Mark m,Pen pen)
    {
        if(m.Style.Head==0)dc.DrawLine(pen,m.A,m.B);
        else if(m.Style.Head==1)Arrow(dc,m.A,m.B,pen);
        else if(m.Style.Head==2)Arrow(dc,m.B,m.A,pen);
        else if(m.Style.Head==3){var mid=Center(m.Box);Arrow(dc,mid,m.A,pen);Arrow(dc,mid,m.B,pen);}
        else{dc.DrawLine(pen,m.A,m.B);foreach(var p in new[]{m.A,m.B})dc.DrawEllipse(pen.Brush,null,p,m.Line*1.7,m.Line*1.7);}
    }
    private static void DrawWave(DrawingContext dc,Mark m,Pen pen)
    {
        var dir=m.B-m.A;double len=dir.Length;if(len<1)return;
        dir.Normalize();var normal=new Vector(-dir.Y,dir.X);
        var amp=Math.Max(2,m.Line*1.1);
        if(m.Style.Pattern is 2 or 3){
            dc.DrawLine(pen,m.A+normal*amp,m.B+normal*amp);dc.DrawLine(pen,m.A-normal*amp,m.B-normal*amp);
            if(m.Style.Pattern==3)for(double i=0;i<=len;i+=Math.Max(4,3*amp))dc.DrawLine(pen,m.A+dir*i+normal*amp,m.A+dir*i-normal*amp);
            return;
        }
        if(m.Style.Pattern==4){for(double i=0;i<=len;i+=Math.Max(4,3*amp))dc.DrawEllipse(pen.Brush,null,m.A+dir*i,amp,amp);return;}
        var n=Math.Clamp((int)(len/2),2,40000);
        if(m.Style.Pattern==1){
            n=Math.Clamp((int)(len/(amp*1.7)),2,40000);
            var z=Enumerable.Range(0,n+1).Select(i=>m.A+dir*(len*i/n)+normal*(i==0||i==n?0:i%2==0?-amp:amp)).ToArray();dc.DrawGeometry(null,pen,PathGeometry(z,false));return;
        }
        Point[] points=Enumerable.Range(0,n+1).Select(i=>m.A+dir*(len*i/n)+normal*(amp*Math.Sin(len*i/n/amp))).ToArray();
        dc.DrawGeometry(null,pen,PathGeometry(points,false));
    }
    private static void DrawIcon(DrawingContext dc,Mark m,Brush b)
    {
        var r=m.Box;
        if(m.Style.Click!=0)
        {
            var fill=m.Style.Click==1?Brush("#55F3AC15"):Brush("#55986CEC");
            dc.DrawEllipse(fill,null,m.A,Math.Max(8,r.Width*.76),Math.Max(8,r.Width*.76));
            dc.DrawEllipse(null,Stroke(b,1),m.A,Math.Max(6,r.Width*.48),Math.Max(6,r.Width*.48));
        }
        if(m.Style.Cursor==0){
            dc.PushTransform(new TranslateTransform(r.Left,r.Top));
            dc.PushTransform(new ScaleTransform(r.Width/24,r.Height/30));
            dc.DrawGeometry(b,Stroke(Brushes.White,1.5),Geometry.Parse("M1 1L1 25 8 18 13 29 18 27 13 16 23 16Z"));
            dc.Pop();dc.Pop();return;
        }
        string[] glyph={"","☝","Ⅰ","✛","◐","⌛","↕","↔","⤢","⤡","✥","ⓘ","?","✕","!","☺","☑","★","❤","➤","✎"};
        var ft=new FormattedText(glyph[Math.Clamp(m.Style.Cursor,0,glyph.Length-1)],CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI Symbol"),Math.Max(3,r.Height*.94),b,1);
        var shape=ft.BuildGeometry(r.TopLeft);dc.DrawGeometry(b,Stroke(Brushes.White,1.5),shape);
    }
    private static void DrawTextFrame(DrawingContext dc,Mark m,Brush b)
    {
        var s=m.Style;var r=m.Box;var border=Stroke(s.SeparateColors?Brush(s.Border):b,Math.Max(.5,m.Line));border.DashStyle=StyledPen(b,m).DashStyle;
        var fill=Brush(s.Background);
        if(m.Kind=="ovaltext")dc.DrawEllipse(fill,border,Center(r),r.Width*.5,r.Height*.5);
        else dc.DrawRoundedRectangle(fill,border,r,s.Radius,s.Radius);
        var label=Type(m,s.SeparateColors?Brush(s.Fore):b);
        double width=Math.Max(1,r.Width-2*s.Padding);
        label.MaxTextWidth=width;
        label.TextAlignment=s.Align switch{1=>TextAlignment.Center,2=>TextAlignment.Right,3=>TextAlignment.Justify,_=>TextAlignment.Left};
        double delta=Math.Max(0,r.Height-label.Height);
        double baseline=s.VerticalText==0?Math.Min(delta,s.Padding):s.VerticalText==2?Math.Max(0,delta-s.Padding):delta*.5;
        Lettering(dc,m,label,new Point(r.X+s.Padding,r.Y+baseline));
    }
    static void PaintNumber(DrawingContext dc,Mark m,Brush b)
    {
        var r=m.Box;var mid=Center(r);var radius=r.Width*.5;
        var pen=Stroke(m.Style.SeparateColors?Brush(m.Style.Border):Brushes.White,Math.Max(1,m.Size*.08));
        Brush text=Contrast(b);b=MarkFill(m,b);
        if(m.Style.Badge==1)dc.DrawRoundedRectangle(b,pen,r,m.Style.BadgeRadius,m.Style.BadgeRadius);
        else if(m.Style.Badge==2){dc.DrawEllipse(Brushes.White,Stroke(b,Math.Max(2,m.Line)),mid,radius,radius);text=b;}
        else if(m.Style.Badge==3){dc.DrawGeometry(b,pen,PathGeometry(new[]{new Point(mid.X,r.Top),new Point(r.Right,mid.Y),new Point(mid.X,r.Bottom),new Point(r.Left,mid.Y)}));}
        else if(m.Style.Badge==4)text=b;
        else {dc.DrawEllipse(Brush("#37000000"),null,mid+new Vector(0,2),radius+1,radius+1);dc.DrawEllipse(b,pen,mid,radius,radius);}
        if(m.Style.SeparateColors)text=Brush(m.Style.Fore);
        var ft=Type(m,text);dc.DrawText(ft,new Point(mid.X-ft.Width/2,mid.Y-ft.Height/2));
    }
    private void DrawMark(DrawingContext dc,Mark m)
    {
        var s=m.Style;
        dc.PushTransform(new MatrixTransform(ObjectMatrix(m)));
        if(s.Shadow&&(s.ShadowBlur>0||s.SeparateColors||m.Kind=="image"))SoftObject(dc,m,true);
        else if(s.Shadow)
        {
            dc.PushTransform(new TranslateTransform(s.ShadeX??s.Depth,s.Depth));dc.PushOpacity(s.ShadowStrength/100d);
            DrawCore(dc,m with{Ink="#17202E",Style=s with{Background="#17202E",Outline=0}});dc.Pop();dc.Pop();
        }
        if(s.Outline>0&&m.Kind is "pen" or "line" or "arrow" or "wave" or "polyline" or "rect" or "ellipse" or "polygon")
            DrawCore(dc,m with{Ink=s.OutlineColor,Line=m.Line+2*s.Outline,Style=s with{Outline=0}});
        if(s.Feather>0&&m.Kind is "marker" or "highlight" or "polygon")SoftObject(dc,m,false);else DrawCore(dc,m);
        PaintLineCaption(dc,m);dc.Pop();
    }
    private void StylePanel()
    {
        var current=Active?.Style??look;
        var panel=new StackPanel();var win=Sheet("标注样式",panel,Window.GetWindow(this),530);
        var tabs=new TabControl{Height=Math.Min(350,Math.Max(234,SystemParameters.WorkArea.Height-314))};
        var sample=new Image{Height=90,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,0,12)};
        panel.Children.Add(sample);panel.Children.Add(tabs);
        StackPanel Tab(string name){
            var p=new StackPanel{Margin=new Thickness(12)};
            tabs.Items.Add(new TabItem{Header=name,Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});return p;
        }
        ComboBox Pick(Panel p,string name,string[] values,int index)
        {
            var opt=new ComboBox{ItemsSource=values,SelectedIndex=Math.Clamp(index,0,values.Length-1),MinWidth=150};
            p.Children.Add(App.SettingRow(name,opt));return opt;
        }
        CheckBox Check(Panel p,string name,bool state){var el=new CheckBox{Content=name,IsChecked=state,Margin=new Thickness(0,5,0,5)};p.Children.Add(el);return el;}
        TextBox ColorField(Panel p,string name,string value){
            var input=new TextBox{Text=value,Width=118};
            var pick=Btn("选色…",()=>{using var c=new System.Windows.Forms.ColorDialog{FullOpen=true};if(c.ShowDialog()==System.Windows.Forms.DialogResult.OK)input.Text=$"#{c.Color.R:X2}{c.Color.G:X2}{c.Color.B:X2}";});
            p.Children.Add(App.SettingRow(name,new StackPanel{Orientation=Orientation.Horizontal,Children={input,pick}}));return input;
        }
        var lines=Tab("线条");var type=Tab("文字");var choices=Tab("序号与图标");var effects=Tab("效果");
        var dash=Pick(lines,"虚线",new[]{"实线","短划线","点线","点划线","双点划线"},current.Dash);
        var ends=Pick(lines,"端点",new[]{"圆头","平头","方头"},current.Ends);
        var head=Pick(lines,"直线箭头",new[]{"无","终点","起点","两端","两端圆点"},current.Head);
        var outline=Numeric(lines,"轮廓宽度   0 – 40",current.Outline);var borderColor=ColorField(lines,"轮廓颜色",current.OutlineColor);
        var smooth=Check(lines,"平滑手绘线条",current.Smooth);
        var join=Pick(lines,"折线连接",new[]{"圆角","尖角","斜切"},current.Join);
        var closed=Check(lines,"闭合折线路径",current.Closed);
        var bracket=Pick(lines,"括号形状",new[]{"方括号","圆括号","大括号","尖括号"},current.Bracket);
        var horizontalBracket=Check(lines,"横向括号",current.HorizontalBracket);
        horizontalBracket.ToolTip="按住 Ctrl 拖动括号可自动选择方向。";
        var pattern=Pick(lines,"花样线条",new[]{"波浪","锯齿","双线","轨道","圆点"},current.Pattern);
        var arrowText=Check(lines,"标注文字沿线排列",current.ArrowText);
        bool curvePreview=Active?.Kind=="curved"||tool=="curved";
        var arc=Numeric(type,"弧形文字角度  °",current.Arc);arc.Name="ArcDegrees";
        var presets=new WrapPanel{Margin=new Thickness(0,0,0,5)};
        foreach(var choice in new[]{("上弧",90),("平直",0),("下弧",-90)}){
            presets.Children.Add(Btn(choice.Item1,()=>{curvePreview=true;arc.Text=choice.Item2.ToString();}));
        }
        presets.Children.Add(Label("  −220° … 220°",12));
        type.Children.Add(presets);
        arc.TextChanged+=(_,_)=>curvePreview=true;
        var italic=Check(type,"斜体",current.Italic);var underline=Check(type,"下划线",current.Underline);var strike=Check(type,"删除线",current.Strike);
        var align=Pick(type,"文本框对齐",new[]{"左对齐","居中","右对齐","两端对齐"},current.Align);
        var verticalText=Pick(type,"垂直对齐",new[]{"顶部","垂直居中","底部"},current.VerticalText);
        var spacing=Numeric(type,"行距   %",(int)Math.Round(current.Leading*100));
        var padding=Numeric(type,"内边距   px",current.Padding);
        var bg=ColorField(type,"文本框底色",current.Background);
        var badge=Pick(choices,"编号样式",new[]{"实心圆","方形","空心圆","菱形","仅文字"},current.Badge);
        var order=Pick(choices,"编号方式",new[]{"1 · 2 · 3","A · B · C","a · b · c"},sequence);
        var startAt=Numeric(choices,"起始序号",serial);
        var cursor=Pick(choices,"指针 / 图标",new[]{"箭头","手形","文本输入","十字","点击","忙碌","南北","东西","东北","东南","移动","信息","问题","错误","提示","笑脸","完成","星星","爱心","方向","铅笔"},current.Cursor);
        var badgeRadius=Numeric(choices,"方形编号圆角",current.BadgeRadius);
        var click=Pick(choices,"鼠标高亮",new[]{"关闭","左键","右键"},current.Click);
        var shadow=Check(effects,"阴影",current.Shadow);
        var depthX=Numeric(effects,"水平阴影偏移  px",current.ShadeX??current.Depth);
        var depth=Numeric(effects,"垂直阴影偏移  px",current.Depth);
        var blur=Numeric(effects,"阴影柔化   0 – 64",current.ShadowBlur);
        var strength=Numeric(effects,"阴影强度  %",current.ShadowStrength);
        var radius=Numeric(effects,"圆角半径  px",current.Radius);
        var zoomPercent=Numeric(effects,"局部放大比例  %",(int)Math.Round(current.Magnification*100));
        var rotation=Numeric(effects,"旋转角度  °",current.Rotation);
        var highlight=Tab("荧光与橡皮");
        var shape=Pick(highlight,"荧光形状",new[]{"矩形","圆角矩形","椭圆"},current.HighlightShape);
        var inset=Numeric(highlight,"荧光缩进   0 – 128",current.Inset);
        var highlightEdge=Check(highlight,"荧光区域绘制边框",current.HighlightBorder);
        var glow=Check(highlight,"放大镜高亮",current.LensGlow);
        var erase=Check(highlight,"橡皮擦使用画笔色覆盖",current.EraseColor);
        var feather=Numeric(highlight,"柔化半径   0 – 64",current.Feather);
        highlight.Children.Add(Label("柔化作用于荧光笔、荧光区域、多边形和橡皮擦。",12));
        var colors=Tab("配色");
        var useColors=Check(colors,"独立设置边框、背景和文字颜色",current.SeparateColors);
        var fore=ColorField(colors,"文字色",current.Fore);
        var border=ColorField(colors,"边框色",current.Border);
        var fill=ColorField(colors,"背景色",current.Background);
        fill.TextChanged+=(_,_)=>{if(fill.Text!=bg.Text)bg.Text=fill.Text;};
        bg.TextChanged+=(_,_)=>{if(bg.Text!=fill.Text)fill.Text=bg.Text;};
        var gradient=Check(colors,"渐变填充",current.Gradient);
        var resetShadow=Btn("重置阴影",()=>{shadow.IsChecked=false;depthX.Text=depth.Text="3";blur.Text="0";strength.Text="32";});
        effects.Children.Add(resetShadow);
        int Value(TextBox t,int min,int max)=>int.TryParse(t.Text,out int n)&&n>=min&&n<=max?n:throw new ArgumentException($"参数范围为 {min} 至 {max}");
        Appearance Read(){
            _=Brush(bg.Text);_=Brush(borderColor.Text);_=Brush(fore.Text);_=Brush(border.Text);_=Value(startAt,0,999);
            return current with{Dash=dash.SelectedIndex,Ends=ends.SelectedIndex,Head=head.SelectedIndex,Outline=Value(outline,0,40),OutlineColor=borderColor.Text,
                Smooth=smooth.IsChecked==true,Italic=italic.IsChecked==true,Underline=underline.IsChecked==true,Strike=strike.IsChecked==true,Align=align.SelectedIndex,
                VerticalText=verticalText.SelectedIndex,Closed=closed.IsChecked==true,Join=join.SelectedIndex,Pattern=pattern.SelectedIndex,Bracket=bracket.SelectedIndex,HorizontalBracket=horizontalBracket.IsChecked==true,
                HighlightShape=shape.SelectedIndex,HighlightBorder=highlightEdge.IsChecked==true,Inset=Value(inset,0,128),LensGlow=glow.IsChecked==true,
                Feather=Value(feather,0,64),EraseColor=erase.IsChecked==true,ArrowText=arrowText.IsChecked==true,BadgeRadius=Value(badgeRadius,0,1000),
                ShadeX=Value(depthX,-100,100),ShadowBlur=Value(blur,0,64),SeparateColors=useColors.IsChecked==true,Fore=fore.Text,Border=border.Text,Gradient=gradient.IsChecked==true,
                Arc=Value(arc,-220,220),Leading=Value(spacing,60,500)/100d,Padding=Value(padding,0,200),Background=bg.Text,Badge=badge.SelectedIndex,Cursor=cursor.SelectedIndex,Click=click.SelectedIndex,
                Shadow=shadow.IsChecked==true,Depth=Value(depth,-100,100),ShadowStrength=Value(strength,0,100),Radius=Value(radius,0,1000),
                Magnification=Value(zoomPercent,100,1600)/100d,Rotation=Value(rotation,-360,360)};
        }
        void Preview(){
            try{
                var s=Read();
                sample.Source=Raster(450,88,dc=>{
                    dc.DrawRectangle(Brush("#E9EFF5"),null,new Rect(0,0,450,88));
                    if(curvePreview){
                        var linePreview=Relayout((Active is {Kind:"curved",Text.Length:<=300} active?active:new Mark{Kind="curved",Text="Prism · 弧形文字",Ink=ink}) with{
                            A=new Point(),Size=25,Style=s});
                        double ratio=Math.Min(1,Math.Min(415/linePreview.Box.Width,72/linePreview.Box.Height));
                        dc.PushTransform(new TranslateTransform(225,44));
                        dc.PushTransform(new ScaleTransform(ratio,ratio));
                        DrawMark(dc,linePreview.Translate(new Point()-Center(linePreview.Box)));
                        dc.Pop();dc.Pop();return;
                    }
                    DrawMark(dc,new Mark{Kind=tabs.SelectedIndex==4?"highlight":s.Pattern==0?"line":"wave",A=new Point(14,tabs.SelectedIndex==4?14:43),B=new Point(126,tabs.SelectedIndex==4?74:43),Style=s,Ink=ink,Line=line});
                    DrawMark(dc,new Mark{Kind="boxtext",Text="标注 · Aa",Size=18,Ink=ink,Style=s,A=new Point(142,18),B=new Point(276,70),Line=2});
                    DrawMark(dc,Relayout(new Mark{Kind="step",A=new Point(334,44),B=new Point(334,44),Text=StepText(Value(startAt,0,999),order.SelectedIndex),Size=22,Style=s,Ink=ink}));
                    DrawMark(dc,new Mark{Kind="pointer",A=new Point(393,28),B=new Point(423,64),Style=s,Ink=ink});
                });
            }catch(Exception){}
        }
        tabs.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,new SelectionChangedEventHandler((_,_)=>Preview()));
        tabs.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,_)=>Preview()));
        tabs.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,new RoutedEventHandler((_,_)=>Preview()));
        if(curvePreview)tabs.SelectedIndex=1;
        Preview();
        Buttons(win,panel,"应用",()=>{try{_=Read();return true;}catch(Exception ex){MessageBox.Show(win,ex.Message);return false;}});
        if(win.ShowDialog()!=true)return;
        look=Read();serial=Value(startAt,0,999);sequence=order.SelectedIndex;
        if(Active is {} m)Edit(Relayout(m with{Style=look}));
    }
}
