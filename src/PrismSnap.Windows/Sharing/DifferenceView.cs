using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using static PrismSnap.Kit;
using Path=System.IO.Path;

namespace PrismSnap;

internal sealed partial class Desk
{
    void CompareImages()
    {
        var compare=new DifferenceView(this,Current);
        compare.ShowDialog();
    }

    sealed class DifferenceView:Window
    {
        readonly Desk host;
        readonly List<InputImage> options=new();
        sealed record InputImage(string Label,string? Path,Func<BitmapSource> Read);
        readonly ComboBox a=UiLanguage.Preserve(new ComboBox{Name="LeftSource"});
        readonly ComboBox b=UiLanguage.Preserve(new ComboBox{Name="RightSource"});
        readonly ComboBox mode=new(){Name="DeltaMode",Width=138};
        readonly ComboBox zoom=new(){Name="DeltaZoom",Width=105};
        readonly Slider cut=new(){Name="DeltaSplit",Minimum=0,Maximum=100,Value=50,Width=115,VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true};
        readonly Slider limit=new(){Name="DeltaLimit",Minimum=0,Maximum=255,Value=0,Width=130,TickFrequency=1,IsSnapToTickEnabled=true,
            VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true};
        readonly TextBlock limitText=T("0",13,Teal,true),caption=T("",13,Muted),dimensionsA=T("",12,Muted),dimensionsB=T("",12,Muted);
        readonly TextBlock changed=T("—",19,Teal,true),percent=T("—",19,Ink,true),largest=T("—",19,Ink,true),mean=T("—",19,Ink,true);
        readonly TextBlock sample=UiLanguage.Preserve(T("",13,"#E7F2F6",true)),advice=T("",13,Muted);
        readonly TextBlock waiting=T("",15,"#E6F7FB",true);
        readonly ScrollViewer scroller=new(){Name="DeltaViewport",VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalContentAlignment=HorizontalAlignment.Center,
            VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(12),Focusable=false};
        readonly Canvas plane=new(){ClipToBounds=true,Background=Brushes.Transparent};
        readonly Rectangle guide=new(){Fill=B("#0A6A62"),IsHitTestVisible=false};
        readonly Border grip=new(){
            Width=35,Height=35,Background=B("#136F63"),CornerRadius=new CornerRadius(18),
            BorderThickness=new Thickness(2),BorderBrush=Brushes.White,IsHitTestVisible=false,
            Child=new System.Windows.Shapes.Path{Stroke=Brushes.White,StrokeThickness=1.9,StrokeLineJoin=PenLineJoin.Round,
                Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Data=Geometry.Parse("M6,1 L1,6 6,11 M13,1 L18,6 13,11")}
        };
        readonly Image picA=new(){Stretch=Stretch.Fill},picB=new(){Stretch=Stretch.Fill},errors=new(){Stretch=Stretch.Fill};
        readonly Button exportMap,exportStats;
        readonly Border legend;
        BitmapSource? first,second,heat;
        PixelDelta? result;
        PixelReport? report;
        bool ready,updating,closed;
        double scale=1;
        int Tol=>(int)Math.Round(limit.Value);
        CancellationTokenSource? pending,painting;
        bool dragging;
        Point? panOrigin;
        double left,top;
        internal PixelReport? Stats=>report;
        internal BitmapSource? Preview=>heat;
        internal double Scale=>scale;
        internal double Mix=>picA.Opacity;
        internal (Visibility,Visibility,Visibility) Panels=>(picA.Visibility,picB.Visibility,errors.Visibility);
        internal double Split=>Canvas.GetLeft(guide);
        static string L(string text)=>UiLanguage.Text(text);
        static Viewbox Fit(FrameworkElement child)=>new(){Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
            HorizontalAlignment=HorizontalAlignment.Left,Child=child};
        static UIElement KeyColor(string text,string color)=>Row(new Ellipse{Width=9,Height=9,Fill=B(color)},T(text,12,Ink).Space(6,0,15));
        static Border Metric(string title,TextBlock number){
            number.TextTrimming=TextTrimming.CharacterEllipsis;
            var t=T(title,12,Muted);t.TextTrimming=TextTrimming.CharacterEllipsis;t.ToolTip=title;
            return Box(Col(t,number.Space(0,2)),"White",7,10,false).Space(0,0,6);
        }
        public DifferenceView(Desk owner,Document? current)
        {
            host=owner;
            Title="像素对比   ·   PrismSnap";Background=B("#F2F6F8");Icon=App.Mark;
            var work=SystemParameters.WorkArea;
            Width=Math.Clamp(work.Width-44,650,1120);Height=Math.Clamp(work.Height-46,475,842);
            MinWidth=640;MinHeight=460;
            FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;
            if(owner.IsVisible){Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;}else WindowStartupLocation=WindowStartupLocation.CenterScreen;
            if(App.Testing){ShowActivated=false;ShowInTaskbar=false;Opacity=0;}
            var root=new DockPanel{Margin=new Thickness(17,14,17,15)};Content=root;
            void Attach(UIElement element,Dock side=Dock.Top){DockPanel.SetDock(element,side);root.Children.Add(element);}
            var choices=new Grid();
            choices.ColumnDefinitions.Add(new ColumnDefinition());
            choices.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            choices.ColumnDefinitions.Add(new ColumnDefinition());
            UIElement Picker(string id,ComboBox select,TextBlock size,string tint){
                var line=new DockPanel();
                var badge=Box(T(id,14,"White",true),tint,5,6,false).Space(0,0,6);
                var more=Btn("…",()=>OpenExtra(select),"flat","从文件选择对照图");more.Name="Pick"+id;more.FontWeight=FontWeights.Bold;
                size.MinWidth=63;
                DockPanel.SetDock(more,Dock.Right);DockPanel.SetDock(size,Dock.Right);
                line.Children.Add(badge);line.Children.Add(more);line.Children.Add(size.Space(8));line.Children.Add(select);
                select.VerticalAlignment=VerticalAlignment.Center;
                return line;
            }
            var swap=Btn("⇄",Swap,"flat","交换两张图").Space(8,0,8);
            swap.Name="SwapSources";swap.FontSize=19;
            var pickB=Picker("B",b,dimensionsB,"#6252A3");
            Grid.SetColumn(swap,1);Grid.SetColumn(pickB,2);
            choices.Children.Add(Picker("A",a,dimensionsA,Teal));choices.Children.Add(swap);choices.Children.Add(pickB);
            Attach(choices);
            mode.ItemsSource=new[]{"滑动对照","差异图","半透明叠放","A","B"}.Select(L).ToArray();mode.SelectedIndex=0;
            zoom.ItemsSource=new[]{L("适应窗口"),"25%","50%","100%","200%","400%","800%","1600%"};
            zoom.SelectedIndex=0;
            limitText.MinWidth=29;limit.ToolTip="最大通道差大于此值的像素计为不同";
            var toolbar=Row(mode,cut.Space(10),Rule().Space(14,0,14),T("容差",13,Muted),limit.Space(9),limitText.Space(9),
                Btn("归零",()=>limit.Value=0),Rule().Space(12,0,12),zoom,Btn("1∶1",()=>zoom.SelectedIndex=3).Space(4),
                T("滚轮缩放，右键拖动平移",12,Muted).Space(9));
            Attach(Fit(toolbar).Space(0,10,0,10));
            var strip=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=4,Margin=new Thickness(0,0,-6,0)};
            changed.Name="DeltaChanged";percent.Name="DeltaRate";largest.Name="DeltaPeak";mean.Name="DeltaMean";
            strip.Children.Add(Metric("差异像素",changed));strip.Children.Add(Metric("占比",percent));
            strip.Children.Add(Metric("最大通道差",largest));strip.Children.Add(Metric("平均绝对差",mean));
            var foot=new DockPanel();
            exportMap=Btn("导出差异图…",()=>Save(true));exportMap.Name="WriteMap";
            exportStats=Btn("保存报告…",()=>Save(false),"primary");exportStats.Name="WriteStats";
            var commands=Fit(Row(exportMap,exportStats.Space(7),Btn("关闭",Close).Space(5)));
            commands.MaxWidth=Width*.56;DockPanel.SetDock(commands,Dock.Right);foot.Children.Add(commands);
            caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.Name="DeltaCaption";
            foot.Children.Add(caption.Space(0,0,8));Attach(foot.Space(0,11),Dock.Bottom);
            Attach(strip.Space(0,8),Dock.Bottom);
            var labels=Fit(Row(KeyColor("阈值内","#182A37"),KeyColor("超过容差","#F69239"),KeyColor("仅 A","#2FCFC1"),KeyColor("仅 B","#9B8DFF")));
            legend=Box(labels,"Transparent",0,0,false);DockPanel.SetDock(legend,Dock.Left);
            advice.TextTrimming=TextTrimming.CharacterEllipsis;advice.HorizontalAlignment=HorizontalAlignment.Right;
            var status=new DockPanel();status.Children.Add(legend);status.Children.Add(advice);
            Attach(status.Space(0,8),Dock.Bottom);
            var stage=new DockPanel();
            sample.Name="DeltaSample";sample.TextTrimming=TextTrimming.CharacterEllipsis;sample.MinHeight=18;
            var cursorBar=Box(sample,"#1D303C",5,8,false);
            DockPanel.SetDock(cursorBar,Dock.Bottom);stage.Children.Add(cursorBar);
            plane.Children.Add(picB);plane.Children.Add(picA);plane.Children.Add(errors);plane.Children.Add(guide);plane.Children.Add(grip);
            scroller.Content=plane;
            var canvas=new Grid();canvas.Children.Add(scroller);
            waiting.Name="CompareHint";waiting.TextWrapping=TextWrapping.Wrap;waiting.MaxWidth=550;
            waiting.TextAlignment=TextAlignment.Center;waiting.HorizontalAlignment=HorizontalAlignment.Center;waiting.VerticalAlignment=VerticalAlignment.Center;
            canvas.Children.Add(waiting);stage.Children.Add(canvas);
            Attach(Box(stage,"#0F202B",9,5,false));
            foreach(var entry in owner.Docs.Where(d=>d.Space==owner.P.Space).OrderByDescending(d=>d==current))
                Add(new InputImage(entry.Title,entry.Path,()=>entry.Editor.Render()));
            if(options.Count>0)a.SelectedIndex=0;if(options.Count>1)b.SelectedIndex=1;
            a.SelectionChanged+=(_,_)=>RefreshPair();
            b.SelectionChanged+=(_,_)=>RefreshPair();
            mode.SelectionChanged+=(_,_)=>ApplyMode();
            cut.ValueChanged+=(_,_)=>ApplyMode();
            limit.ValueChanged+=(_,_)=>RefreshLimit();
            zoom.SelectionChanged+=(_,_)=>Reflow();
            scroller.SizeChanged+=(_,_)=>{if(zoom.SelectedIndex==0)Reflow();};
            DpiChanged+=(_,_)=>Dispatcher.BeginInvoke(new Action(Reflow));
            plane.MouseMove+=Over;plane.MouseDown+=Begin;plane.MouseUp+=End;
            plane.LostMouseCapture+=(_,_)=>{dragging=false;panOrigin=null;};
            scroller.PreviewMouseWheel+=Wheel;
            plane.AllowDrop=true;
            canvas.AllowDrop=true;
            canvas.Drop+=(_,e)=>{
                if(e.Data.GetData(DataFormats.FileDrop) is not string[] files||files.Length==0)return;
                if(files.Length==1)AddPath(files[0],a.SelectedIndex<0?a:b);
                else{AddPath(files[0],a);AddPath(files[1],b);}
                e.Handled=true;
            };
            PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
            Loaded+=(_,_)=>{ready=true;RefreshPair();};
            Closed+=(_,_)=>{closed=true;pending?.Cancel();painting?.Cancel();};
        }
        void Add(InputImage input)
        {
            options.Add(input);
            a.Items.Add(input.Label);b.Items.Add(input.Label);
        }
        void AddPath(string file,ComboBox into)
        {
            if(!File.Exists(file))return;
            string path=Path.GetFullPath(file);
            Add(new InputImage(Path.GetFileName(path),path,()=>Path.GetExtension(path).Equals(".prism",StringComparison.OrdinalIgnoreCase)?
                Artboard.LoadProject(path).Render():Images.Load(path)));
            into.SelectedIndex=options.Count-1;
        }
        void OpenExtra(ComboBox into)
        {
            var dlg=new OpenFileDialog{Filter=Images.OpenFilter,InitialDirectory=host.Folder,Title=L("从文件选择对照图")};
            var file=App.Testing&&host.TestOpenImages!=null?host.TestOpenImages(dlg)?.FirstOrDefault():dlg.ShowDialog(this)==true?dlg.FileName:null;
            if(file!=null)AddPath(file,into);
        }
        void Swap()
        {
            if(b.SelectedIndex<0)return;
            updating=true;
            (a.SelectedIndex,b.SelectedIndex)=(b.SelectedIndex,a.SelectedIndex);
            updating=false;RefreshPair();
        }
        void Note(string text)
        {
            waiting.Text=L(text);waiting.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
            plane.Visibility=text==""?Visibility.Visible:Visibility.Hidden;
        }
        static string SizeOf(BitmapSource frame)=>$"{frame.PixelWidth} × {frame.PixelHeight}";
        async void RefreshPair()
        {
            if(!ready||updating||closed)return;
            pending?.Cancel();painting?.Cancel();
            exportMap.IsEnabled=exportStats.IsEnabled=false;
            result=null;report=null;first=second=heat=null;picA.Source=picB.Source=errors.Source=null;
            changed.Text=percent.Text=largest.Text=mean.Text="—";
            caption.Text=advice.Text=sample.Text="";
            dimensionsA.Text=dimensionsB.Text="";
            if(a.SelectedIndex<0||b.SelectedIndex<0){
                Note(a.SelectedIndex<0?"分别选择 A 和 B，或拖入两张图片。":"从 B 右侧选择一幅图，也可以将文件拖到这里。");return;
            }
            var cancel=pending=new CancellationTokenSource();var stop=cancel.Token;
            Note("正在对比像素…");
            try{
                var ia=options[a.SelectedIndex];var ib=options[b.SelectedIndex];
                var leftImage=Images.ForWorker(ia.Read());
                var rightImage=ia==ib?leftImage:Images.ForWorker(ib.Read());
                a.ToolTip=ia.Label;b.ToolTip=ib.Label;
                var computed=await Task.Run(()=>new PixelDelta(leftImage,rightImage,stop),stop);
                if(stop.IsCancellationRequested||closed)return;
                result=computed;first=leftImage;second=rightImage;
                dimensionsA.Text=SizeOf(first);dimensionsB.Text=SizeOf(second);
                plane.Width=calculatedWidth;plane.Height=calculatedHeight;
                void Set(Image image,BitmapSource source){
                    image.Source=source;image.Width=source.PixelWidth;image.Height=source.PixelHeight;
                }
                Set(picA,first);Set(picB,second);guide.Height=errors.Height=calculatedHeight;errors.Width=calculatedWidth;
                Note("");Reflow();ApplyMode();RefreshLimit();
            }
            catch(OperationCanceledException){}
            catch(Exception e){if(!stop.IsCancellationRequested&&!closed)Note(e.GetBaseException().Message);}
            finally{if(pending==cancel)pending=null;cancel.Dispose();}
        }
        int calculatedWidth=>result!.Width;
        int calculatedHeight=>result!.Height;
        async void RefreshLimit()
        {
            limitText.Text=Tol.ToString();
            if(result is not {} current||closed)return;
            painting?.Cancel();
            var cancel=painting=new CancellationTokenSource();
            var stop=cancel.Token;
            heat=null;errors.Source=null;exportMap.IsEnabled=false;
            var stat=report=current.Describe(Tol);
            exportStats.IsEnabled=true;
            changed.Text=stat.Different.ToString("N0");
            percent.Text=stat.Percentage.ToString("0.####")+"%";
            largest.Text=stat.Maximum+" / 255";
            mean.Text=stat.MeanAbsolute.ToString("0.0000");
            caption.Text=stat.ChangedArea is {} box?L("差异范围")+$"    ({box.X}, {box.Y})     {box.Width} × {box.Height} px":
                L(stat.Exact?"全部像素一致":"所有通道差均在容差内");
            caption.ToolTip=caption.Text;
            advice.Text=stat.OnlyA+stat.OnlyB==0?L("按左上角对齐，比较原始尺寸的 RGBA 像素"):
                L("尺寸不同，缺少的像素始终计为差异")+$"    A  {stat.OnlyA:N0}    B  {stat.OnlyB:N0}";
            advice.ToolTip=advice.Text;
            ShowPixel(0,0);
            try{
                await Task.Delay(50,stop);
                var map=await Task.Run(()=>current.Heat(stat.Tolerance,stop),stop);
                if(stop.IsCancellationRequested||closed)return;
                errors.Source=heat=map;exportMap.IsEnabled=true;
            }catch(OperationCanceledException){}
            catch(Exception e){if(!stop.IsCancellationRequested&&!closed)caption.Text=e.GetBaseException().Message;}
            finally{if(painting==cancel)painting=null;cancel.Dispose();}
        }
        void ApplyMode()
        {
            int choice=mode.SelectedIndex;
            cut.IsEnabled=choice is 0 or 2;limit.IsEnabled=true;
            legend.Visibility=choice==1?Visibility.Visible:Visibility.Collapsed;
            plane.Cursor=choice==0?Cursors.SizeWE:Cursors.Cross;
            if(result==null)return;
            double offset=calculatedWidth*cut.Value/100;
            picA.Opacity=choice==2?cut.Value/100:1;
            picA.Visibility=choice is 0 or 2 or 3?Visibility.Visible:Visibility.Hidden;
            picB.Visibility=choice is 0 or 2 or 4?Visibility.Visible:Visibility.Hidden;
            errors.Visibility=choice==1?Visibility.Visible:Visibility.Hidden;
            picA.Clip=choice==0?new RectangleGeometry(new Rect(0,0,offset,calculatedHeight)):null;
            picB.Clip=choice==0?new RectangleGeometry(new Rect(offset,0,calculatedWidth-offset,calculatedHeight)):null;
            Canvas.SetLeft(guide,offset);
            Canvas.SetLeft(grip,offset-16.5/scale);
            Canvas.SetTop(grip,calculatedHeight*.5-17.5/scale);
            grip.Visibility=calculatedHeight*scale>75&&calculatedWidth*scale>80&&choice==0&&cut.Value is >0 and <100?Visibility.Visible:Visibility.Hidden;
            guide.Visibility=choice==0&&cut.Value is >0 and <100?Visibility.Visible:Visibility.Hidden;
        }
        void Reflow()
        {
            if(result==null||closed)return;
            var dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
            double fit=Math.Min((scroller.ActualWidth-34)/calculatedWidth,(scroller.ActualHeight-34)/calculatedHeight);
            scale=zoom.SelectedIndex<=0?Math.Clamp(fit,.00001,4):new[]{1d,.25,.5,1,2,4,8,16}[zoom.SelectedIndex]/dpi;
            plane.LayoutTransform=new ScaleTransform(scale,scale);
            guide.Width=2/scale;grip.RenderTransform=new ScaleTransform(1/scale,1/scale);
            ApplyMode();
            foreach(var image in new[]{picA,picB,errors})RenderOptions.SetBitmapScalingMode(image,scale*dpi>=1?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.HighQuality);
            if(zoom.SelectedIndex==0){scroller.ScrollToHorizontalOffset(0);scroller.ScrollToVerticalOffset(0);}
        }
        void Wheel(object sender,MouseWheelEventArgs e)
        {
            if(result==null||e.Delta==0)return;
            var focus=e.GetPosition(plane);
            var where=e.GetPosition(scroller);
            double pct=scale*VisualTreeHelper.GetDpi(this).DpiScaleX;
            int n=e.Delta>0?1:-1;
            var ratios=new[]{0d,.25,.5,1,2,4,8,16};
            int next=n>0?Array.FindIndex(ratios,k=>k>pct+.00001):Array.FindLastIndex(ratios,k=>k<pct-.00001);
            if(next>=0){
                zoom.SelectedIndex=next;
                scroller.UpdateLayout();
                scroller.ScrollToHorizontalOffset(Math.Max(0,focus.X*scale-where.X+12));
                scroller.ScrollToVerticalOffset(Math.Max(0,focus.Y*scale-where.Y+12));
            }
            e.Handled=true;
        }
        void Begin(object sender,MouseButtonEventArgs e)
        {
            if(result==null)return;
            if(e.ChangedButton==MouseButton.Right){panOrigin=e.GetPosition(scroller);left=scroller.HorizontalOffset;top=scroller.VerticalOffset;}
            else if(e.ChangedButton==MouseButton.Left&&mode.SelectedIndex==0)dragging=true;
            else return;
            plane.CaptureMouse();Over(sender,e);e.Handled=true;
        }
        void End(object sender,MouseButtonEventArgs e)
        {
            if(!dragging&&panOrigin==null)return;
            plane.ReleaseMouseCapture();dragging=false;panOrigin=null;e.Handled=true;
        }
        void ShowPixel(int x,int y)
        {
            if(result==null||first==null||second==null)return;
            string d=result.ErrorAt(x,y)?.ToString()??"—";
            sample.Text=$"X  {x}    Y  {y}        A   {PixelDelta.Inspect(first,x,y)}        B   {PixelDelta.Inspect(second,x,y)}        Δ   {d}       ·       RGBA";
        }
        void Over(object sender,MouseEventArgs e)
        {
            if(result==null)return;
            Point pt=e.GetPosition(plane);
            if(panOrigin is {} origin){
                var move=e.GetPosition(scroller)-origin;
                scroller.ScrollToHorizontalOffset(left-move.X);scroller.ScrollToVerticalOffset(top-move.Y);
            }
            if(dragging)cut.Value=Math.Clamp(100*pt.X/calculatedWidth,0,100);
            ShowPixel(Math.Clamp((int)pt.X,0,calculatedWidth-1),Math.Clamp((int)pt.Y,0,calculatedHeight-1));
        }
        void Save(bool map)
        {
            if(report==null||map&&heat==null)return;
            var ext=map?".png":".json";
            var dialog=new SaveFileDialog{Title=L(map?"导出差异图":"保存报告"),FileName=(map?"difference":"comparison")+ext,
                InitialDirectory=host.Folder,Filter=map?"PNG|*.png":"JSON|*.json",DefaultExt=ext,AddExtension=true};
            if(App.Testing&&host.TestSaveTarget!=null?!host.TestSaveTarget(dialog):dialog.ShowDialog(this)!=true)return;
            try{
                string file=dialog.FileName;
                if(!Path.GetExtension(file).Equals(ext,StringComparison.OrdinalIgnoreCase)||options.Any(x=>IsSourceFile(x.Path,file)))
                    throw new InvalidOperationException("请使用其他文件名，并保留所选格式。");
                if(map)Images.Save(file,heat!);else Images.Write(file,tmp=>File.WriteAllText(tmp,report.Json()));
                caption.Text=L("已保存")+"   "+Path.GetFileName(file);
            }catch(Exception error){caption.Text=error.GetBaseException().Message;}
            caption.ToolTip=caption.Text;
        }
    }
}
