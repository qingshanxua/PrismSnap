using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.IO;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed record ContactOptions(int Layout,int Gap,int Columns,int Scale,string Color,string Font,int Size,bool Bold,bool Number,bool Names,bool Shadow,string Heading,int Alignment,bool Uniform);
internal static class ContactSheet
{
    internal static BitmapSource Compose(IReadOnlyList<PageSource> pages,ContactOptions opt,int maxPreview=0)
    {
        if(pages.Count==0)throw new ArgumentException("至少添加一张图片。");
        int n=pages.Count;
        int columns=opt.Layout==0?1:opt.Layout==1?n:Math.Min(n,Math.Max(1,opt.Columns));
        int rows=(n+columns-1)/columns;
        bool captions=opt.Number||opt.Names;
        int captionHeight=captions?opt.Size*2+4:0;
        int margin=opt.Shadow?10:0;
        var images=pages.Select(p=>p.Render()).ToArray();
        int cellWidth=images.Max(x=>x.PixelWidth),cellHeight=images.Max(x=>x.PixelHeight);
        var w=new int[columns];var h=new int[rows];var sizes=new Size[n];
        for(int k=0;k<n;k++)
        {
            int col=k%columns,row=k/columns;
            var b=images[k];
            var scale=opt.Scale/100d;
            if(opt.Uniform)scale*=opt.Layout==1?(double)cellHeight/b.PixelHeight:(double)cellWidth/b.PixelWidth;
            int width=Math.Max(1,checked((int)Math.Round(b.PixelWidth*scale)));
            int height=Math.Max(1,checked((int)Math.Round(b.PixelHeight*scale)));
            sizes[k]=new Size(width,height);
            w[col]=Math.Max(w[col],width+2*margin);
            h[row]=Math.Max(h[row],height+2*margin+captionHeight);
        }
        int head=string.IsNullOrWhiteSpace(opt.Heading)?0:opt.Size*2+14;
        int widthSum=checked(w.Sum()+opt.Gap*(columns-1)),heightSum=checked(h.Sum()+opt.Gap*(rows-1)+head);
        double ratio=maxPreview>0?Math.Min(1,maxPreview/(double)Math.Max(widthSum,heightSum)):1;
        var face=new Typeface(new FontFamily(opt.Font),FontStyles.Normal,opt.Bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
        var background=B(opt.Color);
        var light=((SolidColorBrush)background).Color;
        var textBrush=light.R*.3+light.G*.59+light.B*.11<126&&light.A>70?Brushes.White:B(Ink);
        var result=Images.Draw(Math.Max(1,(int)Math.Ceiling(widthSum*ratio)),Math.Max(1,(int)Math.Ceiling(heightSum*ratio)),dc=>{
            dc.PushTransform(new ScaleTransform(ratio,ratio));
            dc.DrawRectangle(background,null,new Rect(0,0,widthSum,heightSum));
            void Label(string text,double x,double y,double width,double size){
                var t=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,face,size,textBrush,1)
                    {MaxTextWidth=Math.Max(1,width-6),MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center};
                dc.DrawText(t,new Point(x+3,y));
            }
            if(head>0)Label(opt.Heading,0,6,widthSum,opt.Size*1.2);
            int top=head;
            for(int row=0;row<rows;row++)
            {
                int left=0;
                for(int col=0;col<columns;col++)
                {
                    int k=row*columns+col;if(k>=n)break;
                    var size=sizes[k];double align=opt.Alignment*.5;
                    var rect=new Rect(left+margin+Math.Round((w[col]-2*margin-size.Width)*align),top+margin+Math.Round((h[row]-2*margin-size.Height-captionHeight)*align),size.Width,size.Height);
                    if(opt.Shadow)
                    for(int q=7;q>=1;q--)
                        dc.DrawRoundedRectangle(B("#0C061832"),null,new Rect(rect.X+3-q*.65,rect.Y+5-q*.65,size.Width+q*1.3,size.Height+q*1.3),q,q);
                    dc.DrawImage(images[k],rect);
                    if(captions)
                    {
                        string title=(opt.Number?$"{k+1:00}   ":"")+(opt.Names?pages[k].Title:"");
                        Label(title,left,top+h[row]-captionHeight+5,w[col],opt.Size);
                    }
                    left+=w[col]+opt.Gap;
                }
                top+=h[row]+opt.Gap;
            }
            dc.Pop();
        });
        // Glyph antialiasing can leave 254 alpha on fully opaque paper.
        // Store opaque images without an alpha channel, leaving translucent paper alone.
        if(light.A<255)return result;
        var opaque=new FormatConvertedBitmap(result,PixelFormats.Bgr32,null,0);
        opaque.Freeze();return opaque;
    }
}
internal sealed partial class Preferences
{
    public string PagePrefix{get;set;}="页面";
    public int PageCounter{get;set;}=1;
    public int PageStep{get;set;}=1;
    public int PageDigits{get;set;}=3;
    public bool KeepCounter{get;set;}
}

