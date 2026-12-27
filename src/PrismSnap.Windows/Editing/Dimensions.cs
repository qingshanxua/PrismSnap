using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Collections.Generic;
using static PrismSnap.Kit;
using Forms=System.Windows.Forms;

namespace PrismSnap;
internal static class Dimensions
{
    internal sealed record DimensionsValue(int W,int H,int Dpi,int Anchor,Color Color,bool Smooth);
    internal static BitmapSource Paint(BitmapSource? src,DimensionsValue value,bool canvas)
    {
        var w=value.W;var h=value.H;
        var result=Images.Draw(w,h,dc=>{
            if(src==null)return;
            if(canvas){
                int x=(int)Math.Round((w-src.PixelWidth)*(value.Anchor%3)*.5);
                int y=(int)Math.Round((h-src.PixelHeight)*(value.Anchor/3)*.5);
                dc.DrawImage(src,new Rect(x,y,src.PixelWidth,src.PixelHeight));
            }else{
                var group=new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(group,value.Smooth?BitmapScalingMode.Fant:BitmapScalingMode.NearestNeighbor);
                using(var ctx=group.Open())ctx.DrawImage(src,new Rect(0,0,w,h));
                dc.DrawDrawing(group);
            }
        },new SolidColorBrush(value.Color));
        return Images.WithResolution(result,value.Dpi);
    }
    internal static (int w,int h) ConvertSize(double x,double y,int unit,int dpi,int w,int h)
    {
        static int Round(double n)=>Math.Max(1,checked((int)Math.Round(n,MidpointRounding.AwayFromZero)));
        if(x<=0||y<=0||!double.IsFinite(x)||!double.IsFinite(y)||dpi is <1 or >4800)throw new ArgumentException("宽高与分辨率必须为正数。");
        return unit switch{1=>(Round(x*w/100d),Round(y*h/100d)),2=>(Round(x*dpi),Round(y*dpi)),3=>(Round(x*dpi/2.54),Round(y*dpi/2.54)),_=>(Round(x),Round(y))};
    }
    internal static BitmapSource? Show(Window? owner,BitmapSource? source=null,bool canvas=false)
    {
        bool empty=source==null;
        int w=source?.PixelWidth??1280,h=source?.PixelHeight??720;
        var title=empty?"新建画布":canvas?"调整画布大小":"调整图像尺寸";
        var panel=Col(T(title,19,Ink,true),T(empty?"选择标准尺寸或指定打印单位。":$"原图    {w:N0} × {h:N0} px   ·   {(w*(double)h/1000000):0.##} MP",13,Muted).Space(0,6,0,16)).Space(22,20,22,20);
        var dialog=Dialog(owner,title,492,panel);
        var screen=Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
        var sizes=new[]{(120,90),(160,120),(200,150),(320,240),(400,300),(640,480),(800,600),(1024,768),(1200,900),(1280,720),(1280,800),(1280,1024),(1366,768),(1440,900),(1600,1200),(1920,1080),(2560,1440),(3200,1800),(3840,2160),(screen.Width,screen.Height)};
        var presets=new ComboBox{ItemsSource=sizes.Select((s,i)=>i==sizes.Length-1?"当前屏幕":$"{s.Item1} × {s.Item2}").Concat(new[]{"A4  ·  210 × 297 mm","北美信纸  ·  8.5 × 11 in"}).ToArray(),Width=202,SelectedIndex=-1};
        var units=new ComboBox{ItemsSource=new[]{"像素","百分比","英寸","厘米"},SelectedIndex=0,Width=94};
        var width=new TextBox{Text=w.ToString(),Width=81};var height=new TextBox{Text=h.ToString(),Width=81};
        var resolution=new TextBox{Text=((int)Math.Round(source?.DpiX??96)).ToString(),Width=77};
        var aspect=new CheckBox{Content="锁定比例",IsChecked=!empty&&!canvas,Margin=new Thickness(0,7,20,7)};
        var smooth=new CheckBox{Content="平滑抗锯齿",IsChecked=true,Visibility=empty||canvas?Visibility.Collapsed:Visibility.Visible};
        var anchor=new ComboBox{ItemsSource=new[]{"左上","顶部居中","右上","左中","正中","右中","左下","底部居中","右下"},SelectedIndex=4,Width=108};
        var colors=new ComboBox{ItemsSource=new[]{"透明","白色","黑色","自选颜色"},SelectedIndex=empty?1:0,Width=132};
        var color=new TextBox{Text="#F2F6F9",Width=115};
        var sample=T("",13,Teal,true);var error=T("",12,"#C44430");error.TextWrapping=TextWrapping.Wrap;
        bool busy=false;int oldUnit=0;
        var row=Row(T("预设").Space(0,0,12),presets,T("分辨率").Space(12,0,6),resolution,T("dpi").Space(5));panel.Children.Add(row);
        panel.Children.Add(Row(T("宽度").Space(0,0,12),width,T("×").Space(6,0,6),T("高度").Space(0,0,9),height,units.Space(10),Btn("交换",()=>Set(height.Text,width.Text))).Space(0,14));
        panel.Children.Add(Row(aspect,smooth).Space(0,7,0,6));
        void Set(string x,string y){
            busy=true;width.Text=x;height.Text=y;busy=false;Preview();
        }
        int Dpi()=>int.TryParse(resolution.Text,out int n)&&n is >=20 and <=2400?n:throw new ArgumentException("DPI 范围 20 至 2400。");
        (int w,int h) Current(int unit)=>ConvertSize(double.Parse(width.Text),double.Parse(height.Text),unit,Dpi(),w,h);
        void Preview(){
            if(busy)return;
            try{
                var (px,py)=Current(units.SelectedIndex);sample.Text=$"{px:N0} × {py:N0} 像素   ·   {px*2.54/Dpi():0.##} × {py*2.54/Dpi():0.##} cm";
                error.Text=px>32766||py>32766||(long)px*py>100000000?"尺寸超出范围，请缩小画布。":"";
            }catch{sample.Text="";error.Text="请输入有效的宽、高和 DPI。";}
        }
        void Sync(TextBox a,TextBox b,double factor){
            if(busy)return;
            if(aspect.IsChecked==true&&double.TryParse(a.Text,out double n)&&n>0){
                busy=true;b.Text=(n*(units.SelectedIndex==1?1:factor)).ToString(units.SelectedIndex==0?"0":"0.#####");busy=false;
            }
            Preview();
        }
        width.TextChanged+=(_,_)=>Sync(width,height,(double)h/w);height.TextChanged+=(_,_)=>Sync(height,width,(double)w/h);
        resolution.TextChanged+=(_,_)=>Preview();
        units.SelectionChanged+=(_,_)=>{
            int next=units.SelectedIndex;
            try{
                var (px,py)=Current(oldUnit);
                double Convert(int n,int original)=>next switch{1=>n*100d/original,2=>n/(double)Dpi(),3=>n*2.54/Dpi(),_=>n};
                Set(Convert(px,w).ToString("0.#####"),Convert(py,h).ToString("0.#####"));
            }catch{}
            oldUnit=next;
        };
        presets.SelectionChanged+=(_,_)=>{
            int i=presets.SelectedIndex;if(i<0)return;
            if(i<sizes.Length){units.SelectedIndex=0;Set(sizes[i].Item1.ToString(),sizes[i].Item2.ToString());}
            else if(i==sizes.Length){units.SelectedIndex=3;Set("21",29.7.ToString());}
            else{units.SelectedIndex=2;Set(8.5.ToString(),"11");}
            aspect.IsChecked=false;
        };
        var percents=new WrapPanel();
        foreach(int v in new[]{25,33,50,67,75,100,150,200,300,400,500})percents.Children.Add(Btn(v+"%",()=>{units.SelectedIndex=1;Set(v.ToString(),v.ToString());}));
        panel.Children.Add(percents);
        if(canvas)panel.Children.Add(Row(T("图像锚点").Space(0,0,8),anchor).Space(0,12));
        if(empty||canvas)panel.Children.Add(Row(T("背景").Space(0,0,12),colors,color.Space(10),Btn("选色…",()=>{
            using var picker=new Forms.ColorDialog{FullOpen=true};
            if(picker.ShowDialog()==Forms.DialogResult.OK){colors.SelectedIndex=3;color.Text=$"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";}
        })).Space(0,12));
        var result=(BitmapSource?)null;
        var buttons=Row();
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        if(empty)buttons.Children.Add(Btn("从剪贴板导入",()=>{if(Images.Paste() is {} b){result=b;dialog.DialogResult=true;}else error.Text="剪贴板没有图片";}));
        buttons.Children.Add(Btn("取消",dialog.Close).Space(6));
        buttons.Children.Add(Btn(empty?"新建":"应用",()=>{
            try{
                var size=Current(units.SelectedIndex);
                var bg=colors.SelectedIndex switch{1=>Colors.White,2=>Colors.Black,3=>(Color)ColorConverter.ConvertFromString(color.Text),_=>Colors.Transparent};
                result=Paint(source,new DimensionsValue(size.w,size.h,Dpi(),anchor.SelectedIndex,bg,smooth.IsChecked==true),canvas);
                dialog.DialogResult=true;
            }catch(Exception ex){error.Text=ex.GetBaseException().Message;}
        },"primary"));
        panel.Children.Add(sample.Space(0,17));panel.Children.Add(error);panel.Children.Add(buttons.Space(0,12));Preview();
        return dialog.ShowDialog()==true?result:null;
    }
}
