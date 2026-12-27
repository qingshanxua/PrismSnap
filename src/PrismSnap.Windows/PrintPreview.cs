using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;

/// <summary>A single page plan drives preview, PDF and printing, so choosing another printer never changes the page breaks.</summary>
internal static partial class SheetPrint
{
    private static readonly (string Name, int W, int H, PageMediaSizeName Media)[] Papers =
    {
        ("A4    ·    210 × 297 mm", 794, 1123, PageMediaSizeName.ISOA4),
        ("A5    ·    148 × 210 mm", 559, 794, PageMediaSizeName.ISOA5),
        ("Letter    ·    8.5 × 11 in", 816, 1056, PageMediaSizeName.NorthAmericaLetter)
    };
    internal readonly record struct Part(int SourceIndex, int Top, int Height, bool Split,int Left=0,int SliceWidth=0);
    internal sealed record Style
    {
        public int Layout{get;init;}=1;
        public int Align{get;init;}=4;
        public string Header{get;init;}="";
        public bool FileName{get;init;}
        public bool Bold{get;init;}
        public bool Date{get;init;}
        public bool Time{get;init;}
        public bool User{get;init;}
        public DateTime When{get;init;}=DateTime.Now;
        public string[] Labels{get;init;}=Array.Empty<string>();
        public Thickness? CustomMargin{get;init;}
        public int HeaderAlign{get;init;}=1;
        public double Gamma{get;init;}=1;
        public double ImageWidth{get;init;}=420;
        public double ImageHeight{get;init;}=300;
        public bool KeepRatio{get;init;}=true;
        public bool Gray{get;init;}
        public bool UseFooter=>Date||Time||User;
        public bool UseHeader=>Header.Length>0||FileName;
    }

    internal sealed class Plan : IReadOnlyList<BitmapSource>
    {
        private readonly BitmapSource[] sources;
        private readonly List<Part> parts = new();
        private readonly Rect inner;
        private readonly bool native;
        private readonly Thickness padding;
        private readonly bool numbers;
        private readonly Style options;
        internal int Width { get; }
        internal int Height { get; }
        internal Part Slice(int index) => parts[index];
        public int Count => parts.Count;

