using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;

internal sealed partial class App
{
    sealed record WatermarkView(Func<EdgePlan> Settings,Func<WatermarkPlacement> Geometry,Func<Point,Point> Screen,
        Func<Point,int,bool> Press,Action<Point> Move,Func<Point,int,bool> Wheel,Action Release,
        ScrollViewer Options,Border Handle,CheckBox Original,Slider Percent,Button Apply);
    internal static BitmapSource DecorSample()=>Images.Draw(680,400,d=>{
        d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(13,102,105),Color.FromRgb(64,158,163),25),null,new Rect(0,0,680,400));
        d.PushOpacity(.16);d.DrawEllipse(Brushes.White,null,new Point(596,46),203,203);d.DrawEllipse(Brushes.White,null,new Point(572,366),132,132);d.Pop();
        void Line(string s,double y,int size)=>d.DrawText(new FormattedText(s,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),size,Brushes.White,1),new Point(48,y));
        Line("PRISMSNAP     /     02",53,21);Line("棱镜截图",158,57);Line("添加标题与水印",254,26);
    });
    internal Window DecorPanel(Window? owner,BitmapSource image,bool title,TitleBand h,EdgePlan e,Action<TitleBand,EdgePlan,BitmapSource> ok,bool settings=false)
    {
        h=h with{};e=e with{};
        var area=SystemParameters.WorkArea;
        var shell=new DockPanel{Margin=new Thickness(19,17,19,17)};
        var win=Dialog(owner,title?"图外标题":"边缘与图片水印",Math.Min(949,area.Width-12),shell);
        win.SizeToContent=SizeToContent.Manual;win.Height=Math.Min(679,area.Height-14);win.ResizeMode=ResizeMode.CanResize;
        win.MinWidth=Math.Min(735,win.Width);win.MinHeight=Math.Min(440,win.Height);
        var pane=Col();var stage=new Image{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly};
        var note=T("",12,Muted);note.TextWrapping=TextWrapping.Wrap;
        var error=T("",12,"#AE4327");error.TextWrapping=TextWrapping.Wrap;error.MaxWidth=345;
        var content=new Grid();content.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        content.ColumnDefinitions.Add(new(){Width=new GridLength(471)});
        var right=Box(new ScrollViewer{Content=pane,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto},"White",10,13);
        Grid.SetColumn(right,1);
        var preview=new DockPanel();
        var header=Row(T("效果预览",16,Ink,true)).Space(0,0,0,12);
        DockPanel.SetDock(header,Dock.Top);preview.Children.Add(header);
        DockPanel.SetDock(note,Dock.Bottom);preview.Children.Add(note.Space(0,12,0,2));
        var holder=new Grid{ClipToBounds=true};holder.Children.Add(stage);
        var handles=new Canvas{IsHitTestVisible=false};holder.Children.Add(handles);
        var grip=Box(new Border{Background=B(Teal),Width=8,Height=8,CornerRadius=new CornerRadius(1)},"White",3,2,true);
        grip.Visibility=Visibility.Hidden;handles.Children.Add(grip);
        var frame=Box(holder,"#DCE5E9",6,12,false);preview.Children.Add(frame);
        content.Children.Add(preview.Space(0,2,16));content.Children.Add(right);
        var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(135)};
        int w=image.PixelWidth,hh=image.PixelHeight;
        double scale=Math.Min(1,Math.Min(900d/w,750d/hh));
        var small=scale>=1?image:Images.Draw(Math.Max(1,(int)(w*scale)),Math.Max(1,(int)(hh*scale)),d=>d.DrawImage(image,new Rect(0,0,Math.Max(1,(int)(w*scale)),Math.Max(1,(int)(hh*scale)))));
        BitmapSource? mark=null;string path="";
        ComboBox? preset=null;Slider? sizeControl=null;CheckBox? natural=null;
        Vector? grab=null;WatermarkPlacement? corner=null;
        bool syncing=false,overLogo=false,reveal=false;
        BitmapSource Compose(bool full)
        {
            var source=full?image:small;
            if(title)
            {
                if(full&&string.IsNullOrEmpty(h.Format(DateTime.Now)))throw new InvalidOperationException("请填写页眉或标题。");
                return Artboard.AddTitle(source,h,DateTime.Now,null,full?1:scale);
            }
            if(e.Logo&&(mark==null||path!=e.File)){mark=Images.Load(e.File);path=e.File;}
            return Artboard.TrimImage(source,e,full?1:scale,mark);
        }
        void Show(){
            tick.Stop();
            try{
                var img=Compose(false);stage.Source=img;error.Text="";
                note.Text=UiLanguage.Text("原图")+$" {w} × {hh} px    ·    "+(scale==1?UiLanguage.Text("处理结果")+$" {img.PixelWidth} × {img.PixelHeight} px":UiLanguage.Text("按比例预览"))+"\n"+
                    UiLanguage.Text(!title&&e.Logo?"拖动水印定位，拖右下角或滚轮调大小。双击恢复原始尺寸，按住空白处查看原图。":"按住预览区查看原图");
                PaintGrip();
            }catch(Exception ex){error.Text=ex.GetBaseException().Message;}
        }
        tick.Tick+=(_,_)=>Show();win.Closed+=(_,_)=>tick.Stop();
        void Change(){tick.Stop();tick.Start();}
        Size Viewport()=>new(stage.ActualWidth,stage.ActualHeight);
        bool Ready()=>!title&&e.Logo&&mark!=null&&e.File==path&&!reveal&&stage.Source is BitmapSource&&stage.ActualWidth>0&&stage.ActualHeight>0;
        WatermarkPlacement Layout()=>WatermarkPlacement.Compute(small,mark!,e,scale);
        Point Display(Point point)=>Layout().ToDisplay(point,Viewport(),(BitmapSource)stage.Source);
        void PaintGrip(){
            if(!Ready()||!(overLogo||grab!=null||corner!=null)){grip.Visibility=Visibility.Hidden;return;}
            var p=stage.TranslatePoint(Display(Layout().Target.BottomRight),handles);
            Canvas.SetLeft(grip,p.X-7);Canvas.SetTop(grip,p.Y-7);grip.Visibility=Visibility.Visible;
        }
        stage.SizeChanged+=(_,_)=>PaintGrip();holder.SizeChanged+=(_,_)=>PaintGrip();
        bool Hit(Point point,out Point imagePoint,out bool nearCorner){
            nearCorner=false;imagePoint=default;if(!Ready())return false;
            var bounds=Layout();
            imagePoint=bounds.ToInput(point,Viewport(),(BitmapSource)stage.Source);
            Point edge=Display(bounds.Target.BottomRight);
            var mid=Display(bounds.Midpoint);
            bool outside=point.X>=edge.X||point.Y>=edge.Y;
            nearCorner=Math.Abs(edge.X-point.X)<=9&&Math.Abs(edge.Y-point.Y)<=9&&
                (outside||(point-mid).Length>(point-edge).Length);
            return nearCorner||bounds.Target.Contains(imagePoint);
        }
        void Reflect(){
            syncing=true;
            try{
                if(preset!=null)preset.SelectedIndex=e.Anchor;
                if(natural!=null)natural.IsChecked=e.OriginalPixels;
                if(sizeControl!=null){sizeControl.Value=e.Size;sizeControl.IsEnabled=!e.OriginalPixels;}
            }finally{syncing=false;}
        }
        bool DownLogo(Point at,int clicks){
            if(!Hit(at,out var p,out var edge)){tick.Stop();reveal=true;stage.Source=small;grab=null;corner=null;PaintGrip();return true;}
            var layout=Layout();overLogo=true;
            if(clicks>=2){
                layout.Resize(small,mark!,e,scale,0,true);
                grab=null;corner=null;Reflect();Show();return false;
            }
            if(edge)corner=layout;else grab=p-layout.Target.TopLeft;
            PaintGrip();return true;
        }
        void MoveLogo(Point at){
            overLogo=Hit(at,out var p,out var edge);
            frame.Cursor=edge||corner!=null?Cursors.SizeNWSE:overLogo||grab!=null?Cursors.SizeAll:Cursors.Arrow;
            if(Ready()&&(corner!=null||grab!=null)){
                if(corner is {} fixedStart)fixedStart.DragCorner(small,mark!,e,scale,p);
                else if(grab is {} start)Layout().Position(e,p-start);
                Reflect();if(!tick.IsEnabled)tick.Start();
            }
            PaintGrip();
        }
        bool WheelLogo(Point at,int delta){
            if(!Hit(at,out _,out _)||delta==0)return false;
            var layout=Layout();
            int step=(e.OriginalPixels?(int)Math.Round(layout.RelativeWidth):e.Size)+Math.Sign(delta)*2;
            layout.Resize(small,mark!,e,scale,step,false);
            overLogo=true;Reflect();Show();return true;
        }
        void EndLogo(){grab=null;corner=null;reveal=false;overLogo=frame.IsMouseOver;Show();}
        frame.MouseLeftButtonDown+=(_,a)=>{
            if(DownLogo(a.GetPosition(stage),a.ClickCount)&&!frame.CaptureMouse())EndLogo();
            a.Handled=true;
        };
        frame.MouseMove+=(_,a)=>MoveLogo(a.GetPosition(stage));
        frame.MouseLeave+=(_,_)=>{overLogo=false;PaintGrip();};
        frame.PreviewMouseWheel+=(_,a)=>{if(WheelLogo(a.GetPosition(stage),a.Delta))a.Handled=true;};
        frame.MouseLeftButtonUp+=(_,_)=>frame.ReleaseMouseCapture();
        frame.LostMouseCapture+=(_,_)=>EndLogo();
        CheckBox Flagged(string name,bool on,Action<bool> set)
        {
            var c=Toggle(name,on);c.Click+=(_,_)=>{set(IsOn(c));Change();};return c;
        }
        ComboBox Options(int initial,Action<int> apply,params string[] choices)
        {
            var c=Choice(choices,initial);c.Width=178;c.SelectionChanged+=(_,_)=>{apply(c.SelectedIndex);Change();};return c;
        }
        FrameworkElement ColorField(string s,Action<string> apply)
        {
            var t=Field(s,110);t.TextChanged+=(_,_)=>{apply(t.Text);Change();};return ChooseColorField(t);
        }
        StackPanel Slide(string label,int value,int lo,int hi,Action<int> apply,string unit=" px")
        {
            var slider=new Slider{Minimum=lo,Maximum=hi,Value=value,TickFrequency=1,IsSnapToTickEnabled=true,Width=210,SmallChange=1,VerticalAlignment=VerticalAlignment.Center};
            if(label=="相对宽度")sizeControl=slider;
            var text=T(value+unit,12,Teal,true);text.Width=65;text.TextAlignment=TextAlignment.Right;
            slider.ValueChanged+=(_,_)=>{apply((int)slider.Value);text.Text=(int)slider.Value+unit;Change();};
            return Setting(label,slider,text).Space(0,7,0,7);
        }
        StackPanel Sides(string label,int mask,Action<int> apply)
        {
            var r=Row();int at=1;
            foreach(var side in new[]{"左","上","右","下"}){
                int bit=at;at*=2;r.Children.Add(Flagged(side,(mask&bit)!=0,on=>{mask=on?mask|bit:mask&~bit;apply(mask);}));
            }
            return Setting(label,r);
        }
        void Add(params UIElement[] items){foreach(var p in items)pane.Children.Add(p);}
        TextBlock Sub(string s)=>T(s,15,Ink,true).Space(0,10,0,6);
        void UpdateSizeMode(bool enabled){
            e.OriginalPixels=enabled;
            if(sizeControl!=null)sizeControl.IsEnabled=!enabled;
        }
        void Fill()
        {
            pane.Children.Clear();
            if(title)
            {
                var heading=Field(h.Header,283);heading.TextChanged+=(_,_)=>{h.Header=heading.Text;Change();};
                void Token(string token){int pos=heading.SelectionStart;heading.SelectedText=token;heading.Select(pos+token.Length,0);heading.Focus();}
                var body=Field(h.Body,282);body.Height=72;body.AcceptsReturn=true;body.TextWrapping=TextWrapping.Wrap;body.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;body.IsEnabled=!h.HeaderOnly;
                body.TextChanged+=(_,_)=>{h.Body=body.Text;Change();};
                var fonts=new ComboBox{ItemsSource=Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(f=>f).ToArray(),IsEditable=true,Text=h.Font,Width=260};
                fonts.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>{h.Font=fonts.Text;Change();}));
                Add(T("页眉和标题",16,Ink,true),Setting("页眉",heading),Row(Btn("日期",()=>Token("{date}")),Btn("时间",()=>Token("{time}")),Btn("计算机名",()=>Token("{computer}")),Btn("用户名",()=>Token("{user}"))).Space(104),
                    Setting("标题",body),Flagged("只添加页眉，捕捉后跳过标题输入",h.HeaderOnly,v=>{h.HeaderOnly=v;body.IsEnabled=!v;}),
                    Setting("放置位置",Options(h.Above?0:1,v=>h.Above=v==0,"图像上方","图像下方")),
                    Setting("文字对齐",Options(h.Alignment,v=>h.Alignment=v,"左对齐","居中","右对齐")),Sub("字体与样式"),Setting("字体",fonts),
                    Row(Flagged("粗体",h.Bold,v=>h.Bold=v),Flagged("斜体",h.Italic,v=>h.Italic=v),Flagged("下划线",h.Underline,v=>h.Underline=v),Flagged("删除线",h.Strike,v=>h.Strike=v)),
                    Slide("字号",h.Size,6,160,v=>h.Size=v),Slide("内间距",h.Gap,0,90,v=>h.Gap=v),
                    Setting("边框",Options(h.Style,v=>h.Style=v,"矩形","分隔线","无")),Slide("边框宽度",h.Outline,0,20,v=>h.Outline=v),
                    Setting("文字颜色",ColorField(h.Text,v=>h.Text=v)),Setting("底色",ColorField(h.Paper,v=>h.Paper=v)),Setting("边框颜色",ColorField(h.Border,v=>h.Border=v)));
            }
            else
            {
                var logo=Field(Testing?Path.GetFileName(e.File):e.File,208);logo.TextChanged+=(_,_)=>{e.File=logo.Text;Change();};
                var use=Flagged("添加图片水印",e.Logo,v=>e.Logo=v);
                var open=Btn("浏览…",()=>{
                    var file=new OpenFileDialog{Title="选择水印图片",Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.gif;*.webp;*.ico|所有文件|*.*"};
                    if(file.ShowDialog(win)!=true)return;
                    e.Logo=true;use.IsChecked=true;logo.Text=file.FileName;Change();
                });
                Add(T("边缘处理",16,Ink,true),Sides("撕边",e.Tear,v=>e.Tear=v),Slide("撕裂深度",e.TearDepth,1,120,v=>e.TearDepth=v),
                    Sides("渐隐",e.Fade,v=>e.Fade=v),Slide("渐隐深度",e.FadeDepth,1,250,v=>e.FadeDepth=v),
                    Flagged("增加外边框",e.Outline,v=>e.Outline=v),Slide("边框宽度",e.Thickness,1,120,v=>e.Thickness=v),
                    Setting("边框颜色",ColorField(e.Color,v=>e.Color=v)),Sub("阴影与背景"),Row(Flagged("添加投影",e.Shadow,v=>e.Shadow=v),Flagged("保留透明背景",e.Transparent,v=>e.Transparent=v)),
                    Slide("水平偏移",e.DepthX,-100,100,v=>e.DepthX=v),Slide("垂直偏移",e.DepthY,-100,100,v=>e.DepthY=v),
                    Slide("柔化半径",e.Blur,0,90,v=>e.Blur=v),Slide("阴影浓度",e.Darkness,0,100,v=>e.Darkness=v,"%"),
                    Setting("阴影颜色",ColorField(e.Shade,v=>e.Shade=v)),Setting("背景色",ColorField(e.Paper,v=>e.Paper=v)),
                    Sub("图片水印"),Row(use,(natural=Flagged("使用水印原始像素",e.OriginalPixels,UpdateSizeMode)).Space(14)),Setting("图像",logo,open.Space(5)),Setting("放置位置",preset=Options(e.Anchor,v=>e.Anchor=v,"左上","中上","右上","左中","正中","右中","左下","中下","右下","自由位置")),
                    Slide("相对宽度",e.Size,1,100,v=>{if(!syncing)e.Size=v;},"%"),Slide("不透明度",e.Opacity,1,100,v=>e.Opacity=v,"%"),Slide("边距",e.Inset,0,160,v=>e.Inset=v));
                Reflect();
            }
        }
        var auto=Flagged("捕捉完成后自动添加",title?h.Auto:e.Auto,v=>{if(title)h.Auto=v;else e.Auto=v;});
        var reset=Btn("重置",()=>{if(title)h=new();else e=new();auto.IsChecked=false;Fill();Show();});
        var confirm=Btn(settings?"保存样式":"应用",()=>{
            try{var result=Compose(!settings);ok(h,e,result);win.DialogResult=true;}
            catch(Exception ex){error.Text=ex.GetBaseException().Message;}
        },"primary");
        var actions=new DockPanel();
        var buttons=Row(reset,Btn("取消",win.Close).Space(5,0,7),confirm);DockPanel.SetDock(buttons,Dock.Right);actions.Children.Add(buttons);
        actions.Children.Add(auto);actions.Children.Add(error);
        DockPanel.SetDock(actions,Dock.Bottom);shell.Children.Add(actions.Space(0,14));shell.Children.Add(content);
        Fill();Show();
        if(Testing&&!title)win.Tag=new WatermarkView(()=>e,()=>Layout(),Display,DownLogo,MoveLogo,WheelLogo,EndLogo,
            (ScrollViewer)right.Child,grip,natural!,sizeControl!,confirm);
        return win;
    }

    internal void DecorationOptions(Window? parent,bool title)
    {
        DecorPanel(parent,DecorSample(),title,P.Heading,P.Trim,(h,e,_)=>{P.Heading=h;P.Trim=e;P.Save();},true).ShowDialog();
    }
}
