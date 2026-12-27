using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
namespace PrismSnap;
partial class Test
{
    static void PointReadings()
    {
        var before=Snip.Instruments;
        var sent=new List<string>();
        var prefs=new Instruments{CopyMeasure=true,RulerPpi=100,Measured=sent.Add};
        Snip.Instruments=prefs;
        try
        {
            using var image=new Bitmap(800,600);
            CaptureOverlay Overlay(string mode)=>new CaptureOverlay(mode,image,new Rectangle(-201,82,800,600),Size.Empty);
            void Key(object o, Keys k)=>Call(o,"OnKeyDown",new KeyEventArgs(k));
            void Mouse(object o,string type,int x,int y,int clicks=1)=>Call(o,"OnMouse"+type,
                new MouseEventArgs(type=="Move"?MouseButtons.None:MouseButtons.Left,clicks,x,y,0));
            void Click(object o,int x,int y){Mouse(o,"Down",x,y);Mouse(o,"Up",x,y);}
            string Read(CaptureOverlay o)=>(string)Call(o,"MeasureText")!;
            Point Endpoint(CaptureOverlay o)=>(Point)Pick(o,"arm")!;
            using(var o=Overlay("ruler"))
            {
                o.RectangleMode();
                Click(o,290,280);Mouse(o,"Move",90,180);
                Check(sent.Count==0&&Read(o).Contains("20000 px²"),"two corner rectangle live preview without copying");
                Click(o,90,180);
                Check(sent.Count==1&&sent[0]=="200 × 100 px    ·    20000 px²","reverse two click rectangle committed once");
                Mouse(o,"Move",600,560);
                Check(Read(o)==sent[0],"rectangle fixed after mouse release");
                Click(o,240,140);Click(o,240,176);
                Check(sent.Count==1,"zero width skips copy");
                Mouse(o,"Move",241,141);Key(o,Keys.Enter);
                Check(sent.Count==2&&sent[^1]=="1 × 1 px    ·    1 px²","keyboard accepts single square pixel");
                Click(o,140,145);Key(o,Keys.Back);Click(o,6,15);Click(o,106,55);
                Check(sent.Count==3&&sent[^1].StartsWith("100 × 40 px"),"backspace clears partial rectangle before restarting");
                Click(o,555,122);Key(o,Keys.R);
                Click(o,10,10);Click(o,13,14);
                Check(sent.Count==4&&sent[^1].StartsWith("5 px"),"switching from area to line resets pending point");
            }
            sent.Clear();
            using(var o=Overlay("ruler"))
            {
                Click(o,110,105);Mouse(o,"Move",310,125);
                Check(Endpoint(o)==new Point(310,125),"line live end follows pointer between clicks");
                Key(o,Keys.ControlKey);
                Check(Endpoint(o)==new Point(310,105)&&Read(o).StartsWith("200 px"),"press Ctrl without motion projects horizontal");
                Call(o,"OnKeyUp",new KeyEventArgs(Keys.ControlKey));
                Check(Endpoint(o)==new Point(310,125),"release Ctrl restores real position");
                Key(o,Keys.ControlKey);Click(o,310,125);
                Check(sent.Count==1&&sent[0].StartsWith("200 px")&&sent[0].EndsWith("0.0°"),"Ctrl two click horizontal alignment");
                Mouse(o,"Down",170,250);Mouse(o,"Move",160,72);Mouse(o,"Up",160,72);
                Check(sent.Count==2&&sent[1].StartsWith("178 px")&&sent[1].EndsWith("90.0°"),"Ctrl reverse drag vertical alignment");
                Call(o,"OnKeyUp",new KeyEventArgs(Keys.ControlKey));
                Click(o,99,101);Click(o,100,101);
                Check(sent.Count==3&&sent[^1].StartsWith("1 px"),"one pixel distance");
                Key(o,Keys.Home);Click(o,21,72);Mouse(o,"Move",81,152);Key(o,Keys.Enter);
                Check(sent.Count==4&&sent[^1].StartsWith("100 px"),"Enter commits a 60 80 triangle distance");
                Key(o,Keys.Control|Keys.C);
                Check(o.ClipboardResult==sent[^1],"Ctrl C returns committed readout");
            }
            sent.Clear();
            using(var o=Overlay("angle"))
            {
                Click(o,250,200);Click(o,350,200);
                Check(sent.Count==0,"angle centre and first leg do not copy yet");
                Mouse(o,"Move",250,90);Check(Read(o).EndsWith("90.0°")&&sent.Count==0,"angle follows second leg");
                Click(o,250,90);
                Check(sent.Count==1&&sent[0].EndsWith("90.0°"),"angle three point commit");
                Click(o,150,150);Click(o,100,100);Click(o,200,150);
                Check(sent.Count==2&&sent[^1].EndsWith("135.0°"),"obtuse three point angle");
                Click(o,150,150);Click(o,70,150);Click(o,150,150);
                Check(sent.Count==2,"zero length second leg waits for valid point");
                Click(o,220,150);
                Check(sent.Count==3&&sent[^1].EndsWith("180.0°"),"collinear arms 180 degrees");
            }
            sent.Clear();
            using(var r=new FloatingRule(prefs))
            {
                Mouse(r,"Down",71,4);Mouse(r,"Move",231,4);
                Check(r.Readout=="160 px"&&sent.Count==0,"two ticks preview before auto copy");
                Mouse(r,"Up",271,4);
                Check(sent.Count==1&&sent[0]=="200 px"&&r.Marker==271&&r.Origin==71,"drag across two ticks actual released position");
                Mouse(r,"Down",260,7);Mouse(r,"Move",35,7);Mouse(r,"Up",35,7);
                Check(sent.Count==2&&sent[1]=="225 px"&&r.Origin==260&&r.Marker==35,"reverse tick span positive");
                Key(r,Keys.Tab);int side=r.ClientSize.Width-4;
                Mouse(r,"Down",side,48);Mouse(r,"Up",side,148);
                Check(sent.Count==3&&sent[^1]=="100 px"&&r.Upright,"vertical tick range");
                Key(r,Keys.U);Check(r.Readout==$"{2.54:0.##} cm","dragged span units conversion");
                Mouse(r,"Down",side,220);Mouse(r,"Move",side,22);
                Call(r,"OnMouseCaptureChanged",EventArgs.Empty);
                Check(r.Marker==148&&r.Origin==48&&sent.Count==3,"cancelled tick drag restored");
                prefs.CopyMeasure=false;Click(r,side,158);
                Check(sent.Count==3&&r.Marker==158&&r.Origin==48,"single click locks against previous origin");
                Key(r,Keys.C|Keys.Control);
                Check(sent.Count==4&&sent[^1]==r.Readout,"manual copy of vertical reading");
                Key(r,Keys.Space);Mouse(r,"Move",side,178);
                Check(r.Marker==178,"space unlocks tick tracking");
            }
        }finally{Snip.Instruments=before;}
    }
}
