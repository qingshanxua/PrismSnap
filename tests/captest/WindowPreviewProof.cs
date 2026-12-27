using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace PrismSnap;
partial class Test
{
    static void WindowPreviews()
    {
        var desk=new Rectangle(-110,42,640,420);
        var outer=new Rectangle(-100,51,600,398);
        Rectangle[] candidates={new(-87,85,163,96),new(78,140,187,133),new(315,204,156,134)};
        Rectangle Hit(Point p,bool parent)=>parent?outer:p.X<78?candidates[0]:p.X<315?candidates[1]:candidates[2];
        using var image=new Bitmap(desk.Width,desk.Height,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(image)){
            g.Clear(Color.CadetBlue);
            g.FillRectangle(Brushes.OrangeRed,75,54,490,205);
            g.FillEllipse(Brushes.Purple,35,50,575,295);
        }
        void Down(CaptureOverlay v,Keys key)=>Call(v,"OnKeyDown",new KeyEventArgs(key));
        void Up(CaptureOverlay v,Keys key)=>Call(v,"OnKeyUp",new KeyEventArgs(key));
        void Mouse(CaptureOverlay v,int x,int y,string fn="OnMouseMove",MouseButtons b=MouseButtons.Left)=>Call(v,fn,new MouseEventArgs(b,1,x,y,0));
        int[] src=Pixels(image);
        CaptureOverlay Make(string mode){
            var form=new CaptureOverlay(mode,image,desk,Size.Empty,Hit);
            Put(form,"normal",new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel));
            Put(form,"strong",new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel));
            return form;
        }
        int[] Draw(CaptureOverlay f){
            using var target=new Bitmap(640,420,PixelFormat.Format32bppRgb);
            using(var g=Graphics.FromImage(target)){
                using var e=new PaintEventArgs(g,new Rectangle(0,0,640,420));
                Call(f,"OnPaint",e);
            }
            return Pixels(target);
        }
        bool Matches(CaptureOverlay f,params Rectangle[] holes){
            var got=Draw(f);
            for(int i=0;i<got.Length;i++){
                Point p=new Point(i%640+desk.X,i/640+desk.Y);
                int color=holes.Any(r=>r.Contains(p))?src[i]:0x11202c;
                if((got[i]&0xffffff)!=(color&0xffffff))return false;
            }
            return true;
        }
        using(var v=Make("window")){
            Mouse(v,47,92);var withGuides=Draw(v);Down(v,Keys.ShiftKey);
            Check(Matches(v,candidates[0]),"Shift reveals unmodified child region, 268800 positions");
            Up(v,Keys.ShiftKey);
            Check(Draw(v).SequenceEqual(withGuides),"releasing Shift restores overlay pixels");
            Down(v,Keys.Tab);Down(v,Keys.Tab);Up(v,Keys.Tab);Down(v,Keys.ShiftKey);
            Check(Matches(v,outer),"Tab and repeat preserve entire window until released");
            Up(v,Keys.ShiftKey);Down(v,Keys.Tab);Up(v,Keys.Tab);Down(v,Keys.Enter);
            Check(v.Result?.Area==candidates[0],"second Tab restores child on capture");
        }
        using(var v=Make("multi")){
            Mouse(v,47,92,"OnMouseDown");Mouse(v,270,152,"OnMouseDown");Mouse(v,496,185);
            Down(v,Keys.LShiftKey);
            Check(Matches(v,candidates[0],candidates[1]),"multiple selection preview excludes unselected hover and overlays");
            Up(v,Keys.LShiftKey);Down(v,Keys.Enter);
            Check(v.Result?.Islands?.SequenceEqual(candidates.Take(2))==true,"preview keeps confirmed selection and ordering");
        }
        using(var v=Make("window")){
            Mouse(v,47,92);Down(v,Keys.Tab);Up(v,Keys.Tab);Down(v,Keys.Enter);
            Check(v.Result?.Area==outer,"parent selection confirmed by Enter");
        }
        using(var v=Make("window")){
            Mouse(v,102,79);Down(v,Keys.RShiftKey);Down(v,Keys.Escape);
            Check(v.IsDisposed&&v.Result==null,"Escape cancels while showing clean preview");
        }
        foreach(var mode in new[]{"rect","free","window","multi","scroll","pin"}){
            using var v=Make(mode);Mouse(v,144,112,"OnMouseDown",MouseButtons.Right);
            Check(v.IsDisposed&&v.Result==null,"right click cancels "+mode);
        }
    }
}
