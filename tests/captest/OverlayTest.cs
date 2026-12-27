using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using P=System.Windows.Point;
using M=System.Windows.Media;
namespace PrismSnap;
partial class Test
{
    static BindingFlags bf = BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object? Call(object obj, string member, params object[] args) => obj.GetType().GetMethods(bf).Single(m=>m.Name==member&&m.GetParameters().Length==args.Length).Invoke(obj,args);
    static void Put(object obj, string field, object? val) => obj.GetType().GetField(field,bf)!.SetValue(obj,val);
    static object? Pick(object obj,string field) => obj.GetType().GetField(field,bf)!.GetValue(obj);
    static BitmapSource Demo()
    {
        using var bmp = new Bitmap(1100,700,PixelFormat.Format32bppRgb);
        using var g=Graphics.FromImage(bmp);
        g.Clear(Color.WhiteSmoke);
        g.FillRectangle(Brushes.White,150,90,800,450);
        g.FillRectangle(Brushes.LightGray,150,90,800,52);
        g.DrawString("PrismSnap    /    Synthetic overlay render test",new Font("Segoe UI",14),Brushes.DarkSlateGray,200,101);
        var rows=new string[]{"棱镜截图", "窗口与对象", "屏幕取色", "自动滚动截图", "图片文字识别"};
        int i=0;
        foreach(var name in rows)
        {
            int y=185+(i++)*64;
            g.DrawString(name,new Font("Microsoft YaHei UI",12),Brushes.Black,217,y);
            g.FillRectangle(Brushes.SeaGreen,480,y,Math.Min(330,63*i),17);
        }
        var result=Snip.Convert(bmp);
        foreach(var mode in new[]{"rect","free","fixed","window","multi","scroll","pin","picker","magnifier","ruler","angle","crosshair","focus"})
        {
            var bounds=new Rectangle(0,0,bmp.Width,bmp.Height);
            using var form = new CaptureOverlay(mode,bmp,bounds,new Size(450,235));
            Put(form,"normal",new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel));
            Put(form,"strong",new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel));
            Put(form,"radius",148f);
            Put(form,"mouse",new Point(905,501));
            Put(form,"origin",new Point(185,154));
            Put(form,"arm",new Point(905,501));
            Put(form,"tip",new Point(470,35));
            Put(form,"area",new Rectangle(185,154,720,347));
            Put(form,"hasLine",true);
            Put(form,"twoArms",mode=="angle");
            Put(form,"dragging", mode is "rect" or "free");
            if(mode=="free") ((List<Point>)Pick(form,"stroke")!).AddRange(new[]{new Point(300,230),new Point(520,121),new Point(905,501)});
            using var render=new Bitmap(1100,700,PixelFormat.Format32bppRgb);
            using var graphics=Graphics.FromImage(render);
            using var e = new PaintEventArgs(graphics,bounds);
            Call(form,"OnPaint",e);
            Check(!Pixels(render).SequenceEqual(Pixels(bmp)),mode+" overlay render");
            render.Save(""+mode+".png");
        }
        return result;
    }
    static void TestPin(BitmapSource source)
    {
        var pin=new Pinned(source, _=>{}, _=>{}, _=>{});
        Check(pin.Snapshot()==source,"pin pristine source bypass");
        var L=(IList)Pick(pin,"marks")!;
        var tool=typeof(Pinned).GetNestedType("Tool",BindingFlags.NonPublic)!;
        var mark=typeof(Pinned).GetNestedType("Mark",BindingFlags.NonPublic)!;
        void Add(string key,string text, params P[] points) => L.Add(Activator.CreateInstance(mark,Enum.Parse(tool,key),M.Brushes.Crimson,3.0,new List<P>(points),text));
        Add("Arrow","",new P(433,83),new P(300,181));
        Add("Text","文字标注",new P(428,45));
        Add("Number","1",new P(177,197));
        Add("Rect","",new P(197,166),new P(419,219));
        Add("Pen","",new P(211,281),new P(277,285),new P(337,277),new P(388,280));
        Call(pin,"UpdateDrawing");
        var final=pin.Snapshot();
        var pixels=Pixels(final);
        Check(final.PixelWidth==source.PixelWidth && final.PixelHeight==source.PixelHeight,"pin export source coordinates");
        Check(pixels.Where((p,i)=>(p&0xffffff)!=(PixelsCached![i]&0xffffff)).Count()>2000, "pin painted marks");
        Call(pin,"Undo"); Check(!Pixels(pin.Snapshot()).SequenceEqual(pixels),"pin undo");
        Call(pin,"Redo"); Check(Pixels(pin.Snapshot()).SequenceEqual(pixels),"pin redo");
        Put(pin,"canvas",new System.Windows.Rect(-11,-12,1133,735)); Call(pin,"UpdateDrawing"); var expanded=pin.Snapshot(); var padded=Pixels(expanded); Check(expanded.PixelWidth==1133 && padded[0]==0 && padded[expanded.PixelWidth*12+11]==pixels[0],"pin expanded transparent border"); Put(pin,"canvas",new System.Windows.Rect(20,23,110,55)); Call(pin,"UpdateDrawing"); var trimmed=pin.Snapshot(); Check(trimmed.PixelWidth==110 && trimmed.PixelHeight==55 && Pixels(trimmed)[0]==pixels[23*1100+20],"pin cropped canvas"); var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(final)); using var file=System.IO.File.Create("pin.png"); encoder.Save(file); pin.Close();
    }
    static int[]? PixelsCached;
}


