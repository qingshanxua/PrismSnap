using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace PrismSnap;

/// <summary>Vertical alignment by consensus among moving pixels. Fixed browser chrome is excluded from the vote.</summary>
internal static class LongShot
{
    internal sealed class Frame
    {
        internal readonly int W, H;
        internal readonly int[] Pixels;
        internal Frame(int width, int height, int[] pixels) { W = width; H = height; Pixels = pixels; }
        public static Frame Read(Rectangle area)
        {
            using var image = Desktop.Read(area, false);
            var bits = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                int[] data = new int[area.Width * area.Height];
                Marshal.Copy(bits.Scan0, data, 0, data.Length);
                return new Frame(area.Width, area.Height, data);
            }
            finally { image.UnlockBits(bits); }
        }
    }

    private static int Delta(int a, int b)
    {
        if (a == b) return 0;
        return Math.Max(Math.Abs((a & 255) - (b & 255)),
            Math.Max(Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)), Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255))));
    }

    // 0 = unchanged, -1 = movement without a reliable vertical overlap.
    internal static int Offset(Frame before, Frame after, int prediction = 0)
    {
        int w = before.W, h = before.H;
        if(w!=after.W||h!=after.H||w<1||h<2)return -1;
        var a = before.Pixels; var b = after.Pixels;
        int dx = Math.Max(1, w / 106);
        int left = w / 25, right = w - Math.Max(4, w / 25);
        var changes = new List<(int y, int idx)>();
        int upper = h, lower = 0;
        void Collect(int contrast)
        {
            changes.Clear();upper=h;lower=0;
            for (int y = 0; y < h; y++)
            for (int x = left; x < right; x += dx)
            {
                int i = y * w + x;
                if (Delta(a[i], b[i]) < contrast) continue;
                changes.Add((y, i));
                upper = Math.Min(upper, y);
                lower = y;
            }
        }
        Collect(16);
        // A faint background or grey-on-grey document may have no high contrast pixels.
        // For those pages require a much closer match rather than relaxing both tests.
        bool faint=changes.Count<Math.Max(8,h/4);
        if(faint)Collect(3);
        int tolerance=faint?2:22,identity=faint?1:4;
        if (changes.Count < 5 || lower - upper < 3) return 0;
        int jump = Math.Max(1, changes.Count / 2000);
        double best = 0;
        int result = -1;
        int max = Math.Min(h - Math.Max(18, h / 7), lower - upper + 1);
        for (int d = 1; d <= max; d++)
        {
            int shift = d * w;
            int votes = 0, good = 0, exact = 0;
            for (int j = 0; j < changes.Count; j += jump)
            {
                (int y, int i) = changes[j];
                // Vote in both directions: a vanished letter cannot win just by matching white space.
                if (y + d <= lower)
                {
                    int error = Delta(b[i], a[i + shift]);
                    votes++;
                    if (error < tolerance) good++;
                    if (error < identity) exact++;
                }
                if (y - d >= upper)
                {
                    int error = Delta(a[i], b[i - shift]);
                    votes++;
                    if (error < tolerance) good++;
                    if (error < identity) exact++;
                }
            }
            if (votes < Math.Max(8, changes.Count / jump / 4) || good * 100 < 66 * votes) continue;
            double score = (good * .76 + exact * .24) / votes;
            score -= .075 * d / h;
            if (prediction != 0) score -= .04 * Math.Min(1, (double)Math.Abs(d - prediction) / Math.Max(1, prediction));
            if (score > best) { best = score; result = d; }
        }
        return result;
    }

    // Choose a seam in moving content shared by the two frames. Fixed headers or
    // bottom panels need not be symmetric, including when scrolling changes speed.
    static int JoinRow(Frame a,Frame b,int d,int last)
    {
        int w=a.W,h=a.H,dx=Math.Max(1,w/151);
        if(b.W!=w||b.H!=h||d<=0||d>=h||last<0||last>=h)throw new ArgumentOutOfRangeException(nameof(d));
        int start=h,end=0,x0=w/25,x1=w-Math.Max(4,w/25);
        for(int y=0;y<h;y++){
            int changed=0;
            for(int x=x0;x<x1;x+=dx){
                int i=y*w+x;
                if(Delta(a.Pixels[i],b.Pixels[i])>=3&&++changed>=2){
                    start=Math.Min(start,y);end=y+1;break;
                }
            }
        }
        int first=Math.Max(0,last-d),limit=h-d;
        if(end-start>d+3&&end-d>first){first=Math.Max(first,start);limit=end-d;}
        int mid=(first+limit)/2,join=mid;
        double best=double.MaxValue;
        // Compare a band, not just one row of repeated whitespace.
        for(int y=first;y<limit;y++){
            int cost=0;
            for(int j=Math.Max(first,y-2);j<Math.Min(limit,y+3);j++)
            for(int x=x0;x<x1;x+=dx){
                int i=j*w+x;
                cost+=Math.Min(24,Delta(a.Pixels[i+d*w],b.Pixels[i]));
            }
            double penalty=cost/(double)(Math.Min(limit,y+3)-Math.Max(first,y-2))+
                3.0*Math.Abs(y-mid)/Math.Max(1,limit-first);
            if(penalty<best){best=penalty;join=y;}
        }
        return join;
    }
    /// <summary>Keep only settled rows and one viewport.</summary>
    internal sealed class Stitch
    {
        internal Frame Previous;
        internal int Height;
        private int cut;
        private readonly List<int[]> pieces = new();
        internal Stitch(Frame first) { Previous = first; Height = first.H; }
        internal void Add(Frame current, int displacement)
        {
            int newCut = JoinRow(Previous,current,displacement,cut);
            int end = newCut + displacement;
            if(end>cut)pieces.Add(Previous.Pixels[(cut * current.W)..(end * current.W)]);
            cut = newCut;
            Previous = current;
            Height += displacement;
        }
        internal BitmapSource Finish()
        {
            int w = Previous.W;
            var output = new WriteableBitmap(w, Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null);
            int top = 0;
            foreach (var slice in pieces)
            {
                int rows = slice.Length / w;
                output.WritePixels(new System.Windows.Int32Rect(0, top, w, rows), slice, w * 4, 0);
                top += rows;
            }
            output.WritePixels(new System.Windows.Int32Rect(0, top, w, Previous.H - cut), Previous.Pixels, w * 4, cut * w);
            output.Freeze();
            return output;
        }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(IntPtr h, uint message, IntPtr param, IntPtr data);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, int delta, UIntPtr extra);

    internal sealed class ProgressBar : Form
    {
        private readonly Label label = new();
        private readonly Rectangle target;
        private readonly bool manual;
        private bool hotFinish, hotAbort;
        internal bool Finish, Abort, HideForCapture;
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; }
        }
        internal ProgressBar(Rectangle area, bool manual)
        {
            this.manual = manual;
            target = area;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(21, 33, 46);
            Location = area.Location;
            label.ForeColor = Color.White; label.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(label);
            foreach (bool done in new[] { true, false })
            {
                var b = new Button
                {
                    FlatStyle = FlatStyle.Flat,
                    ForeColor = done ? BackColor : Color.White,
                    BackColor = done ? Color.FromArgb(82, 237, 196) : Color.FromArgb(51, 69, 83),
                    TabStop = false
                };
                b.FlatAppearance.BorderSize = 0;
                b.Click += (_, _) => { if (done) Finish = true; else Abort = true; };
                Controls.Add(b);
            }
        }
        // Load runs before the first visible frame. Shown is queued and would briefly cover the scroll target.
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            int S(int x) => x * DeviceDpi / 96;
            ClientSize = new Size(S(492), S(60));
            Font = new Font("Microsoft YaHei UI", S(13), FontStyle.Regular, GraphicsUnit.Pixel);
            var screen = Screen.FromRectangle(target).WorkingArea;
            int y = target.Top - Height - S(8);
            if (y < screen.Top) y = target.Bottom + S(8);
            if (y + Height > screen.Bottom) y = screen.Top + S(12);
            Location = new Point(screen.Left + (screen.Width - Width) / 2, y);
            label.Bounds = new Rectangle(S(15), 0, S(260), Height);
            hotFinish = RegisterHotKey(Handle, 701, 0x4000, (uint)Keys.F8);
            hotAbort = RegisterHotKey(Handle, 702, 0x4000, (uint)Keys.Escape);
            Controls[1].Text = Snip.Caption("完成")+(!manual&&hotAbort?"  Esc":hotFinish?"  F8":"");
            Controls[1].Bounds = new Rectangle(S(277), S(12), S(96), S(36));
            Controls[2].Text = Snip.Caption("取消")+(manual&&hotAbort?"  Esc":"");
            Controls[2].Bounds = new Rectangle(S(382), S(12), S(96), S(36));
            HideForCapture = target.IntersectsWith(Bounds) && (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || !Desktop.SetWindowDisplayAffinity(Handle, 0x11));
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (hotFinish) UnregisterHotKey(Handle, 701);
            if (hotAbort) UnregisterHotKey(Handle, 702);
            base.OnHandleDestroyed(e);
        }
        internal void ProgressKey(int id)
        {
            if (id==701||id==702&&!manual) Finish=true;
            if (id==702&&manual) Abort=true;
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x312)ProgressKey((int)m.WParam);
            base.WndProc(ref m);
        }
        internal void SetCount(int count, int height) =>
            label.Text = Snip.Caption(manual ? "请缓慢向下滚动" : "正在滚动截图") + $"    {count} {Snip.Caption("帧")} · {height:N0} px";
    }

    public static async Task<BitmapSource?> Run(Rectangle rect, bool manual)
    {
        if (rect.Height < 100 || rect.Width < 48)
            throw new InvalidOperationException("滚动选区过小。请框选至少 48 × 100 像素的内容区域，并尽量避开固定工具栏。");
        var center = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var child = Desktop.WindowFromPoint(center);
        var root = Desktop.GetAncestor(child, 2);
        if (root == IntPtr.Zero) throw new InvalidOperationException("找不到滚动窗口，请把滚动内容放在屏幕前方。");
        var first = Frame.Read(rect);
        var stitch = new Stitch(first);
        int count = 1, idle = 0, failing = 0, step = 1, prediction = 0;
        bool physical = false;
        string? notice = null;
        using var bar = new ProgressBar(rect, manual);
        bar.SetCount(count, stitch.Height);
        bar.Show();
        var oldPointer = Cursor.Position;
        try
        {
            while (!bar.Abort && !bar.Finish)
            {
                if (count >= 240 || (long)(stitch.Height + rect.Height) * rect.Width > 58_000_000 || stitch.Height + rect.Height >= 65_530)
                {
                    notice = "已达到单张长图的尺寸上限，已保留当前拼接结果。"; break;
                }
                if (!Desktop.IsWindowVisible(root) || Desktop.GetAncestor(Desktop.WindowFromPoint(center), 2) != root)
                {
                    notice = "目标窗口被遮挡，已停止滚动。"; break;
                }
                if (!manual && failing == 0)
                {
                    // Prefer a wheel message scoped to the selected child, without moving the user's pointer.
                    if (!physical)
                    {
                        int coords = (center.X & 65535) | (center.Y << 16);
                        if (!PostMessage(child, 0x20A, new IntPtr((-120 * step) << 16), new IntPtr(coords)))
                        { notice = "目标窗口未接受滚轮请求，请按 Ctrl 进行手动滚动截图。"; break; }
                    }
                    else
                    {
                        if (Control.ModifierKeys != Keys.None) { await Task.Delay(100); continue; }
                        if (Cursor.Position != center) { notice = "鼠标位置发生变化，已停止自动滚动。"; break; }
                        mouse_event(0x0800, 0, 0, -120 * step, UIntPtr.Zero);
                    }
                }
                await Task.Delay(manual ? 170 : Snip.ScrollDelay);
                if (bar.Abort || bar.Finish) break;
                if (bar.HideForCapture) { bar.Hide(); await Task.Delay(48); }
                if (Desktop.GetAncestor(Desktop.WindowFromPoint(center), 2) != root)
                { notice = "目标窗口被遮挡，已停止滚动。"; break; }
                var frame = Frame.Read(rect);
                if (bar.HideForCapture) bar.Show();
                int offset = await Task.Run(() => Offset(stitch.Previous, frame, prediction));
                if (offset < 0)
                {
                    if (++failing < 3) continue;
                    notice = "相邻画面重叠不足，已停止拼接。请框选主要内容区，避开动画和固定栏，或按 Ctrl 手动慢滚。";
                    break;
                }
                failing = 0;
                if (offset == 0)
                {
                    idle++;
                    if (manual && idle < 240 || !manual && idle < 2) continue;
                    if (!manual && count == 1 && !physical && Control.ModifierKeys == Keys.None)
                    {
                        physical = true; idle = 0; Cursor.Position = center;
                        await Task.Delay(100); continue;
                    }
                    break;
                }
                stitch.Add(frame, offset);
                if (count == 1 && !manual) step = Math.Clamp(rect.Height / (3 * offset), 1, 3);
                prediction = count == 1 ? offset * step : offset;
                count++; idle = 0;
                bar.SetCount(count, stitch.Height);
            }
        }
        finally
        {
            bar.Close();
            if (physical && Cursor.Position == center) Cursor.Position = oldPointer;
        }
        if (bar.Abort) return null;
        if (count == 1&&!bar.Finish)
            throw new InvalidOperationException(notice ?? "没有检测到向下滚动。请先回到页面顶部，再拖选可滚动的内容。按住 Ctrl 松开鼠标可使用手动滚动。");
        if (notice != null) MessageBox.Show(Snip.Caption(notice), Snip.Caption("滚动截图"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        return stitch.Finish();
    }
}
