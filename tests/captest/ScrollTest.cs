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
using System.Threading.Tasks;
namespace PrismSnap;
partial class Test
{
    sealed class ScrollTest : Form {
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int ReadStyle(IntPtr h,int kind);
        [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr h,out uint key,out byte a,out uint f);
        public int offset, messages;
        int jump=113;
        bool fixedEdges;
        public readonly Bitmap image;
        public Exception? error;
        protected override bool ShowWithoutActivation=>true;
        protected override CreateParams CreateParams { get { var p=base.CreateParams; p.ExStyle|=0x08000000|0x80; return p; } }
        sealed class Cover : Form
        {
            readonly bool through;
            internal Cover(Rectangle bounds,bool transparent,double opacity){
                through=transparent;FormBorderStyle=FormBorderStyle.None;
                StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;
                BackColor=Color.FromArgb(20,110,90);TopMost=true;Bounds=bounds;Opacity=opacity;
            }
            protected override bool ShowWithoutActivation=>true;
            protected override CreateParams CreateParams{
                get{var cp=base.CreateParams;cp.ExStyle|=0x08080080|(through?0x20:0);return cp;}
            }
        }
        async Task LayeredHit(Rectangle rect)
        {
            Point pt=new(rect.Left+rect.Width/2,rect.Top+rect.Height/2);
            var area=new Rectangle(pt.X-63,pt.Y-40,126,80);
            foreach(var (through,opacity,expected) in new[]{(true,.17,rect),(false,0d,rect),(false,.70,area)}){
                using var overlay=new Cover(area,through,opacity);
                overlay.Show(this);overlay.Refresh();await Task.Delay(175);
                try{
                    var list=Desktop.WindowStack();var match=Desktop.Hit(list,pt,true);
                    var valid=GetLayeredWindowAttributes(overlay.Handle,out _,out byte alpha,out uint flags);
                    bool skip=through||opacity==0;
                    bool style=(ReadStyle(overlay.Handle,-20)&0x80020)==(through?0x80020:0x80000);
                    Check(valid&&(flags&2)!=0&&Math.Abs(alpha-opacity*255)<=1&&style&&Desktop.WindowBounds(overlay.Handle)==area&&
                        list.Any(entry=>entry.h==overlay.Handle)!=skip&&match==expected,
                        $"layered fixture through {through}, alpha {alpha}, selected {match.Width} x {match.Height}");
                }finally{overlay.Close();}
            }
        }
        internal ScrollTest()
        {
            image = new Bitmap(414,615,PixelFormat.Format32bppRgb);
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.FromArgb(25,65,78));
            var rng = new Random(34);
            for(int i=0;i<20;i++)
            {
                graphics.FillRectangle(Brushes.MediumAquamarine,20,8+31*i,30+rng.Next(68),12);
                graphics.DrawString($"棱镜截图   ·   滚动测试    {i+1:00}",SystemFonts.DefaultFont!,Brushes.White,156,5+31*i);
            }
            StartPosition=FormStartPosition.Manual; FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false; TopMost=true; AutoScaleMode=AutoScaleMode.None;
            var s=Screen.PrimaryScreen!.WorkingArea;
            Location=new Point(s.Left+(s.Width-414)/2,s.Top+(s.Height-239)/2);
            ClientSize=new Size(414,239); DoubleBuffered=true;
        }
        protected override void WndProc(ref Message m)
        {
           if(m.Msg==0x020A) { int delta=((int)m.WParam)>>16; offset=Math.Min(image.Height-ClientSize.Height,offset-delta/120*jump); messages++; Invalidate(); return; }
           base.WndProc(ref m);
        }
        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.DrawImageUnscaled(image,0,-offset);
            if(fixedEdges){
                e.Graphics.FillRectangle(Brushes.DarkSlateBlue,0,0,ClientSize.Width,99);
                e.Graphics.FillRectangle(Brushes.DarkOrange,0,ClientSize.Height-15,ClientSize.Width,15);
            }
        }
        async Task TallHeader(Rectangle area,int[] expected)
        {
            fixedEdges=true;offset=0;jump=65;Refresh();await Task.Delay(200);
            var result=await LongShot.Run(area,false);
            Check(result?.PixelWidth==414&&result.PixelHeight==615,"automatic capture with asymmetric live header and footer");
            var target=expected.Select((v,i)=>i<99*414?Color.DarkSlateBlue.ToArgb():i>=(615-15)*414?Color.DarkOrange.ToArgb():v).ToArray();
            Check(Pixels(result!).Select(v=>v&0xffffff).SequenceEqual(target.Select(v=>v&0xffffff)),"live 99 px header and 15 px footer appear once");
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(result!));
            using(var file=System.IO.File.Create("scroll-live.png"))encoder.Save(file);
            offset=0;Refresh();await Task.Delay(180);
            var partial=LongShot.Run(area,false);
            var bar=Application.OpenForms.OfType<LongShot.ProgressBar>().Single();
            var progress=bar.Controls.OfType<Label>().Single();
            for(int n=0;n<125&&!partial.IsCompleted&&!progress.Text.Contains("304 px");n++)await Task.Delay(20);
            bar.ProgressKey(702);
            var stop=await partial.WaitAsync(TimeSpan.FromSeconds(4));
            Check(bar.IsDisposed&&stop?.PixelHeight==304&&stop.PixelWidth==414,"automatic Esc keeps the first two stitched frames");
            int[] shortTarget=target.Take(414*304).ToArray();
            Array.Fill(shortTarget,Color.DarkOrange.ToArgb(),414*(304-15),414*15);
            Check(Pixels(stop!).Select(v=>v&0xffffff).SequenceEqual(shortTarget.Select(v=>v&0xffffff)),"automatic Esc preserves the final fixed footer");
            offset=0;Refresh();await Task.Delay(180);
            var manual=LongShot.Run(area,true);
            var controls=Application.OpenForms.OfType<LongShot.ProgressBar>().Single();
            controls.ProgressKey(702);
            Check(await manual.WaitAsync(TimeSpan.FromSeconds(3))==null&&controls.IsDisposed,"manual Esc still cancels without output");
        }
        async Task Manual(Rectangle area,int[] expected)
        {
            Form ControlsForScroll()=>Application.OpenForms.Cast<Form>().Single(f=>f.GetType().DeclaringType==typeof(LongShot));
            int before=messages;
            offset=0;Refresh();await Task.Delay(200);
            Task<BitmapSource?> pending=LongShot.Run(area,true);
            var toolbar=ControlsForScroll();
            var progress=toolbar.Controls.OfType<Label>().Single();
            Check(progress.Text.Contains("缓慢")&&toolbar.Visible,"manual scroll opens its own progress toolbar");
            try{
                foreach(int next in new[]{71,158,262,327,376}){
                    offset=next;Refresh();
                    for(int i=0;i<75&&!pending.IsCompleted&&!progress.Text.Contains((ClientSize.Height+offset).ToString()+" px");i++)
                        await Task.Delay(40);
                    if(!progress.Text.Contains((ClientSize.Height+offset).ToString()+" px"))
                        throw new Exception("manual scroll step incomplete "+progress.Text);
                }
                Check(before==messages,"manual mode leaves wheel input to the user");
                Check(progress.Text.Contains("6 帧")&&progress.Text.Contains("615 px"),"6 uneven manual frames give 615 rows");
                toolbar.Controls.OfType<Button>().First().PerformClick();
                var output=await pending.WaitAsync(TimeSpan.FromSeconds(4));
                Check(output?.PixelWidth==414&&output.PixelHeight==615&&toolbar.IsDisposed,"manual finish returns full image and releases toolbar");
                Check(Pixels(output!).Select(v=>v&0xffffff).SequenceEqual(expected.Select(v=>v&0xffffff)),"manual longshot RGB pixel identity");
            }
            finally{
                if(!pending.IsCompleted&&!toolbar.IsDisposed){
                    toolbar.Controls.OfType<Button>().Last().PerformClick();await pending;
                }
            }
            offset=0;Refresh();await Task.Delay(140);
            var abandoned=LongShot.Run(area,true);var cancel=ControlsForScroll();
            cancel.Controls.OfType<Button>().Last().PerformClick();
            Check(await abandoned.WaitAsync(TimeSpan.FromSeconds(4))==null&&cancel.IsDisposed,"manual cancel discards the capture and releases toolbar");
        }
        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                await Task.Delay(550);
                var rect=RectangleToScreen(ClientRectangle);
                var p = new Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2);
                for(int retry=0;retry<8;retry++){
                    if(Desktop.WindowFromPoint(p)==Handle && Desktop.WindowFromPoint(rect.Location)==Handle && Desktop.WindowFromPoint(new Point(rect.Right-1,rect.Bottom-1))==Handle)break;
                    await Task.Delay(200);
                }
                if(Desktop.WindowFromPoint(p)!=Handle || Desktop.WindowFromPoint(rect.Location)!=Handle || Desktop.WindowFromPoint(new Point(rect.Right-1,rect.Bottom-1))!=Handle)
                    throw new Exception("test form obstructed");
                var stack=Desktop.WindowStack();
                if(Desktop.Hit(stack,p,true)!=rect){
                    foreach(var (handle,bounds) in stack.Where(e=>e.box.Contains(p)).Take(4)){
                        bool have=GetLayeredWindowAttributes(handle,out _,out byte opacity,out uint options);
                        Console.WriteLine($"Fixture {handle==Handle} frame {bounds.Size} style {ReadStyle(handle,-20):X8} layered {have} alpha {opacity} flags {options}");
                        if(handle==Handle)break;
                    }
                    Console.WriteLine($"Expected client {rect.Size}, measured {Desktop.WindowBounds(Handle).Size}");
                }
                Check(Desktop.Hit(stack,p,true)==rect,"window hit test on synthetic window");
                var expected=Pixels(image);
                using(var cap=Desktop.Read(rect,false))
                {
                    var got=Pixels(cap);
                    Check(got.Where((n,i)=>(n&0xffffff)!=(expected[i]&0xffffff)).Count()==0,"actual GDI capture of synthetic window");
                }
                var active=await Snip.Take("active",target:Handle); Check(active?.PixelWidth==414 && active?.PixelHeight==239 && Pixels(active!).Where((n,i)=>(n&0xffffff)!=(expected[i]&0xffffff)).Count()==0,"active window capture matches source"); var previous=await Snip.Take("last"); Check(previous?.PixelWidth==414 && Pixels(previous!).Where((n,i)=>(n&0xffffff)!=(expected[i]&0xffffff)).Count()==0,"repeat previous capture"); var result=await LongShot.Run(rect,false);
                Check(messages>=4 && offset==376,"wheel messages reached test form");
                Check(result?.PixelHeight==615 && result?.PixelWidth==414,"automatic longshot dimensions");
                Check(Pixels(result!).Where((n,i)=>(n&0xffffff)!=(expected[i]&0xffffff)).Count()==0,"automatic longshot pixel integrity");
                await Manual(rect,expected);
                await TallHeader(rect,expected);
                await LayeredHit(rect);
            }
            catch(Exception ex) { error=ex; }
            finally { Close(); }
        }
    }
    static void Actual()
    {
        using var scroll=new ScrollTest();
        Application.Run(scroll);
        if(scroll.error!=null) throw scroll.error;
    }
}


