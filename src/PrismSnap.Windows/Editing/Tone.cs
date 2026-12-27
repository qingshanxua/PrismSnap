using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public partial class Artboard
{
    int alphaThreshold=12;
    bool alphaAll,alphaSoft;
    internal static BitmapSource Stylize(BitmapSource b,string mode)
    {
        int w=b.PixelWidth,h=b.PixelHeight;
        var p=Pixels(b);
        if(mode=="enhance")
        {
            int[] hist=new int[256];
            for(int i=0;i<p.Length;i+=4) if(p[i+3]!=0) hist[(p[i]*19+p[i+1]*183+p[i+2]*54)>>8]++;
            int a=0,z=255,low=0,high=0,threshold=hist.Sum()/200;
            while(a<254&&(low+=hist[a])<=threshold)a++;
            while(z>1&&(high+=hist[z])<=threshold)z--;
            if(z-a<4)return b;
            var lut=Enumerable.Range(0,256).Select(i=>Clamp((i-a)*255d/(z-a))).ToArray();
            for(int i=0;i<p.Length;i+=4)for(int j=0;j<3;j++)p[i+j]=lut[p[i+j]];
            return Pixels(p,w,h);
        }
        if(mode=="oil")
        {
            byte[] src=(byte[])p.Clone();
            Parallel.For(0,h,y=>{
                Span<int> bin=stackalloc int[64];
                for(int x=0;x<w;x++)
                {
                    bin.Clear();
                    for(int yy=Math.Max(0,y-3);yy<=Math.Min(h-1,y+3);yy++)
                    for(int xx=Math.Max(0,x-3);xx<=Math.Min(w-1,x+3);xx++)
                    {
                        int t=(yy*w+xx)*4;if(src[t+3]==0)continue;
                        int k=((src[t]+src[t+1]*2+src[t+2])>>6)*4;
                        bin[k]++;bin[k+1]+=src[t];bin[k+2]+=src[t+1];bin[k+3]+=src[t+2];
                    }
                    int best=0;for(int i=4;i<64;i+=4)if(bin[i]>bin[best])best=i;
                    if(bin[best]>0)for(int i=0;i<3;i++)p[4*(y*w+x)+i]=(byte)(bin[best+i+1]/bin[best]);
                }
            });
            return Pixels(p,w,h);
        }
        var blur=mode=="sketch"?BoxBlur((byte[])p.Clone(),w,h,4):null;
        for(int i=0;i<p.Length;i+=4)
        {
            int blue=p[i],g=p[i+1],r=p[i+2];
            if(mode=="sepia")
            {
                p[i]=Clamp(.272*r+.534*g+.131*blue);p[i+1]=Clamp(.349*r+.686*g+.168*blue);p[i+2]=Clamp(.393*r+.769*g+.189*blue);
            }
            else
            {
                double gray=blue*.0722+g*.7152+r*.2126;
                double v=blur!=null?255*(gray+1)/(blur[i]*.0722+blur[i+1]*.7152+blur[i+2]*.2126+1):gray>=128?255:0;
                p[i]=p[i+1]=p[i+2]=Clamp(v);
            }
        }
        return Pixels(p,w,h);
    }
    internal static BitmapSource Tune(BitmapSource b,string mode,int radius,int amount)
    {
        var w=b.PixelWidth;var h=b.PixelHeight;
        var v=Pixels(b);var soft=BoxBlur((byte[])v.Clone(),w,h,radius);
        double k=amount/100d;
        for(int i=0;i<v.Length;i+=4)
        {
            double brightness=(soft[i]*.0722+soft[i+1]*.7152+soft[i+2]*.2126)/255;
            for(int j=i;j<i+3;j++)v[j]=Clamp(mode switch{
                "details"=>v[j]+(v[j]-soft[j])*k,
                "soften"=>v[j]+(soft[j]-v[j])*k,
                _=>v[j]+(127.5-255*brightness)*k*(1-Math.Abs(v[j]-127.5)/140)
            });
        }
        return Pixels(v,w,h);
    }
    private void TransparencyDialog()
    {
        var panel=new StackPanel();var sheet=Sheet("移除指定背景色",panel,Window.GetWindow(this),536);
        var source=Render();int w=source.PixelWidth,h=source.PixelHeight;
        double k=Math.Min(1,Math.Min(480d/w,249d/h));
        int pw=Math.Max(1,(int)Math.Round(k*w)),ph=Math.Max(1,(int)Math.Round(k*h));
        var mini=k==1?source:Raster(pw,ph,d=>d.DrawImage(source,new Rect(0,0,pw,ph)));
        var sample=new Image{Source=mini,Stretch=Stretch.Uniform,Cursor=System.Windows.Input.Cursors.Cross};
        var holder=new Border{Height=Math.Max(92,Math.Min(252,SystemParameters.WorkArea.Height-405)),Child=sample,Background=Checker()};
        Point point=new(0,0);
        var help=Label("",12);help.Margin=new Thickness(0,8,0,7);
        panel.Children.Add(holder);panel.Children.Add(help);
        var tol=Numeric(panel,"色差容限  0 – 255",alphaThreshold);
        var all=new CheckBox{Content="匹配全图相似颜色",IsChecked=alphaAll,Margin=new Thickness(0,8,18,4)};
        var aa=new CheckBox{Content="柔化边缘",IsChecked=alphaSoft,Margin=new Thickness(0,8,0,4)};
        var show=new CheckBox{Content="预览",IsChecked=true,Margin=new Thickness(18,8,0,4)};
        void Update(){
            if(!byte.TryParse(tol.Text,out var t)){help.Text="色差容限请输入 0 至 255 之间的整数。";return;}
            help.Text=$"单击图片取样    X {(int)point.X}    Y {(int)point.Y}    ·    "+(all.IsChecked==true?"全图":"连通区域");
            sample.Source=show.IsChecked==true?FillPixels(mini,new Point(point.X*pw/w,point.Y*ph/h),true,t,all.IsChecked==true,aa.IsChecked==true):mini;
        }
        sample.MouseLeftButtonDown+=(_,e)=>{
            var p=e.GetPosition(sample);
            double f=Math.Min(sample.ActualWidth/pw,sample.ActualHeight/ph);
            double x=(p.X-(sample.ActualWidth-pw*f)/2)/f,y=(p.Y-(sample.ActualHeight-ph*f)/2)/f;
            if(x>=0&&y>=0&&x<pw&&y<ph){point=new Point(Math.Floor(x*w/pw),Math.Floor(y*h/ph));Update();}
        };
        tol.TextChanged+=(_,_)=>Update();all.Click+=(_,_)=>Update();aa.Click+=(_,_)=>Update();show.Click+=(_,_)=>Update();
        panel.Children.Add(Kit.Row(all,aa,show));
        bool direct=true;
        var reset=Btn("重置",()=>{point=new Point(0,0);tol.Text="12";all.IsChecked=aa.IsChecked=false;show.IsChecked=true;Update();});
        var outside=Btn("转到画布取色",()=>{if(byte.TryParse(tol.Text,out var t)){direct=false;sheet.DialogResult=true;}});
        var ok=Btn("应用",()=>{if(byte.TryParse(tol.Text,out var t))sheet.DialogResult=true;});ok.Tag="primary";
        var cancel=Btn("取消",sheet.Close);cancel.IsCancel=true;
        var row=Kit.Row(reset,outside,cancel,ok);row.HorizontalAlignment=HorizontalAlignment.Right;panel.Children.Add(row.Space(0,14));
        Update();if(sheet.ShowDialog()!=true)return;
        alphaThreshold=int.Parse(tol.Text);alphaAll=all.IsChecked==true;alphaSoft=aa.IsChecked==true;
        if(direct)Flood(point,true);else PickTool("transparent");
    }
}