        internal Plan(IReadOnlyList<BitmapSource> inputs, bool split, int paper, bool landscape, int marginMm, bool pageNumbers,Style? style=null)
        {
            options=style??new Style{Layout=split?0:1};
            if (inputs.Count < 1) throw new ArgumentException("请先选择需要打印的图片。");
            sources = inputs.Select(src =>
            {
                if(Math.Abs(options.Gamma-1)>.001||options.Gray)
                {
                    int w=src.PixelWidth,h=src.PixelHeight;
                    var bgra=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
                    var pixels=new byte[checked(w*h*4)];bgra.CopyPixels(pixels,w*4,0);
                    var map=Enumerable.Range(0,256).Select(i=>(byte)Math.Round(Math.Pow(i/255d,1/Math.Clamp(options.Gamma,.1,5))*255)).ToArray();
                    for(int k=0;k<pixels.Length;k+=4){
                        if(options.Gray)pixels[k]=pixels[k+1]=pixels[k+2]=(byte)((pixels[k]*19+pixels[k+1]*183+pixels[k+2]*54)>>8);
                        for(int j=0;j<3;j++)pixels[k+j]=map[pixels[k+j]];
                    }
                    src=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);src.Freeze();
                }
                if (src.IsFrozen) return src;
                var frozen = src.CloneCurrentValue();
                frozen.Freeze();
                return frozen;
            }).ToArray();
            native=paper==3;
            var size = Papers[native?0:paper];
            Width = landscape ? size.H : size.W;
            Height = landscape ? size.W : size.H;
            numbers = pageNumbers;
            int margin = (int)Math.Round(marginMm * 96 / 25.4);
            var sides=options.CustomMargin??new Thickness(margin);
            double header=options.UseHeader?28:0;
            padding=new Thickness(sides.Left,sides.Top+header,sides.Right,sides.Bottom+(numbers||options.UseFooter?26:0));
            if(native){
                int k=0;
                foreach(var pic in sources){
                    if((long)(pic.PixelWidth+padding.Left+padding.Right)*(pic.PixelHeight+padding.Top+padding.Bottom)>125000000L)
                        throw new ArgumentException("单页过大，请选择 A4 或 Letter 纸张分页。");
                    parts.Add(new Part(k++,0,pic.PixelHeight,false));
                }
                var first=SizeOf(0);
                Width=(int)first.Width;Height=(int)first.Height;
                inner=new Rect(padding.Left,padding.Top,sources[0].PixelWidth,sources[0].PixelHeight);
                return;
            }
            double usableWidth=Width-sides.Left-sides.Right,usableHeight=Height-sides.Top-sides.Bottom-(numbers||options.UseFooter?26:0)-header;
            if(usableHeight<24||usableWidth<24)throw new ArgumentException("边距太大，请减少边距或增大纸张。");
            inner = new Rect(sides.Left,sides.Top+header,usableWidth,usableHeight);
            for (int i = 0; i < sources.Length; i++)
            {
                var s = sources[i];
                if(options.Layout==2){
                    int cols=Math.Max(1,(int)Math.Floor(inner.Width*s.PixelHeight/inner.Height));
                    for(int left=0;left<s.PixelWidth;left+=cols)parts.Add(new Part(i,0,s.PixelHeight,cols<s.PixelWidth,left,Math.Min(cols,s.PixelWidth-left)));
                    continue;
                }
                int rows = options.Layout==0 ? Math.Max(1, (int)Math.Floor(inner.Height * s.PixelWidth / inner.Width)) : s.PixelHeight;
                for (int top = 0; top < s.PixelHeight; top += rows)
                    parts.Add(new Part(i, top, Math.Min(rows, s.PixelHeight - top), rows < s.PixelHeight));
            }
        }
        internal Size SizeOf(int index)
        {
            if(!native)return new Size(Width,Height);
            var b=sources[parts[index].SourceIndex];
            return new Size(Math.Ceiling(b.PixelWidth+padding.Left+padding.Right),Math.Ceiling(b.PixelHeight+padding.Top+padding.Bottom));
        }
        private void Paint(DrawingContext dc, int index)
        {
            var part = parts[index];
            var source = sources[part.SourceIndex];
            var pageSize=SizeOf(index);
            var inner=native?new Rect(padding.Left,padding.Top,source.PixelWidth,source.PixelHeight):this.inner;
            BitmapSource content = source;
            if (part.Split) content = new CroppedBitmap(source, new Int32Rect(part.Left, part.Top,part.SliceWidth==0?source.PixelWidth:part.SliceWidth, part.Height));
            var scale = Math.Min(inner.Width / content.PixelWidth, inner.Height / content.PixelHeight);
            if(options.Layout==3)scale=Math.Min(scale,1);
            double w = scale * content.PixelWidth, h = scale * content.PixelHeight;
            if(options.Layout==4&&!native){
                w=Math.Min(inner.Width,options.ImageWidth);h=Math.Min(inner.Height,options.ImageHeight);
                if(options.KeepRatio){scale=Math.Min(w/content.PixelWidth,h/content.PixelHeight);w=content.PixelWidth*scale;h=content.PixelHeight*scale;}
            }
            var bounds = new Rect(part.Split&&part.SliceWidth>0?inner.X:inner.X+(inner.Width-w)*(options.Align%3)*.5,
                part.Split&&part.SliceWidth==0?inner.Y:inner.Y+(inner.Height-h)*(options.Align/3)*.5,w,h);
            dc.DrawRectangle(Brushes.White, null, new Rect(pageSize));
            dc.DrawImage(content, bounds);
            if(options.UseHeader)
            {
                string name=part.SourceIndex<options.Labels.Length?options.Labels[part.SourceIndex]:"图像 "+(part.SourceIndex+1);
                var top=new FormattedText(options.Header+(options.FileName?"  "+name:""),CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,options.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),14,Brushes.Black,1)
                    {MaxTextWidth=inner.Width,MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis,TextAlignment=options.HeaderAlign switch{0=>TextAlignment.Left,2=>TextAlignment.Right,_=>TextAlignment.Center}};
                dc.DrawText(top,new Point(inner.Left,inner.Top-26));
            }
            if (!numbers&&!options.UseFooter) return;
            string footer=string.Join("      ",new[]{options.Date?options.When.ToString("yyyy-MM-dd"):"",options.Time?options.When.ToString("HH:mm"):"",
                numbers?$"{index+1}   /   {Count}":"",options.User?Environment.UserName:""}.Where(x=>x.Length>0));
            var label = new FormattedText(footer,
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
                12, Brushes.DimGray, 1);
            label.MaxTextWidth=Math.Max(1,pageSize.Width-2);label.MaxLineCount=1;label.Trimming=TextTrimming.CharacterEllipsis;label.TextAlignment=TextAlignment.Center;
            dc.DrawText(label, new Point(1, inner.Bottom + 8));
        }
        internal DrawingImage Preview(int index)
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) Paint(dc, index);
            var value = new DrawingImage(drawing);
            value.Freeze();
            return value;
        }
        // Rasterize lazily. The PDF writer enumerates the pages in order, without keeping all bitmaps in RAM.
        public BitmapSource this[int index]{
            get{
                var page=SizeOf(index);
                if(native&&padding==new Thickness(0))return sources[parts[index].SourceIndex];
                return Images.Draw((int)page.Width,(int)page.Height,dc=>Paint(dc,index));
            }
        }
        public IEnumerator<BitmapSource> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal FixedDocument Document(Size paper, Rect printable, int first, int last)
        {
            var doc = new FixedDocument();
            doc.DocumentPaginator.PageSize = paper;
            if(first<0||last>=Count||last<first)throw new ArgumentOutOfRangeException(nameof(first));
            for (int i = first; i <= last; i++)
            {
                var size=SizeOf(i);
                var scale=Math.Min(printable.Width/size.Width,printable.Height/size.Height);
                var w=size.Width*scale;var h=size.Height*scale;
                var page = new FixedPage { Width = paper.Width, Height = paper.Height, Background = Brushes.White };
                var picture = new Image { Source = Preview(i), Width = w, Height = h, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                FixedPage.SetLeft(picture, printable.X + (printable.Width - w) / 2);
                FixedPage.SetTop(picture, printable.Y + (printable.Height - h) / 2);
                page.Children.Add(picture);
                var part = new PageContent();
                ((IAddChild)part).AddChild(page);
                doc.Pages.Add(part);
            }
            return doc;
        }
    }

    internal static Func<SaveFileDialog,bool>? PdfPath {get;set;}
    public static void Show(Window? owner, IReadOnlyList<BitmapSource> pages,string[]? labels=null,Action<Plan,int,bool>? usePages=null,bool pdf=false,bool defaultsOnly=false,Profile? initial=null,Action<Profile>? rememberJob=null)
    {
        if (pages.Count == 0) { Warn("请先选择需要打印的图片。"); return; }
        bool asPdf=pdf||usePages!=null;
        var screen = SystemParameters.WorkArea;
        var window = new Window
        {
            Title = (asPdf?"PDF 页面设置":"打印预览")+"   ·   棱镜截图",
            Width = Math.Min(990, screen.Width * .94),
            Height = Math.Min(756, screen.Height * .92),
            MinWidth = Math.Min(740, screen.Width),
            MinHeight = Math.Min(520, screen.Height),
            WindowStartupLocation = owner?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = owner?.IsVisible != true,
            Background = B("#F5F8F9"),
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI")
        };
        if (owner?.IsVisible == true) window.Owner = owner;
        if(App.Testing){window.Opacity=0;window.ShowActivated=false;}
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(282) });
        window.Content = grid;
        var canvas = new DockPanel { Background = B("#E6ECEF") };
        grid.Children.Add(canvas);
        var tools = new DockPanel { Background = Brushes.White };
        Grid.SetColumn(tools, 1);
        grid.Children.Add(tools);

        var title = T(asPdf?"PDF 页面设置":"打印预览", 19, Ink, true);
        var summary = T("", 13, Teal, true);
        var head = new DockPanel();
        DockPanel.SetDock(title, Dock.Left);
        head.Children.Add(title);
        summary.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(summary);
        var top = new Border { Child = head, Padding = new Thickness(22, 16, 22, 16), Background = Brushes.White };
        DockPanel.SetDock(top, Dock.Top);
        canvas.Children.Add(top);
        var image = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var sheet = new Border
        {
            Child = image,
            Background = Brushes.White,
            Margin = new Thickness(18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = Color.FromRgb(39, 60, 73), Opacity = .17, BlurRadius = 16, ShadowDepth = 3 }
        };
        var view = new ScrollViewer
        {
            Content = sheet,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            PanningMode = PanningMode.Both,
            Focusable = false
        };
        int current = 0;
        double zoom = 0;
        bool busy = false,filling=false,fieldsPending=false;
        Plan plan = null!;
        var go = new TextBox { Width = 55, TextAlignment = TextAlignment.Center, FontSize = 13, Padding = new Thickness(4, 3, 4, 3) };
        var count = T("", 13, Muted);
        Button previous = null!, next = null!, fit = null!, save = null!,print=null!;
        var detail = T("", 12, Muted);
        previous = Btn("〈", () => Turn(current - 1), "flat", "上一页  Page Up");
        next = Btn("〉", () => Turn(current + 1), "flat", "下一页  Page Down");
        fit = Btn("适合页面", () => { zoom = 0; Scale(); });
        var nav = Row(previous, go, count.Space(6, 0, 2), next);
        var controls = Row(Btn("−", () => Magnify(.8)), fit, Btn("＋", () => Magnify(1.25)));
        var bottom = new DockPanel().Space(15, 10, 15, 11);
        DockPanel.SetDock(nav, Dock.Left); bottom.Children.Add(nav);
        controls.HorizontalAlignment = HorizontalAlignment.Right; bottom.Children.Add(controls);
        DockPanel.SetDock(bottom, Dock.Bottom); canvas.Children.Add(bottom);
        canvas.Children.Add(view);
        detail.HorizontalAlignment = HorizontalAlignment.Center;
        detail.TextWrapping = TextWrapping.Wrap;

        ComboBox Options(string[] items, int index = 0) => new() { ItemsSource = items, SelectedIndex = index, MinHeight = 34, FontSize = 13 };
        var layout = Options(new[] { "长图分页  ·  适合宽度", "整图缩放  ·  每张一页","宽图分页  ·  适合高度","自动尺寸  ·  不放大小图","指定打印尺寸" });
        var paper = Options(Papers.Select(p => p.Name).Append("按图像尺寸  ·  每图一页").ToArray());
        var orientation = Options(new[] { "纵向", "横向","自动  ·  跟随首张图片" });
        var margins = new[] { 0, 5, 10, 15, 20 };
        var margin = Options(margins.Select(n => n == 0 ? "无边距" : n + " mm").Append("四边分别设置").ToArray(), 2);
        var numbering = new CheckBox { Content = "在页脚显示页码", IsChecked = true, FontSize = 13 };
        var info = T("", 12, Muted);
        info.TextWrapping = TextWrapping.Wrap; info.LineHeight = 19;
        var opt = Col(T("页面设置", 17, Ink, true), T("图片布局", 13, Muted).Space(0, 21, 0, 6), layout,
            T("纸张", 13, Muted).Space(0, 16, 0, 6), paper, T("方向", 13, Muted).Space(0, 16, 0, 6), orientation,
            T("页边距", 13, Muted).Space(0, 16, 0, 6), margin, numbering.Space(0, 18, 0, 16),
            Box(info, "#F3F8F7", 8, 12, false), detail.Space(0, 14)).Space(22, 20, 22, 14);
        TextBox Value(string s,int w=50)=>new(){Text=s,Width=w,Padding=new Thickness(3,4,3,4)};
        CheckBox Flag(string s)=>new(){Content=s,Margin=new Thickness(0,4,10,4)};
        var dates=Flag("日期");var times=Flag("时间");var user=Flag("用户名");var names=Flag("文件名");var bold=Flag("加粗");var grayscale=Flag("灰度输出");
        var units=Options(new[]{"毫米","厘米","英寸"});
        var edges=Enumerable.Range(0,4).Select(_=>Value("10",45)).ToArray();
        var edgeRow=Col(T("左 / 上 / 右 / 下",12,Muted),Row(edges.Select(b=>b.Space(0,4,6,5)).ToArray()));
        var places=Options(new[]{"左上","顶部居中","右上","左侧居中","居中","右侧居中","左下","底部居中","右下"},4);
        var titleField=Value("",196);
        var heading=Options(new[]{"页眉左对齐","页眉居中","页眉右对齐"},1);
        var gamma=Value("1",68);var copies=Value("1",60);
        go.Name="PageNumber";gamma.Name="GammaInput";copies.Name="Copies";titleField.Name="Heading";
        layout.Name="LayoutChoice";paper.Name="Paper";margin.Name="MarginChoice";orientation.Name="OrientationChoice";
        units.Name="Units";places.Name="PositionChoice";
        for(int j=0;j<4;j++)edges[j].Name="Margin"+j;
        gamma.ToolTip="0.1 – 5";copies.ToolTip="1 – 999";
        var quantity=Row(T("份数").Space(6,0,6),copies);
        if(defaultsOnly||usePages!=null)quantity.Visibility=Visibility.Collapsed;
        var ratio=Flag("等比");ratio.IsChecked=true;
        var dw=Value("110");var dh=Value("80");
        var dimensions=Row(dw,T(" × "),dh,ratio.Space(7));
        var quality=Options(new[]{"PDF 无损","JPEG 95","JPEG 90","JPEG 80","JPEG 70","JPEG 50"});
        quality.Name="Compression";dw.Name="PrintWidth";dh.Name="PrintHeight";
        opt.Children.Insert(3,dimensions);
        opt.Children.Insert(10,edgeRow);
        opt.Children.Add(Col(T("尺寸单位",13,Muted).Space(0,14,0,5),units,T("位置",13,Muted).Space(0,14,0,5),places,
            T("页眉",13,Muted).Space(0,14,0,5),titleField,Row(names,bold),heading,
            T("页脚",13,Muted).Space(0,14,0,5),Row(dates,times,user),T("颜色与压缩",13,Muted).Space(0,12,0,4),grayscale,
            Row(T("伽马").Space(0,0,6),gamma,quantity),quality.Space(0,8),Btn("刷新预览",Rebuild)));
        Profile profile=initial??(asPdf?PdfPreset:PrintPreset);
        int priorUnit=0;
        void Load(Profile prefs)
        {
            filling=true;
            try{
                var style=prefs.Format;
                paper.SelectedIndex=prefs.Media;orientation.SelectedIndex=prefs.Direction;layout.SelectedIndex=style.Layout;
                margin.SelectedIndex=prefs.Preset;numbering.IsChecked=prefs.Numbers;
                titleField.Text=style.Header;heading.SelectedIndex=style.HeaderAlign;places.SelectedIndex=style.Align;
                names.IsChecked=style.FileName;bold.IsChecked=style.Bold;dates.IsChecked=style.Date;times.IsChecked=style.Time;user.IsChecked=style.User;
                ratio.IsChecked=style.KeepRatio;grayscale.IsChecked=style.Gray;gamma.Text=style.Gamma.ToString("0.###");
                units.SelectedIndex=priorUnit=prefs.Unit;quality.SelectedIndex=prefs.Compression;
                double factor=new[]{25.4,2.54,1}[prefs.Unit]/96;
                dw.Text=(style.ImageWidth*factor).ToString("0.###");dh.Text=(style.ImageHeight*factor).ToString("0.###");
                var s=style.CustomMargin??new Thickness(96/2.54);
                double[] values={s.Left,s.Top,s.Right,s.Bottom};
                for(int j=0;j<edges.Length;j++)edges[j].Text=(values[j]*factor).ToString("0.###");
                copies.Text="1";
            }finally{filling=false;}
            Rebuild();
        }
        void RememberChoices(){
            Rebuild();if(!save.IsEnabled)return;
            var chosen=profile.WithoutLabels();
            if(asPdf)PdfPreset=chosen;else PrintPreset=chosen;
            Remember?.Invoke(asPdf,chosen);
            info.Text="已保存为"+(asPdf?" PDF ":"打印")+"默认设置。";
            if(defaultsOnly)window.Close();
        }
        opt.Children.Add(Row(Btn("重置",()=>Load(asPdf?Profile.Native:new Profile())),Btn("恢复默认值",()=>Load(asPdf?PdfPreset:PrintPreset))).Space(0,9));
        if(!defaultsOnly&&Remember!=null)opt.Children.Add(Btn("保存当前设置为默认值",RememberChoices));
        save = Btn(defaultsOnly?"保存为默认值":usePages==null?"保存为 PDF":"用作 PDF 附件", () => {if(defaultsOnly)RememberChoices();else SavePdf();}, asPdf||defaultsOnly?"primary":"normal");
        print = Btn("打印…", Print, asPdf?"normal":"primary");
        if(defaultsOnly||usePages!=null)print.Visibility=Visibility.Collapsed;
        save.MinHeight = print.MinHeight = 38;
        var actions = Col(save, print.Space(0, 9), Btn("关闭", window.Close).Space(0, 7)).Space(22, 12, 22, 12);
        DockPanel.SetDock(actions, Dock.Bottom);
        tools.Children.Add(actions);
        tools.Children.Add(new ScrollViewer { Content = opt, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

        void Scale()
        {
            if (plan == null || view.ActualHeight < 44 || view.ActualWidth < 44) return;
            double value = zoom == 0 ? Math.Min((view.ActualWidth - 42) / plan.SizeOf(current).Width, (view.ActualHeight - 42) / plan.SizeOf(current).Height) : zoom;
            sheet.Width = Math.Max(1, value * plan.SizeOf(current).Width); sheet.Height = Math.Max(1, value * plan.SizeOf(current).Height);
            fit.Content = zoom == 0 ? "适合页面" : $"{value:P0}";
        }
        void Magnify(double multiplier)
        {
            var prior = zoom > 0 ? zoom : sheet.ActualWidth / plan.SizeOf(current).Width;
            zoom = Math.Clamp(prior * multiplier, .15, 4); Scale();
        }
        void Turn(int page)
        {
            current = Math.Clamp(page, 0, plan.Count - 1);
            go.Text = (current + 1).ToString(CultureInfo.InvariantCulture); count.Text = $"/  {plan.Count}";
            previous.IsEnabled = current > 0; next.IsEnabled = current < plan.Count - 1;
            image.Source = plan.Preview(current);
            var part = plan.Slice(current);
            detail.Text = part.SliceWidth==0?$"图片 {part.SourceIndex + 1}    ·    第 {part.Top + 1:N0} 至 {part.Top + part.Height:N0} 行":$"图片 {part.SourceIndex+1}    ·    第 {part.Left+1:N0} 至 {part.Left+part.SliceWidth:N0} 列";
            view.ScrollToTop(); view.ScrollToLeftEnd();
            Scale();
        }
        bool CopiesValid()=>int.TryParse(copies.Text,out int n)&&n is >=1 and <=999;
        void CheckCopies()
        {
            bool valid=CopiesValid();
            print.IsEnabled=save.IsEnabled&&valid;
            copies.BorderBrush=valid?B(Line):Brushes.Firebrick;
            copies.ToolTip=valid?"1 – 999":"份数为 1 至 999。";
        }
        void Rebuild()
        {
            if(filling)return;
            layout.IsEnabled=orientation.IsEnabled=places.IsEnabled=paper.SelectedIndex!=3;
            dimensions.Visibility=layout.SelectedIndex==4&&layout.IsEnabled?Visibility.Visible:Visibility.Collapsed;
            edgeRow.Visibility=margin.SelectedIndex==5?Visibility.Visible:Visibility.Collapsed;
            double factor=units.SelectedIndex switch{1=>96/2.54,2=>96,_=>96/25.4};
            double Physical(TextBox box)=>double.TryParse(box.Text,out double v)&&v>=0&&v*factor<10000?v*factor:throw new ArgumentException("请输入有效的物理尺寸。");
            try{
                if(!double.TryParse(gamma.Text,out double g)||!double.IsFinite(g)||g<.1||g>5)throw new ArgumentException("伽马范围 0.1 至 5。");
                var style=new Style{Layout=layout.SelectedIndex,Header=titleField.Text,Labels=labels??Array.Empty<string>(),Align=places.SelectedIndex,HeaderAlign=heading.SelectedIndex,
                    FileName=names.IsChecked==true,Bold=bold.IsChecked==true,Date=dates.IsChecked==true,Time=times.IsChecked==true,User=user.IsChecked==true,Gamma=g,Gray=grayscale.IsChecked==true,
                    ImageWidth=Math.Max(1,Physical(dw)),ImageHeight=Math.Max(1,Physical(dh)),KeepRatio=ratio.IsChecked==true,
                    CustomMargin=margin.SelectedIndex==5?new Thickness(Physical(edges[0]),Physical(edges[1]),Physical(edges[2]),Physical(edges[3])):null};
                profile=new Profile{Format=style,Media=paper.SelectedIndex,Direction=orientation.SelectedIndex,Preset=margin.SelectedIndex,Unit=units.SelectedIndex,Numbers=numbering.IsChecked==true,Compression=quality.SelectedIndex};
                plan=profile.Create(pages,labels);
                fieldsPending=false;save.IsEnabled=true;CheckCopies();
            }catch(Exception ex){info.Text=ex.GetBaseException().Message;save.IsEnabled=print.IsEnabled=false;return;}
            summary.Text = $"{pages.Count} 张图片   /   共 {plan.Count} 页";
            info.Text = paper.SelectedIndex==3?"每张图片保留像素尺寸。页眉、页脚与边距会扩展页面。":(layout.SelectedIndex switch{0=>"长图从上到下连续分页。",2=>"宽图从左到右连续分页。",4=>"指定物理尺寸，最大适配纸面。",_=>"每张图片占用一页。"})
                + " 实际打印时，页面会适配打印机可用区域。";
            zoom = 0;
            Turn(0);
        }
        void Print()
        {
            try
            {
                if(fieldsPending)Rebuild();
                if(!print.IsEnabled||!int.TryParse(copies.Text,out int nc))return;
                if(Dispatch(plan,paper.SelectedIndex,orientation.SelectedIndex==1||orientation.SelectedIndex==2&&pages[0].PixelWidth>pages[0].PixelHeight,current,nc,false))window.Close();
            }
            catch (Exception ex) { MessageBox.Show(window, ex.GetBaseException().Message, "打印提示", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        async void SavePdf()
        {
            if(fieldsPending)Rebuild();
            if(!save.IsEnabled)return;
            if(usePages!=null){
                try{usePages(plan,new[]{100,95,90,80,70,50}[quality.SelectedIndex],grayscale.IsChecked==true);rememberJob?.Invoke(profile.WithoutLabels());window.Close();}
                catch(Exception ex){info.Text=ex.GetBaseException().Message;}
                return;
            }
            var dlg = new SaveFileDialog
            {
                Filter = "PDF 文档|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                FileName = $"截图分页_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
                Title = "保存全部预览页"
            };
            if (!(PdfPath?.Invoke(dlg)??dlg.ShowDialog(window)==true)) return;
            var path = dlg.FileName;
            var job = plan;
            int compression=new[]{100,95,90,80,70,50}[quality.SelectedIndex];bool gray=grayscale.IsChecked==true;
            busy = true;
            grid.IsEnabled = false;
            save.Content = $"正在生成 {job.Count} 页…";
            try
            {
                var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var thread = new Thread(() =>
                {
                    try
                    {
                        Images.Write(path, tmp =>
                        {
                            using var output = File.Create(tmp);
                            Images.WritePdf(output,job,compression,gray);
                        });
                        signal.SetResult();
                    }
                    catch (Exception ex) { signal.SetException(ex); }
                })
                { IsBackground = true };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                await signal.Task;
                info.Text = $"已保存 {job.Count} 页 PDF\n{path}";
            }
            catch (Exception ex) { MessageBox.Show(window, ex.GetBaseException().Message, "保存 PDF", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { busy = false; grid.IsEnabled = true; save.Content = "保存为 PDF"; }
        }

        foreach (var choice in new[] { layout,paper,orientation,margin,places,heading }) choice.SelectionChanged += (_, _) => Rebuild();
        paper.SelectionChanged+=(_,_)=>{if(!filling&&paper.SelectedIndex==3){margin.SelectedIndex=0;numbering.IsChecked=false;Rebuild();}};
        units.SelectionChanged+=(_,_)=>{
            if(filling)return;
            double[] step={1,10,25.4};double scale=step[priorUnit]/step[units.SelectedIndex];
            foreach(var box in edges.Concat(new[]{dw,dh}))if(double.TryParse(box.Text,out double n))box.Text=(n*scale).ToString("0.###");
            priorUnit=units.SelectedIndex;Rebuild();
        };
        foreach(var c in new[]{numbering,dates,times,user,names,bold,grayscale,ratio})c.Click+=(_,_)=>Rebuild();
        copies.TextChanged+=(_,_)=>{if(!filling)CheckCopies();};
        foreach(var b in edges.Concat(new[]{titleField,gamma,dw,dh})){
            b.TextChanged+=(_,_)=>{if(!filling)fieldsPending=true;};
            b.LostKeyboardFocus+=(_,_)=>{if(fieldsPending)Rebuild();};
            b.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&fieldsPending){Rebuild();e.Handled=true;}};
        }
        view.SizeChanged += (_, _) => Scale();
        view.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Magnify(e.Delta > 0 ? 1.25 : .8); e.Handled = true; }
            else if (zoom == 0) { Turn(current - Math.Sign(e.Delta)); e.Handled = true; }
        };
        go.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Turn(int.TryParse(go.Text, out var n) ? n - 1 : current); go.SelectAll(); e.Handled = true; } };
        go.LostFocus += (_, _) => go.Text = (current + 1).ToString(CultureInfo.InvariantCulture);
        window.PreviewKeyDown += (_, e) =>
        {
            if (busy || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return;
            switch (e.Key)
            {
                case Key.PageDown: Turn(current + 1); break;
                case Key.PageUp: Turn(current - 1); break;
                case Key.Escape: window.Close(); break;
                case Key.P when Keyboard.Modifiers == ModifierKeys.Control&&!defaultsOnly&&usePages==null&&print.IsEnabled: Print(); break;
                default: return;
            }
            e.Handled = true;
        };
        window.Closing += (_, e) => { if (busy) e.Cancel = true; };
        Load(profile);
        window.ShowDialog();
    }
}
