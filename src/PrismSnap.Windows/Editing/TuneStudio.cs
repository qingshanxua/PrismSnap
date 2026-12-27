using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;
using static PrismSnap.Kit;
namespace PrismSnap;

public partial class Artboard
{
    void TuneDialog(string mode)
    {
        bool spotlight=mode=="spotsettings",tone=mode is "color" or "illumination",light=mode=="illumination";
        string title=spotlight?"聚光灯":tone?light?"调整光照":"亮度与颜色":"锐化与模糊";
        var src=spotlight?Render():SelectionOrAll();
        int w=src.PixelWidth,h=src.PixelHeight;
        var prefs=((App)Application.Current).P;
        var options=(spotlight?SpotSettings:prefs.Tuning) with {};
        if(mode=="soften")options.Mode=2;
        else if(!spotlight&&!tone&&options.Mode==2)options.Mode=1;
        if(light&&options.Light==0)options.Light=60;
        var root=new DockPanel{Background=B("#F5F8FA")};
        var win=Dialog(Window.GetWindow(this),title,Math.Clamp(SystemParameters.WorkArea.Width-42,700,1110),root);
        win.ResizeMode=ResizeMode.CanResize;win.SizeToContent=SizeToContent.Manual;
        win.Height=Math.Clamp(SystemParameters.WorkArea.Height-55,466,690);win.MinHeight=405;win.MinWidth=682;
        var left=new Image{Stretch=Stretch.Fill,Name="BeforeTune"};var right=new Image{Stretch=Stretch.Fill,Name="AfterTune"};
        var stage=new Grid{Background=Checker()};
        stage.ColumnDefinitions.Add(new ColumnDefinition());stage.ColumnDefinitions.Add(new ColumnDefinition());
        ScrollViewer Pane(Image image,string caption,int column)
        {
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            var container=new Grid();Grid.SetColumn(container,column);stage.Children.Add(container);
            var scroll=new ScrollViewer{Name=column==0?"BeforePane":"AfterPane",VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Content=image};
            container.Children.Add(scroll);
            var name=Box(T(caption,12,"White",true),"#CD152838",5,6,false);
            name.HorizontalAlignment=HorizontalAlignment.Left;name.VerticalAlignment=VerticalAlignment.Top;name.IsHitTestVisible=false;container.Children.Add(name.Space(9,9));
            Point? start=null;double sx=0,sy=0;
            image.MouseLeftButtonDown+=(_,e)=>{start=ReadPoint(e,stage);sx=scroll.HorizontalOffset;sy=scroll.VerticalOffset;if(inputOverride==null)image.CaptureMouse();};
            image.MouseMove+=(_,e)=>{if(start is not {} p)return;Vector delta=ReadPoint(e,stage)-p;scroll.ScrollToHorizontalOffset(sx-delta.X);scroll.ScrollToVerticalOffset(sy-delta.Y);};
            image.MouseLeftButtonUp+=(_,_)=>{start=null;image.ReleaseMouseCapture();};image.LostMouseCapture+=(_,_)=>start=null;
            image.Cursor=Cursors.Hand;return scroll;
        }
        var before=Pane(left,"调整前",0);var after=Pane(right,"调整后",1);
        void Sync(ScrollViewer source,ScrollViewer target)
        {
            if(!options.Split)return;
            if(Math.Abs(source.HorizontalOffset-target.HorizontalOffset)>1)target.ScrollToHorizontalOffset(source.HorizontalOffset);
            if(Math.Abs(source.VerticalOffset-target.VerticalOffset)>1)target.ScrollToVerticalOffset(source.VerticalOffset);
        }
        before.ScrollChanged+=(_,_)=>Sync(before,after);after.ScrollChanged+=(_,_)=>Sync(after,before);
        var side=new StackPanel{Margin=new Thickness(16,14,16,17)};
        var props=new ScrollViewer{Width=293,Content=side,Background=Brushes.White,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var preview=src;
        double zoom=0;bool init=true,held=false;
        var pct=T("",12,Kit.Muted);var message=T("",12,Kit.Muted);message.TextTrimming=TextTrimming.CharacterEllipsis;
        var split=new CheckBox{Content="并排",IsChecked=options.Split,VerticalAlignment=VerticalAlignment.Center};
        var save=new CheckBox{Content="保存设置",VerticalAlignment=VerticalAlignment.Center};
        var refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(65)};
        void Layout()
        {
            ((FrameworkElement)stage.Children[0]).Visibility=options.Split?Visibility.Visible:Visibility.Collapsed;
            stage.ColumnDefinitions[0].Width=new GridLength(options.Split?1:0,GridUnitType.Star);
            double fit=Math.Min(Math.Max(1,stage.ActualWidth/(options.Split?2:1)-2)/w,Math.Max(1,stage.ActualHeight-2)/h);
            double r=zoom>0?zoom/VisualTreeHelper.GetDpi(stage).DpiScaleX:fit;
            right.Width=left.Width=w*r;right.Height=left.Height=h*r;pct.Text=(r*VisualTreeHelper.GetDpi(stage).DpiScaleX).ToString("P0");
        }
        BitmapSource RenderView(BitmapSource input,double factor)
        {
            int Radius(int n)=>Math.Max(1,(int)Math.Round(n*factor));
            if(spotlight){
                Geometry g=HasSelection?new GeometryGroup{Transform=new ScaleTransform(input.PixelWidth/(double)w,input.PixelHeight/(double)h),Children={Region}}:
                    new EllipseGeometry(new Rect(input.PixelWidth*.2,input.PixelHeight*.24,input.PixelWidth*.6,input.PixelHeight*.52));
                return SpotResult(input,g,options,ink,factor);
            }
            if(tone){
                var result=light&&options.Light!=0?Tune(input,"illumination",Radius(options.LightRadius),options.Light):input;
                return ColorAdjust(result,options);
            }
            bool blur=options.Mode==2;
            return ContrastDetail(input,options.Mode,Radius(blur?options.SoftRadius:options.SharpRadius),blur?options.SoftAmount:options.SharpAmount,options.Threshold);
        }
        void Refresh()
        {
            refresh.Stop();
            try{
                double f=zoom==0?Math.Min(1,Math.Min(1100d/w,680d/h)):1;
                int sw=Math.Max(1,(int)Math.Round(w*f)),sh=Math.Max(1,(int)Math.Round(h*f));
                var small=f==1?src:Raster(sw,sh,d=>d.DrawImage(src,new Rect(0,0,sw,sh)));
                preview=RenderView(small,f);left.Source=small;right.Source=held?small:preview;
                message.Text=$"{w} × {h} px    ·    "+(HasSelection&&!spotlight?"当前选区":"整幅图像")+(f<1?"    ·    缩略预览":"");
                Layout();
            }catch(Exception e){message.Text=e.GetBaseException().Message;}
        }
        refresh.Tick+=(_,_)=>Refresh();
        win.Closed+=(_,_)=>refresh.Stop();
        void Queue(){if(init)return;refresh.Stop();refresh.Start();}
        void Zoom(double n){zoom=n==0?0:Math.Clamp(n,.04,12);Layout();Queue();}
        var original=Kit.Btn("按住看原图",()=>{});
        void Hold(bool value){held=value;right.Source=held?left.Source:preview;}
        original.PreviewMouseLeftButtonDown+=(_,_)=>Hold(true);original.PreviewMouseLeftButtonUp+=(_,_)=>Hold(false);
        original.LostMouseCapture+=(_,_)=>Hold(false);win.Deactivated+=(_,_)=>Hold(false);
        var header=new DockPanel{Margin=new Thickness(13,9,13,9)};
        var buttons=Row(split,original.Space(9),Kit.Btn("全屏",()=>EffectViewer(win,src,RenderView(src,1))),
            Kit.Btn("−",()=>Zoom((zoom>0?zoom:1)/1.25)),pct.Space(5,0,5),Kit.Btn("+",()=>Zoom((zoom>0?zoom:1)*1.25)),Kit.Btn("1∶1",()=>Zoom(1)),Kit.Btn("适应",()=>Zoom(0)));
        DockPanel.SetDock(buttons,Dock.Right);header.Children.Add(buttons);
        header.Children.Add(T(title,18,Ink,true).Space(7,0));DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var footer=new DockPanel{Margin=new Thickness(17,10,14,10)};
        var close=Kit.Btn("取消",win.Close);var ok=Kit.Btn(spotlight&&!HasSelection?"开始框选":"应用",()=>win.DialogResult=true,"primary");
        var actions=Row(save,Kit.Btn("全部重置",Reset).Space(12),close,ok.Space(8));DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);footer.Children.Add(message);
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);DockPanel.SetDock(props,Dock.Right);root.Children.Add(props);root.Children.Add(stage);
        split.Click+=(_,_)=>{options.Split=split.IsChecked==true;Layout();};
        stage.SizeChanged+=(_,_)=>Layout();
        stage.PreviewMouseWheel+=(_,e)=>{if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;Zoom((zoom==0?1:zoom)*(e.Delta>0?1.25:.8));e.Handled=true;};
        void Heading(string s){side.Children.Add(T(s,13,Teal,true).Space(0,3,0,8));}
        void Field(string name,int initValue,int low,int high,Action<int> set)
        {
            var label=T(name,13,Ink);label.Width=59;
            var number=new TextBox{Text=initValue.ToString(),Width=45,TextAlignment=TextAlignment.Center,Padding=new Thickness(2,4,2,4),FontSize=12};
            var bar=new Slider{Minimum=low,Maximum=high,Value=initValue,TickFrequency=1,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center};
            var row=new DockPanel{Margin=new Thickness(0,2,0,7)};
            row.Children.Add(label);DockPanel.SetDock(number,Dock.Right);row.Children.Add(number.Space(6));row.Children.Add(bar);side.Children.Add(row);
            bool busy=false;
            bar.ValueChanged+=(_,_)=>{int v=(int)Math.Round(bar.Value);if(!busy)number.Text=v.ToString();set(v);Queue();};
            bar.PreviewMouseWheel+=(_,e)=>{if(e.Delta==0)return;bar.Value+=Math.Sign(e.Delta);e.Handled=true;};
            number.TextChanged+=(_,_)=>{if(!int.TryParse(number.Text,out int v))return;busy=true;bar.Value=Math.Clamp(v,low,high);busy=false;};
            number.LostFocus+=(_,_)=>number.Text=((int)bar.Value).ToString();
        }
        void Fields()
        {
            side.Children.Clear();
            if(spotlight){
                Heading("聚光灯外侧");
                Field("亮度",100-options.Darkness,0,100,v=>options.Darkness=100-v);
                Field("模糊",options.BackBlur,0,100,v=>options.BackBlur=v);
                Field("羽化",options.Feather,0,100,v=>options.Feather=v);
                var gray=new CheckBox{Content="背景灰度",IsChecked=options.Gray,VerticalAlignment=VerticalAlignment.Center};
                gray.Click+=(_,_)=>{options.Gray=gray.IsChecked==true;Queue();};
                var patch=new Border{Width=26,Height=22,CornerRadius=new CornerRadius(4),Background=B(options.Back)};
                side.Children.Add(Row(patch,Kit.Btn("背景色…",()=>{
                    using var picker=new System.Windows.Forms.ColorDialog{FullOpen=true};
                    if(picker.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                    var c=picker.Color;options.Back=$"#{c.R:X2}{c.G:X2}{c.B:X2}";patch.Background=B(options.Back);Queue();
                }),gray.Space(8)).Space(0,6,0,21));
                Heading("轮廓");
                Field("描边",options.Border,0,40,v=>options.Border=v);
                var pen=new CheckBox{Content="使用当前画笔色",IsChecked=options.PenColor};
                pen.Click+=(_,_)=>{options.PenColor=pen.IsChecked==true;Queue();};side.Children.Add(pen.Space(0,6));return;
            }
            if(!tone){
                Heading("处理方式");
                var kinds=new ComboBox{ItemsSource=new[]{"锐化","USM 锐化","模糊"},SelectedIndex=options.Mode};
                kinds.SelectionChanged+=(_,_)=>{options.Mode=kinds.SelectedIndex;Fields();Queue();};
                side.Children.Add(kinds.Space(0,0,0,18));
                if(options.Mode==2){
                    Field("半径",options.SoftRadius,1,128,v=>options.SoftRadius=v);
                    Field("强度",options.SoftAmount,0,100,v=>options.SoftAmount=v);
                }else{
                    Field("半径",options.SharpRadius,1,128,v=>options.SharpRadius=v);
                    Field("强度",options.SharpAmount,0,350,v=>options.SharpAmount=v);
                    if(options.Mode==1)Field("阈值",options.Threshold,0,100,v=>options.Threshold=v);
                }
                return;
            }
            if(light){
                Heading("局部光照");
                Field("半径",options.LightRadius,1,128,v=>options.LightRadius=v);Field("强度",options.Light,0,100,v=>options.Light=v);
            }
            Heading("明暗");
            Field("亮度",options.Exposure,-100,100,v=>options.Exposure=v);
            Field("对比度",options.Contrast,-100,100,v=>options.Contrast=v);
            Field("伽马 %",options.Gamma,10,350,v=>options.Gamma=v);
            Field("暗部",options.Shadows,-100,100,v=>options.Shadows=v);
            Field("亮部",options.Highlights,-100,100,v=>options.Highlights=v);
            Heading("颜色通道");
            Field("红色",options.Red,-100,100,v=>options.Red=v);
            Field("绿色",options.Green,-100,100,v=>options.Green=v);
            Field("蓝色",options.Blue,-100,100,v=>options.Blue=v);
            Field("色相 °",options.Hue,-180,180,v=>options.Hue=v);
            Field("饱和度",options.Saturation,-100,100,v=>options.Saturation=v);
        }
        void Reset()
        {
            options=options.Restore(mode);Fields();Refresh();
        }
        Fields();init=false;Refresh();
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.F11){EffectViewer(win,src,RenderView(src,1));e.Handled=true;}else if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control)win.DialogResult=true;};
        if(win.ShowDialog()!=true)return;
        if(save.IsChecked==true){prefs.Tuning=options;prefs.Save();}
        if(spotlight){currentSpot=options;Run("spotlight");}
        else FilterSelection(b=>RenderView(b,1));
    }
}
