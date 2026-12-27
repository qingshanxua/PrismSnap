using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace PrismSnap;

partial class Test
{
    static void LensProof()
    {
        var before=Snip.Instruments;
        try
        {
            var opt=Snip.Instruments=new Instruments
            {
                LineColor="#67DFAB",Diameter=200,Magnification=6,ScopeSize=240,ScopeZoom=4,
                Shape=0,Cross=0,ScopeLines=0,Border=false,ShowHints=false
            };
            Rectangle monitor=new(-1920,-110,1920,1080);
            Point mouse=new(-174,933);
            var sizes=Instruments.GlassSizes;
            Check(Enumerable.Range(1,9).All(i=>sizes.Contains(i*100))&&sizes.Contains(0),"magnifier size list includes 100 through 900 and full screen");
            Check(CaptureOverlay.LensBounds(monitor,mouse,0,2,true,2)==monitor,"full magnifier preserves negative coordinates and entire height");
            var fit=CaptureOverlay.LensBounds(monitor,mouse,300,1,false,1.25f);
            Check(fit==new Rectangle(-584,527,375,375),$"magnifier flips both axes without losing scale at 125 percent {fit}");
            var band=CaptureOverlay.LensBounds(monitor,mouse,200,3,false,1.5f);
            Check(band.Left==monitor.Left&&band.Width==monitor.Width&&band.Height==150,"horizontal bar fits one screen at 150 percent");
            var half=CaptureOverlay.LensBounds(monitor,mouse,900,0,true,2);
            Check(half.Size==new Size(1800,900)&&monitor.Contains(half),"half-height lens with large font scale");
            var displays=new[]{monitor,new Rectangle(0,0,1920,1080),new Rectangle(-333,-1000,768,1350),new Rectangle(310,42,1366,768),new Rectangle(-443,65,640,360)};
            int layouts=0;
            foreach(var disp in displays)
            foreach(var scale in new[]{1f,1.25f,1.5f,1.75f,2f,2.5f})
            foreach(int d in sizes)
            foreach(int shape in new[]{0,1,2,3})
            foreach(bool shortLens in new[]{false,true})
            foreach(int x in new[]{disp.Left,disp.Right-1,disp.Left+disp.Width/2})
            foreach(int y in new[]{disp.Top,disp.Bottom-1,disp.Top+disp.Height/2})
            {
                var rect=CaptureOverlay.LensBounds(disp,new(x,y),d,shape,shortLens,scale);
                if(rect.Width<=0||rect.Height<=0||!disp.Contains(rect))throw new Exception($"{disp} {rect} {x},{y} {scale} {d}");
                layouts++;
            }
            Check(layouts==28080,$"keep lens in one monitor in {layouts} screen, shape, point and scale combinations");
            using var source=new Bitmap(900,650);
            Color bg=Color.FromArgb(10,20,30),hot=Color.FromArgb(193,66,109);
            using(var g=Graphics.FromImage(source))g.Clear(bg);
            Point point=new Point(195,103);
            source.SetPixel(point.X,point.Y,hot);
            int guide=ColorTranslator.FromHtml(opt.LineColor).ToArgb();
            CaptureOverlay Make(string mode)
            {
                var f=new CaptureOverlay(mode,source,new Rectangle(0,0,source.Width,source.Height),Size.Empty);
                Put(f,"mouse",point);Put(f,"normal",new Font("Segoe UI",12));Put(f,"strong",new Font("Segoe UI",13));
                return f;
            }
            Point Mouse(CaptureOverlay f)=>(Point)Pick(f,"mouse")!;
            float Zoom(CaptureOverlay f)=>(float)Pick(f,"mag")!;
            void Key(CaptureOverlay f,Keys k)=>Call(f,"OnKeyDown",new KeyEventArgs(k));
            void Wheel(CaptureOverlay f,int delta)=>Call(f,"OnMouseWheel",new MouseEventArgs(MouseButtons.None,0,point.X,point.Y,delta));
            Rectangle Rect(CaptureOverlay f,bool scope)
            {
                var screen=(Rectangle)f.GetType().GetProperty("ScreenHere",bf)!.GetValue(f)!;
                var scale=(float)f.GetType().GetProperty("Dpi",bf)!.GetValue(f)!;
                return CaptureOverlay.LensBounds(screen,Mouse(f),scope?opt.ScopeSize:opt.Diameter,scope?1:opt.Shape,!scope&&opt.HalfHeight,scale);
            }
            Bitmap Render(CaptureOverlay f,string method="DrawGlass")
            {
                var image=new Bitmap(source.Width,source.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using var g=Graphics.FromImage(image);
                g.Clear(Color.Black);
                Call(f,method,g);
                return image;
            }
            Point Center(Rectangle r)=>new Point(r.Left+r.Width/2,r.Top+r.Height/2);
            int Cue(Bitmap b,Point p,int dx=0,int dy=0)=>b.GetPixel(p.X+dx,p.Y+dy).ToArgb();
            using(var f=Make("magnifier"))
            {
                Check(Zoom(f)==6,"magnifier applies its own zoom independently");
                using var data=Render(f);
                var p=Center(Rect(f,false));
                int count=Pixels(data).Count(c=>(c&0xffffff)==(hot.ToArgb()&0xffffff));
                Check(count==36&&Cue(data,p)==hot.ToArgb(),$"one source pixel occupies exactly six by six device pixels, got {count}");
                Key(f,Keys.N);
                using var negative=Render(f);
                Check(Cue(negative,p)==Color.FromArgb(62,189,146).ToArgb(),"negative glass inverts only the displayed colors");
                Key(f,Keys.N);Key(f,Keys.X);Key(f,Keys.I);
                using var fine=Render(f);
                Check(opt.ThinGuide&&opt.Cross==1&&opt.ScopeLines==0&&Cue(fine,p,24)==guide&&Cue(fine,p,24,1)==bg.ToArgb()&&Cue(fine,p,24,-1)==bg.ToArgb(),"one-pixel horizontal guide without a halo");
                Key(f,Keys.X);
                using var vert=Render(f);
                Check(Cue(vert,p,0,24)==guide&&Cue(vert,p,24)==bg.ToArgb()&&Cue(vert,p,1,24)==bg.ToArgb(),"vertical guide leaves adjacent pixel intact");
                Key(f,Keys.X);Key(f,Keys.I);
                using var both=Render(f);
                Check(Cue(both,p,-1,20)==guide&&Cue(both,p,24,-1)==guide&&opt.Cross==3,"both regular guides are thicker than one device pixel");
                Key(f,Keys.Left);Key(f,Keys.Up);
                Check(Mouse(f)==new Point(194,102),"magnifier arrow nudge is one pixel");
                opt.LensArrowNudge=false;Key(f,Keys.Down);Key(f,Keys.Right);
                Check(Mouse(f)==new Point(199,107),"disable fine nudge to step five pixels");
                Key(f,Keys.Control|Keys.Down);Key(f,Keys.Control|Keys.Left);
                Check(Mouse(f)==new Point(189,117),"magnifier Ctrl arrows step ten pixels");
                Key(f,Keys.Oemplus);Wheel(f,120);
                Check(Zoom(f)==7,"magnifier plus and wheel add half steps");
                Key(f,Keys.Subtract);Wheel(f,-120);
                Check(Zoom(f)==6&&opt.Magnification==6,"minus and wheel reverse transient zoom");
                Put(f,"mouse",Point.Empty);Key(f,Keys.Left);Key(f,Keys.Up);
                Check(Mouse(f)==Point.Empty,"movement clamped at top left");
                opt.Diameter=0;opt.Cross=0;
                using var full=Render(f);
                Point fc=Center(Rect(f,false));
                Check(Cue(full,fc)==bg.ToArgb()&&Cue(full,fc,-10,-10)==Color.Black.ToArgb(),"edge sample stays centered at full-screen zoom");
            }
            opt.Shape=2;opt.Diameter=100;opt.HalfHeight=true;opt.Negative=true;
            using(var f=Make("crosshair"))
            {
                Check(Zoom(f)==4&&opt.ScopeLens&&!opt.LensOnMeasure,"crosshair applies its own zoom and visibility");
                var p=Center(Rect(f,true));
                using var plain=Render(f);
                int count=Pixels(plain).Count(c=>(c&0xffffff)==(hot.ToArgb()&0xffffff));
                Check(Cue(plain,p)==hot.ToArgb()&&count==16,$"4x scope is independent of magnifier negative and half-height, got {count}");
                Key(f,Keys.S);
                using var smooth=Render(f);
                Check(opt.ScopeSmooth&&!opt.Smooth&&Cue(plain,p,1,1)!=Cue(smooth,p,1,1),"bicubic smoothing changes a sampled edge in scope only");
                Key(f,Keys.S);Key(f,Keys.C);
                using var pointer=Render(f);
                Check(opt.ScopeCursor&&!opt.ShowCursor&&!Pixels(pointer).SequenceEqual(Pixels(plain)),"scope pointer appears independently");
                Key(f,Keys.C);Key(f,Keys.X);
                using var hor=Render(f,"DrawMeasure");
                Check(Cue(hor,point,-40)==guide&&Cue(hor,point,-40,1)==Color.Black.ToArgb()&&Cue(hor,point,-40,-1)==Color.Black.ToArgb()&&Cue(hor,point,0,27)==Color.Black.ToArgb(),"single pixel horizontal crosshair uses configured line color");
                Key(f,Keys.X);
                using var vert=Render(f,"DrawMeasure");
                Check(Cue(vert,point,0,42)==guide&&Cue(vert,point,1,42)==Color.Black.ToArgb()&&Cue(vert,point,-40)==Color.Black.ToArgb(),"vertical crosshair only");
                Key(f,Keys.X);
                using var both=Render(f,"DrawMeasure");using var detail=Render(f);
                Check(Cue(both,point,0,42)==guide&&Cue(both,point,-40)==guide&&Cue(detail,p,-26)==guide&&Cue(detail,p,0,26)==guide,"crosshair orientation also applies inside scope");
                Key(f,Keys.I);
                using var thick=Render(f,"DrawMeasure");
                Check(!opt.ScopeThin&&Cue(thick,point,-40,-1)==guide,"toggle thick guide on scope with I");
                Key(f,Keys.X);
                using var none=Render(f,"DrawMeasure");
                Check(opt.ScopeLines==0&&Cue(none,point,0,42)==Color.Black.ToArgb()&&Cue(none,point,-40)==Color.Black.ToArgb(),"hide both reference lines");
                Key(f,Keys.L);
                Check(!opt.ScopeLens&&!opt.LensOnMeasure,"L toggles scope only");
                Key(f,Keys.M);Wheel(f,120);Key(f,Keys.Add);
                Check(opt.ScopeLens&&!opt.LensOnMeasure&&Zoom(f)==5,"M restores scope, wheel and plus change crosshair zoom");
                Key(f,Keys.OemMinus);Wheel(f,-120);
                Check(Zoom(f)==4&&opt.RulerOpacity==88,"scope zoom down preserves ruler opacity");
                Key(f,Keys.Control|Keys.S);Key(f,Keys.Alt|Keys.C);
                Check(!opt.ScopeSmooth&&!opt.ScopeCursor,"ignore unrelated chords");
                Key(f,Keys.Control|Keys.C);
                Check(f.ClipboardResult=="X  195    Y  103"&&!opt.ScopeCursor,"Ctrl+C copies coordinates without toggling cursor");
            }
            using(var f=Make("crosshair"))
            {
                Call(f,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,30,40,0));
                Call(f,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,90,120,0));
                Key(f,Keys.Control|Keys.C);
                Check(f.ClipboardResult=="ΔX  60    ΔY  80     100 px","Ctrl+C after crosshair measurement copies dx, dy and distance");
            }
            opt.ScopeLines=3;opt.ScopeThin=true;opt.ScopeZoom=10;
            using(var f=Make("crosshair"))
            {
                Check(Zoom(f)==10,"honor the ten times preset");
                for(int i=0;i<60;i++)Key(f,Keys.Add);
                Check(Zoom(f)==24,"clamp maximum magnification");
                for(int i=0;i<60;i++)Wheel(f,-120);
                Check(Zoom(f)==1.5f,"clamp minimum magnification");
            }
            using(var f=Make("picker"))
            {
                Key(f,Keys.Right);Key(f,Keys.Left);Key(f,Keys.Control|Keys.Up);Key(f,Keys.Control|Keys.Down);
                Check(Mouse(f)==point,"picker precision and accelerated arrow steps round trip");
                for(int i=0;i<30;i++)Key(f,Keys.Add);
                Check((int)Pick(f,"zoom")! ==24,"picker maximum zoom");
                Key(f,Keys.Space);
                Check((int)Pick(f,"zoom")! ==4,"picker space cycles from high zoom to base");
                Key(f,Keys.Subtract);Wheel(f,-120);
                Check((int)Pick(f,"zoom")! ==4,"picker minimum zoom");
                Wheel(f,120);Check((int)Pick(f,"zoom")! ==5,"picker wheel up");
                Key(f,Keys.Enter);
                Check(f.PickedColor?.ToArgb()==hot.ToArgb()&&f.SampledColor?.ToArgb()==hot.ToArgb()&&f.ClipboardResult=="#C1426D","Enter opens color result with precise sample");
            }
            opt.CopyColor=3;
            using(var f=Make("picker")){
                Key(f,Keys.Shift|Keys.Enter);
                Check(f.ClipboardResult=="rgb(193, 66, 109)"&&f.PickedColor==null,"Shift Enter overrides decimal picker with RGB");
            }
            using(var f=Make("picker")){
                Key(f,Keys.Enter);
                Check(f.ClipboardResult==0xC1426D.ToString()&&f.PickedColor==null,"picker decimal output without dialog");
            }
            opt.CopyColor=1;opt.Lower=true;opt.HexPrefix="0x";opt.HexSuffix="u";opt.Bgr=true;
            using(var f=Make("picker")){
                Key(f,Keys.Enter);
                Check(f.ClipboardResult=="0x6d42c1u","picker lower-case BGR and literal wrappers");
            }
            Check(source.GetPixel(point.X,point.Y).ToArgb()==hot.ToArgb()&&source.GetPixel(0,0).ToArgb()==bg.ToArgb(),"all lens, keyboard and picker operations leave original pixels untouched");
        }finally{Snip.Instruments=before;}
    }
}
