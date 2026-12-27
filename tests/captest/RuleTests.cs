using System;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
namespace PrismSnap;
partial class Test
{
    static void AreaTests()
    {
        var prior=Snip.Instruments;
        string? value=null;int deliveries=0;
        var settings=new Instruments{RulerPpi=100,CopyMeasure=true,Measured=s=>{value=s;deliveries++;}};
        Snip.Instruments=settings;
        try{
            using var bmp=new Bitmap(800,600);
            using var o=new CaptureOverlay("ruler",bmp,new Rectangle(0,0,bmp.Width,bmp.Height),Size.Empty);
            o.RectangleMode();
            void Drag(int x,int y,int a,int b){
                Call(o,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                Call(o,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,a,b,0));
                Call(o,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,a,b,0));
            }
            void Key(Keys k)=>Call(o,"OnKeyDown",new KeyEventArgs(k));
            Drag(30,40,230,140);
            Check(value=="200 × 100 px    ·    20000 px²"&&deliveries==1,"rectangle px area and automatic copy");
            Key(Keys.U);Drag(230,140,30,40);
            Check(value==$"{5.08:0.##} × {2.54:0.##} cm    ·    {12.9032:0.##} cm²"&&deliveries==2,"rectangle calibrated reverse cm area");
            Key(Keys.U);Drag(230,40,30,140);
            Check(value=="2 × 1 in    ·    2 in²"&&deliveries==3,"rectangle inches area");
            Key(Keys.L);Check(settings.LensOnMeasure,"area keyboard activates lens");
            settings.CopyMeasure=false;Drag(30,40,130,140);
            Check(deliveries==3&&(string?)Call(o,"MeasureText")=="1 × 1 in    ·    1 in²","disabled copy leaves previous measure intact");
            Key(Keys.R);Check(!(bool)Pick(o,"rectangularMeasure")!,"area back to linear mode");
            settings.CopyMeasure=true;Drag(30,40,30,40);Check(deliveries==3,"zero size does not copy");
            using var r=new FloatingRule(settings);Call(r,"CopyNow");
            Check(value==r.Readout&&deliveries==4,"floating ruler delivers readout to copy receiver");
        }finally{Snip.Instruments=prior;}
    }
    static void RuleTests()
    {
        var options=new Instruments{RulerPpi=100,RulerUnit=0,RulerOpacity=80};
        using var r=new FloatingRule(options);
        void Invoke(string fn,object value)=>typeof(FloatingRule).GetMethod(fn,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(r,new[]{value});
        void Key(Keys key)=>Invoke("OnKeyDown",new KeyEventArgs(key));
        Invoke("OnMouseDown",new MouseEventArgs(MouseButtons.Left,2,31,4,0));
        Invoke("OnMouseMove",new MouseEventArgs(MouseButtons.None,0,131,4,0));
        Check(r.Origin==31&&r.Marker==131&&r.Readout=="100 px","ruler double click new origin");
        Key(Keys.U);Check(r.Readout=="2.54 cm","ruler centimetre ticks calibrated");
        Key(Keys.U);Check(r.Readout=="1 in","ruler inches calibrated");
        Key(Keys.Tab);Check(r.Upright&&r.Height>r.Width,"ruler upright");
        Key(Keys.U);Key(Keys.Control|Keys.Up);Key(Keys.Down);
        Check(r.Readout=="91 px","ruler fine and coarse nudge");
        Key(Keys.Subtract);Check(options.RulerOpacity==75,"ruler reduce opacity");
        Key(Keys.Add);Check(options.RulerOpacity==80,"ruler increase opacity");
        Key(Keys.L);Check(options.LensOnMeasure,"ruler measurement lens");
        Check(Math.Abs(FloatingRule.CalibratedPpi(new Size(1200,900),15)-100)<.0001,"ruler diagonal calibration");
        Check(FloatingRule.Scale(2,96,1)==(6,16)&&FloatingRule.Scale(1,101.6,1)==(4,10),"ruler inch and centimetre scales");
        using(var image=new Bitmap(r.Width,r.Height)){r.DrawToBitmap(image,new Rectangle(0,0,r.Width,r.Height));image.Save("ruler-v.png",System.Drawing.Imaging.ImageFormat.Png);}
        Key(Keys.Home);Check(!r.Upright&&r.Origin==0,"ruler reset axes and origin");
        using(var image=new Bitmap(r.Width,r.Height)){r.DrawToBitmap(image,new Rectangle(0,0,r.Width,r.Height));image.Save("ruler-h.png",System.Drawing.Imaging.ImageFormat.Png);}
        typeof(FloatingRule).GetMethod("BuildMenu",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(r,null);
        Check(r.ContextMenuStrip?.Items.Count>=18,"ruler native tool menu");
    }
}
