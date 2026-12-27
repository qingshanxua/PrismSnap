using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Media.Effects;
using System.Windows.Input;
using static PrismSnap.MovieTools;

namespace PrismSnap;

internal sealed record TextStyle(string Font,double Size,bool Bold,bool Italic,bool Shadow,bool Left,string Ink,string Fill="Transparent");
internal sealed record CardStyle(string Header="",string Font="Microsoft YaHei UI",double Size=60,
    bool Bold=true,bool Italic=false,bool Shadow=false,bool Left=false,
    string Ink="#FFFFFF",string Background="#0E3844",bool Gradient=true,TextStyle? HeaderFace=null,TextStyle? DetailFace=null,string Fill="Transparent")
{
    internal TextStyle Main=>new(Font,Size,Bold,Italic,Shadow,Left,Ink,Fill);
    internal TextStyle Top=>HeaderFace??(Main with{Size=Math.Min(25,Size*.52),Bold=false,Fill="Transparent"});
    internal TextStyle Bottom=>DetailFace??(Main with{Size=Math.Max(14,Size*.48),Bold=false,Fill="Transparent"});
}
internal sealed record Slide(string Heading,string Detail,double At,double Length,CardStyle Style);
internal sealed record MovieExtras(CardStyle Style,List<Slide> Pages,int Preset,int Width,int Height,
    int Palette,int FrameRate,int Dither,double Gain,int Bitrate,bool Sharp,int Ease);

