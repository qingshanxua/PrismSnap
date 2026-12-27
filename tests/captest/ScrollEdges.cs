using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
namespace PrismSnap;

partial class Test
{
    static void ScrollEdges()
    {
        const int w=531,h=467,total=2600;
        int[] steps={137,106,115,148,104,72,97,11,118,83,32,19,1};
        var random=new Random(748);
        var page=Enumerable.Range(0,w*total).Select(_=>random.Next(0x1000000)).ToArray();
        var failures=new List<string>();
        void Series(string name,int[] content,int top,int bottom,int[] deltas,bool save=false)
        {
            int offset=0,prediction=0;
            var stitch=new LongShot.Stitch(Frame(content,w,h,0,top,bottom));
            foreach(int d in deltas){
                offset+=d;
                var frame=Frame(content,w,h,offset,top,bottom);
                int actual=LongShot.Offset(stitch.Previous,frame,prediction);
                if(actual!=d)failures.Add(name+" expected "+d+" actual "+actual);
                prediction=d;stitch.Add(frame,d);
            }
            var merged=stitch.Finish();
            var expected=Frame(content,w,h+offset,0,top,bottom).Pixels;
            var got=Pixels(merged);
            int changes=got.Where((p,i)=>p!=expected[i]).Count();
            if(changes>0)failures.Add(name+" lost or duplicated "+changes+" pixels");
            if(save){
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(merged));
                using(var f=File.Create("scroll-verify.png"))encoder.Save(f);
            }
            if(!failures.Any(x=>x.StartsWith(name+" ")))Check(true,$"{name} {deltas.Length} scrolls, {top} header, {bottom} footer, {got.Length} pixels");
        }
        Series("header",page,208,19,steps);
        Series("footer",page,12,216,steps);
        Series("asymmetrical",page,158,60,new[]{192,130,158,202,37,145,81});
        var soft=new int[w*total];
        for(int i=0;i<soft.Length;i++)soft[i]=(242+random.Next(11))*0x10101;
        Series("lowContrast",soft,127,33,steps);
        var pattern=Enumerable.Range(0,w*total).Select(i=>{
            int x=i%w,y=i/w;
            return (((y*29+x*37+y/7)%256)<<16)|(((x+y*3+y/23)%256)<<8)|((x^y)&255);
        }).ToArray();
        Series("rowCode",pattern,221,33,steps,true);
        using var pageText=new Bitmap(w,total,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(pageText)){
            g.Clear(Color.FromArgb(21,37,49));
            for(int j=0;j<78;j++){
                g.FillRectangle(Brushes.DarkSlateGray,21,j*32+1,491,1);
                g.FillRectangle(Brushes.Aquamarine,22,j*32+9,20+random.Next(78),14);
                g.DrawString("栏目 "+(j+1)+"    Service record  PR-"+(j+1277),SystemFonts.DefaultFont!,Brushes.WhiteSmoke,152,j*32+6);
            }
        }
        Series("stripedList",Pixels(pageText),201,21,steps);
        if(failures.Count>0)throw new Exception(string.Join("\n",failures.Take(16)));
    }
}