public partial class TimelineWindow
{
    CardStyle cardStyle=new();
    readonly List<Slide> slides=new();
    Slide Draft()=>new(Heading.Text,Subheading.Text,Seconds(CardAt),Seconds(CardLength),cardStyle);
    internal static BitmapSource DesignCard(int w,int h,Slide slide)
    {
        if(w<=0||h<=0||(long)w*h>66000000)throw new ArgumentException("请先打开有效的视频。");
        if(string.IsNullOrWhiteSpace(slide.Heading))throw new ArgumentException("请填写标题。");
        var s=slide.Style;
        if(s.Size<8||s.Size>220)throw new ArgumentException("标题字号范围为 8 至 220。");

        var fg=(Color)ColorConverter.ConvertFromString(s.Ink);var bg=(Color)ColorConverter.ConvertFromString(s.Background);
        var accent=Color.FromRgb((byte)(fg.R*.6+bg.R*.4),(byte)(fg.G*.6+bg.G*.4),(byte)(fg.B*.6+bg.B*.4));
        var brush=s.Gradient?(Brush)new LinearGradientBrush(bg,Color.FromRgb((byte)(bg.R*.52+10),(byte)(bg.G*.52+83),(byte)(bg.B*.52+73)),35):new SolidColorBrush(bg);
        var root=new Grid{Width=1280,Height=1280d*h/w,Background=brush,ClipToBounds=true};
        UserContent.Keep(root);
        double rh=root.Height;
        var stack=new StackPanel{Width=1088};
        var align=s.Left?HorizontalAlignment.Left:HorizontalAlignment.Center;
        TextBlock Block(string t,TextStyle face){
            if(!double.IsFinite(face.Size)||face.Size<4||face.Size>220)throw new ArgumentException("字号范围为 4 至 220。");
            var font=Fonts.SystemFontFamilies.FirstOrDefault(f=>string.Equals(f.Source,face.Font,StringComparison.OrdinalIgnoreCase))??new FontFamily("Microsoft YaHei UI");
            return new(){
                Text=t,FontFamily=font,FontSize=face.Size,FontWeight=face.Bold?FontWeights.Bold:FontWeights.Normal,
                FontStyle=face.Italic?FontStyles.Italic:FontStyles.Normal,TextAlignment=face.Left?TextAlignment.Left:TextAlignment.Center,
                TextWrapping=TextWrapping.Wrap,Foreground=new SolidColorBrush((Color)ColorConverter.ConvertFromString(face.Ink)),
                Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString(face.Fill)),
                Effect=face.Shadow?new DropShadowEffect{BlurRadius=5,Opacity=.45,ShadowDepth=3}:null
            };
        }
        if(!string.IsNullOrWhiteSpace(s.Header))
        {
            var header=Block(s.Header,s.Top);
            header.Margin=new Thickness(96,rh*.064,96,0);header.VerticalAlignment=VerticalAlignment.Top;
            header.MaxHeight=rh*.13;header.Opacity=.84;root.Children.Add(header);
        }
        stack.Children.Add(new Border{Width=92,Height=6,CornerRadius=new CornerRadius(3),Background=new SolidColorBrush(accent),
            HorizontalAlignment=align,Margin=new Thickness(0,0,0,24)});
        stack.Children.Add(Block(slide.Heading,s.Main));
        if(!string.IsNullOrWhiteSpace(slide.Detail))
        {
            var detail=Block(slide.Detail,s.Bottom);detail.Margin=new Thickness(0,24,0,0);detail.Opacity=.87;
            stack.Children.Add(detail);
        }
        root.Children.Add(new Viewbox{StretchDirection=System.Windows.Controls.StretchDirection.DownOnly,Child=stack,
            HorizontalAlignment=align,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(96,rh*.19,96,rh*.12)});
        var holder=new Viewbox{Width=w,Height=h,Child=root,Stretch=Stretch.Fill};
        holder.Measure(new Size(w,h));holder.Arrange(new Rect(0,0,w,h));holder.UpdateLayout();
        var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(holder);bmp.Freeze();
        return bmp;
    }
    static TitlePage ExportCard(string dir,int n,int width,int height,Slide page)
    {
        var bmp=DesignCard(width,height,page);
        var name=Path.Combine(dir,"card"+n+".png");
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var stream=File.Create(name))png.Save(stream);
        return new TitlePage(name,page.At,page.Length);
    }
    void RefreshCards()
    {
        TitlesList.ItemsSource=slides.Select((s,i)=>$"{i+1}   {s.At:0.###} s    {s.Heading.Replace('\n',' ')}").ToList();
        TitlesList.Visibility=slides.Count>0?Visibility.Visible:Visibility.Collapsed;
        UpdateTracks();
    }
    void StoreCard(object sender,RoutedEventArgs e)
    {
        try{
            var page=Draft();
            if(page.At<Seconds(In)||page.At>Seconds(Out)||page.Length<.1||page.Length>600||slides.Count>=64)
                throw new ArgumentException("请核对插入点与时长，列表至多容纳 64 个标题。");
            DesignCard(360,202,page);
            slides.Add(page);
            UseCard.IsChecked=false;
            RefreshCards();
            Info.Text="标题已加入列表。可继续输入下一张标题，双击列表可取回编辑。";
        }catch(Exception ex){Info.Text=ex.Message;}
    }
    void RemoveTitle(object sender,RoutedEventArgs e)
    {
        int index=TitlesList.SelectedIndex;if(index<0)return;
        slides.RemoveAt(index);RefreshCards();
    }
    void ChooseTitle(object sender,SelectionChangedEventArgs e)
    {
        int index=TitlesList.SelectedIndex;if(index<0||index>=slides.Count)return;
        Pause();Position.Value=slides[index].At;
    }
    internal void EditTitle(object sender,MouseButtonEventArgs? e)
    {
        int index=TitlesList.SelectedIndex;if(index<0||index>=slides.Count)return;
        var page=slides[index];
        if(UseCard.IsChecked==true){
            try{slides[index]=Draft();}catch(Exception ex){Info.Text=ex.Message;return;}
        }else slides.RemoveAt(index);
        Heading.Text=page.Heading;Subheading.Text=page.Detail;CardAt.Text=N(page.At);CardLength.Text=N(page.Length);
        cardStyle=page.Style;UseCard.IsChecked=true;RefreshCards();
    }
    void TitleSettings(object sender,RoutedEventArgs e)
    {
        int width=media.Width>0?media.Width:1280,height=media.Height>0?media.Height:720;
        var dlg=new CardDesigner(this,cardStyle,Heading.Text,Subheading.Text,width,height);
        if(dlg.ShowDialog()==true){
            cardStyle=dlg.Accepted;Heading.Text=dlg.Main;Subheading.Text=dlg.Sub;UseCard.IsChecked=true;UpdateTracks();
        }
    }
}
