using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace PrismSnap;

/// <summary>One frozen desktop, including negative coordinates. Geometry is in device pixels.</summary>
internal sealed partial class CaptureOverlay : Form
{
    private readonly string mode;
    private readonly Bitmap initial;
    private readonly Rectangle desktop;
    private readonly List<(IntPtr h, Rectangle box)> windows;
    private readonly Func<Point,bool,Rectangle>? windowHit;
    private readonly List<Point> stroke = new();
    private readonly List<Rectangle> pieces = new();
    private readonly Timer update = new() { Interval = 100 };
    private Point mouse, origin, arm;
    private bool dragging, adjusted, hasLine, twoArms, pinnedFocus, vertical, live;
    private Rectangle area;
    private Size fixedSize;
    private int zoom, units;
    private float radius;
    private static double diagonal;
    private Font? normal, strong;
    private readonly Color mint = Color.FromArgb(82, 237, 196);
    private readonly Color ink = Color.FromArgb(21, 33, 46);
    private bool IsMeasure => mode is "ruler" or "angle" or "crosshair";
    private bool IsUtility => IsMeasure || mode is "picker" or "magnifier" or "focus";
    private float Dpi => Math.Max(1, DeviceDpi / 96f);
    private int S(float v) => (int)Math.Round(v * Dpi);
    private Point Absolute(Point p) => new(p.X + desktop.X, p.Y + desktop.Y);
    private Rectangle Absolute(Rectangle r) => new(Absolute(r.Location), r.Size);
    private Point Relative(Point p) => new(p.X - desktop.X, p.Y - desktop.Y);
    private Rectangle Relative(Rectangle r) => new(Relative(r.Location), r.Size);
    private Rectangle ScreenHere
    {
        get
        {
            var screen = Rectangle.Intersect(desktop, Screen.FromPoint(Absolute(mouse)).Bounds);
            return Relative(screen.Width > 0 && screen.Height > 0 ? screen : desktop);
        }
    }
    internal Snip.Selection? Result;
    internal string? ClipboardResult;
    private static int Clamp(int x, int a, int b) => Math.Clamp(x, a, Math.Max(a, b));
    private static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    internal CaptureOverlay(string mode, Bitmap image, Rectangle desktop, Size size,Func<Point,bool,Rectangle>? windowHit=null)
    {
        this.mode = mode;
        initial = image;
        this.desktop = desktop;
        fixedSize = new Size(Clamp(size.Width, 1, desktop.Width), Clamp(size.Height, 1, desktop.Height));
        zoom = mode == "magnifier" ? 3 : 10;
        SetupTools();
        if(IsUtility){try{mint=ColorTranslator.FromHtml(Settings.LineColor);}catch{}}
        this.windowHit=windowHit;
        windows = windowHit==null&&mode is "window" or "pin" or "multi" or "scroll" ? Desktop.WindowStack() : new();
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = ink;
        Cursor = mode is "window" or "multi" ? Cursors.Hand : Cursors.Cross;
        Bounds = desktop;
        Text = "PrismSnap";
        mouse = Relative(Cursor.Position);
        update.Tick += (_, _) => { if (live&&!toolPaused) RefreshScreen(); };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Desktop.SetWindowPos(Handle, new IntPtr(-1), desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x40);
        radius = S(135);
        normal = new Font("Microsoft YaHei UI", S(13), FontStyle.Regular, GraphicsUnit.Pixel);
        strong = new Font("Microsoft YaHei UI", S(14), FontStyle.Bold, GraphicsUnit.Pixel);
        if (IsUtility && mode != "picker" && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            live = Desktop.SetWindowDisplayAffinity(Handle, 0x11);
            if (live) update.Start();
        }
        Activate();
        RefreshArea();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            update.Dispose();
            normal?.Dispose();
            strong?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void RefreshArea()
    {
        if (mode == "fixed")
            area = new Rectangle(Clamp(mouse.X - fixedSize.Width / 2, 0, desktop.Width - fixedSize.Width),
                Clamp(mouse.Y - fixedSize.Height / 2, 0, desktop.Height - fixedSize.Height), fixedSize.Width, fixedSize.Height);
        else if (mode is "window" or "multi" || mode=="pin"&&CtrlHeld&&!dragging&&!cornerMode|| (mode == "scroll" && !dragging && !adjusted))
            area = Relative(Rectangle.Intersect(desktop,windowHit?.Invoke(Absolute(mouse),IncludeParent)??Desktop.Hit(windows, Absolute(mouse),IncludeParent)));
        else if ((dragging||cornerMode) && mode is "rect" or "pin" or "scroll" or "focus")
        {
            var end = mouse;
            if (IsBox && (ModifierKeys & Keys.Shift) != 0)
            {
                var side = Math.Min(Math.Abs(mouse.X - origin.X), Math.Abs(mouse.Y - origin.Y));
                end = new Point(origin.X + Math.Sign(mouse.X - origin.X) * side, origin.Y + Math.Sign(mouse.Y - origin.Y) * side);
            }
            area = Box(origin, end);
        }
        Invalidate();
    }

    private static Rectangle Box(Point a, Point b) => Rectangle.FromLTRB(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);

    private void Track(Point p)
    {
        mouse = new Point(Clamp(p.X, 0, desktop.Width - 1), Clamp(p.Y, 0, desktop.Height - 1));
        if (mode == "free" && dragging && (stroke.Count == 0 || stroke[^1] != mouse)) stroke.Add(mouse);
        TrackMeasurement();
        RefreshArea();
    }

    private Point tip;
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(!toolPaused)Track(e.Location);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if(e.Button==MouseButtons.Middle){Close();return;}
        if(e.Button==MouseButtons.Right){if(mode=="fixed"&&FixedDialog())return;Close();return;}
        if (e.Button != MouseButtons.Left) return;
        if(toolPaused){toolPaused=false;Track(e.Location);return;}
        Track(e.Location);
        if(PathDown(e))return;
        switch (mode)
        {
            case "picker": ChooseColor((ModifierKeys & Keys.Shift) != 0); return;
            case "magnifier": if(waitingForLens){waitingForLens=false;Invalidate();}else SwitchLive();return;
            case "fixed":
            case "window": Confirm(); return;
            case "multi":
                if (!pieces.Remove(area)) pieces.Add(area);
                Invalidate(); return;
            case "focus": pinnedFocus = false; break;
            case "crosshair":
            case "ruler":
            case "angle": BeginMeasurement(); return;
        }
        dragging = true;
        adjusted = false;
        origin = mouse;
        stroke.Clear();
        if (mode == "free") stroke.Add(mouse);
        RefreshArea();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging || e.Button != MouseButtons.Left) return;
        Track(e.Location);
        dragging = false;
        if (IsMeasure)
        {
            EndMeasurement(); return;
        }
        if (mode == "focus") { pinnedFocus = area.Width > 5 && area.Height > 5; Invalidate(); return; }
        if (mode == "scroll" && Distance(origin, mouse) < 5) RefreshArea();
        if(PathUp())return;
        Confirm();
    }

    internal Color? SampledColor;
    private void ChooseColor(bool rgb)
    {
        var c = initial.GetPixel(mouse.X, mouse.Y);
        SampledColor=c;
        if(!rgb&&Settings.CopyColor==0)PickedColor=c;
        ClipboardResult = Settings.FormatColor(c,rgb?2:Settings.CopyColor);
        Close();
    }

    private void Confirm()
    {
        Point[]? shape = null;
        Rectangle[]? islands = null;
        if (mode == "free")
        {
            if (stroke.Count < 3) return;
            shape = stroke.Select(p => Absolute(p)).ToArray();
            area = Rectangle.FromLTRB(stroke.Min(p => p.X), stroke.Min(p => p.Y), stroke.Max(p => p.X) + 1, stroke.Max(p => p.Y) + 1);
        }
        if (mode=="multi"||mode=="window"&&pieces.Count>0)
        {
            if (pieces.Count == 0) pieces.Add(area);
            islands = pieces.Select(r => Absolute(r)).ToArray();
            area = pieces.Aggregate(Rectangle.Union);
        }
        if(!Snip.AcceptSize(area.Width,area.Height)){System.Media.SystemSounds.Beep.Play();return;}
        Result = new Snip.Selection(Absolute(area), shape, islands, mode=="scroll" && (manualScroll||CtrlHeld));
        Close();
    }

    private void SwitchLive()
    {
        if (!update.Enabled) return;
        live = !live;
        RefreshScreen();
    }

    private void RefreshScreen()
    {
        try
        {
            using var g = Graphics.FromImage(initial);
            ScreenFrame.Draw(ScreenLayout.Current(),g,desktop);
        }
        catch (System.ComponentModel.Win32Exception) { live = false; update.Stop(); }
        Invalidate();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if(e.KeyCode==Keys.Tab)parentKeyHeld=false;
        if(e.KeyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey){ctrlDown=false;TrackMeasurement();if(mode=="pin"&&!cornerMode&&!dragging)area=Rectangle.Empty;RefreshArea();}
        if(e.KeyCode is Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey){previewWindow=false;RefreshArea();}
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { Close(); return; }
        if(MeasureKey(e)||PathKeys(e)||ToolKey(e))return;
        if (e.KeyCode == Keys.Enter)
        {
            if (mode == "picker") ChooseColor(e.Shift);
            else if (IsUtility) Close();
            else Confirm();
            return;
        }
        if (e.Control && e.KeyCode == Keys.Z || e.KeyCode == Keys.Back)
        {
            if (pieces.Count != 0) pieces.RemoveAt(pieces.Count - 1);
            else { stroke.Clear(); dragging = adjusted = hasLine = twoArms = pinnedFocus = false; area = Rectangle.Empty; }
            RefreshArea(); return;
        }
        if (e.Control && e.KeyCode == Keys.C && IsMeasure)
        {
            ClipboardResult = hasLine ? MeasureText() : PositionText();
            Close(); return;
        }
        if (IsUtility && e.KeyCode == Keys.Space) { SwitchLive(); return; }
        if (mode == "ruler" && e.KeyCode == Keys.Tab) vertical = !vertical;
        if (mode == "ruler" && e.KeyCode == Keys.U) Settings.RulerUnit=units = (units + 1) % 3;
        if (mode == "ruler" && e.KeyCode == Keys.D) Calibrate();
        if (e.KeyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right)
        {
            int step = e.Control ? 10 : mode=="magnifier"&&!Settings.LensArrowNudge?5:1;
            int x = e.KeyCode == Keys.Left ? -step : e.KeyCode == Keys.Right ? step : 0;
            int y = e.KeyCode == Keys.Up ? -step : e.KeyCode == Keys.Down ? step : 0;
            if (adjusted)
            {
                if (e.Shift) area.Size = new Size(Clamp(area.Width + x, 1, desktop.Width - area.X), Clamp(area.Height + y, 1, desktop.Height - area.Y));
                else area.Location = new Point(Clamp(area.X + x, 0, desktop.Width - area.Width), Clamp(area.Y + y, 0, desktop.Height - area.Height));
            }
            else ToCursor(new Point(mouse.X+x,mouse.Y+y));
        }
        RefreshArea();
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Tab || base.IsInputKey(keyData);

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var n = Math.Sign(e.Delta);
        if(mode is "magnifier" or "crosshair"){mag=Math.Clamp(mag+n*.5f,1.5f,24);RefreshArea();return;}
        if (mode == "focus") { radius = Math.Clamp(radius + S(18) * n, S(36), S(700)); pinnedFocus = false; }
        else if (mode == "fixed")
            fixedSize = new Size(Clamp(fixedSize.Width + 10 * n, 1, desktop.Width), Clamp(fixedSize.Height + 10 * n, 1, desktop.Height));
        else zoom = Clamp(zoom + n,4,24);
        RefreshArea();
    }

    private void Calibrate()
    {
        using var box = new Form
        {
            Text = Snip.Caption("标尺校准"),
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(S(320), S(135)),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            TopMost = true,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            Font = normal!
        };
        var value = new NumericUpDown { Minimum = 0, Maximum = 200, DecimalPlaces = 1, Increment = 0.1m, Value = (decimal)diagonal, Bounds = new Rectangle(S(18), S(52), S(145), S(28)) };
        var ok = new Button { Text = Snip.Caption("应用"), DialogResult = DialogResult.OK, Bounds = new Rectangle(S(200), S(48), S(96), S(34)) };
        box.Controls.Add(new Label { Text = Snip.Caption("屏幕对角线长度（英寸），0 使用系统 DPI"), AutoSize = true, Location = new Point(S(16), S(16)) });
        box.Controls.AddRange(new Control[] { value, ok }); box.AcceptButton = ok;
        if (box.ShowDialog(this) == DialogResult.OK) diagonal = (double)value.Value;
    }

    private string PositionText() => $"X  {Absolute(mouse).X}    Y  {Absolute(mouse).Y}";
    private string MeasureText()
    {
        var len = Distance(arm, origin);
        var screen = ScreenHere;
        var dpi = diagonal == 0 ? (Settings.RulerPpi>0?Settings.RulerPpi:DeviceDpi) : Math.Sqrt(Math.Pow(screen.Width, 2) + Math.Pow(screen.Height, 2)) / diagonal;
        if(rectangularMeasure&&mode=="ruler")return RectangleSize(dpi);
        var text = units switch { 1 => $"{len / dpi * 2.54:F2} cm", 2 => $"{len / dpi:F2} in", _ => $"{len:0.##} px" };
        if (mode == "crosshair") return $"ΔX  {arm.X - origin.X}    ΔY  {arm.Y - origin.Y}     {text}";
        double a = Bearing(arm);
        if (twoArms) a = (Bearing(tip) - a + 540) % 360 - 180;
        return $"{text}     {Math.Abs(a):0.0}°";
    }
    private double Bearing(Point p) => Math.Atan2(p.Y - origin.Y, p.X - origin.X) * 180 / Math.PI;

    private (string, string) Hint() => mode switch
    {
        "rect" or "pin" when adjusted => ("微调选区", "方向键 移动    Shift + 方向键 调尺寸    Enter 截取"),
        "rect" or "pin" when cornerMode=>("已选第一个角","单击或按空格确认    Tab 切换对角"),
        "rect" => ("矩形截图", "拖动或点两个角    Shift 正方形    Ctrl 松开微调"),
        "pin" => ("截图贴屏","拖动选取    Ctrl 选窗口    Ctrl+V 从剪贴板贴图"),
        "free" => ("自由截图", "拖动或点击描点    空格加点    双击或回车闭合"),
        "fixed" => ($"固定区域   {fixedSize.Width} × {fixedSize.Height}", "右键或 Ctrl 预设尺寸    Shift+方向键 调整"),
        "window" => ("窗口与控件", "Ctrl 多选    Shift 预览    Tab 切换整窗    Enter 确认"),
        "multi" => ($"多窗口   {pieces.Count}", "单击添加或移除    Shift 预览    Tab 切换整窗    Enter 合并"),
        "scroll" when scrollReady=>("已选择滚动区域","点击区域内自动滚动    空格或 Ctrl+点击 手动滚动"),
        "scroll" => ("滚动长截图", "拖选内容区域或单击窗口    Ctrl 松开自定义滚动"),
        "picker" => ("屏幕取色", "单击取色    Shift + 单击复制 RGB    空格 / ± 缩放"),
        "magnifier" => ($"放大镜   {mag:0.#}×", "滚轮 倍率    Tab 外形    N 底片    S 平滑"),
        "crosshair" => ("十字线"+(Settings.ScopeLens?$"   {mag:0.#}×":""), "X 换线    L 放大镜    I 细线    Ctrl+C 复制读数"),
        "focus" => ("屏幕聚焦", "Tab 阅读模式    滚轮 调范围    + / − 明暗    拖动固定矩形"),
        "ruler" when rectangularMeasure => ("矩形面积", "拖动或点两个对角    R 直线    U 单位    Ctrl+C 复制"),
        "ruler" => ("屏幕标尺", "拖动或点两次    Ctrl 对齐    R 矩形    U 单位    M 放大镜"),
        _ => ("量角器", "依次点中心和两端    或拖出第一条边    Ctrl+C 复制")
    };

    internal (string Title,string Help) BannerText()
    {
        var (name,description)=Hint();
        string title=Snip.Caption(name),hint=Snip.Caption(description);
        if(toolPaused)return (title+" · "+Snip.Caption("暂停"),Snip.Caption("点击或按 P 继续    Esc 退出"));
        if(waitingForLens)return (title,Snip.Caption("点击选择放大起点    Esc 退出"));
        if(update.Enabled)hint+="    "+Snip.Caption(live?"空格 冻结":"空格 实时");
        return (title,hint+"    "+Snip.Caption("Esc 退出"));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (normal == null) return;
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.DrawImageUnscaled(initial, 0, 0);
        if(WindowMode&&previewWindow){
            // Use exactly the confirmed islands. Exclude the hovered candidate and every overlay.
            var state=g.Save();
            if(pieces.Count==0&&area.Width>0&&area.Height>0)g.ExcludeClip(area);
            foreach(var piece in pieces)g.ExcludeClip(piece);
            using var back=new SolidBrush(Color.FromArgb(17,32,44));
            g.FillRectangle(back,ClientRectangle);g.Restore(state);return;
        }
        using var line = new Pen(mint, Snip.ThinLines?1:Math.Max(1, Dpi * 1.5f));
        if (!IsUtility || mode == "focus")
        {
            using var selected = new GraphicsPath(FillMode.Winding);
            if (mode == "focus" && !dragging && !pinnedFocus)
                FocusPath(selected);
            else if (mode == "free" && stroke.Count > 2) selected.AddPolygon(stroke.ToArray());
            else if (area.Width > 0) selected.AddRectangle(area);
            foreach (var r in pieces) selected.AddRectangle(r);
            var state = g.Save();
            if (selected.PointCount > 0) g.SetClip(selected, CombineMode.Exclude);
            using var mask = new SolidBrush(Color.FromArgb(mode == "focus" ? (int)(shade*2.55) : 104, 8, 19, 30));
            g.FillRectangle(mask, ClientRectangle);
            g.Restore(state);
            if (selected.PointCount > 0)
            {
                g.SmoothingMode = mode is "focus" or "free" ? SmoothingMode.AntiAlias : SmoothingMode.None;
                using var outline = new Pen(ink, S(3));
                if(!Snip.ThinLines)g.DrawPath(outline, selected);
                g.DrawPath(line, selected);
            }
            if (mode != "focus" && area.Width > 0)
            {
                LabelAt(g, $"{area.Width} × {area.Height} px", area.Left, area.Top - S(40), true);
                if (adjusted || dragging || cornerMode)
                    foreach (int x in new[] { area.Left, area.Right })
                        foreach (int y in new[] { area.Top, area.Bottom })
                            g.FillRectangle(Brushes.White, x - S(3), y - S(3), S(6), S(6));
            }
        }
        DrawPathGuide(g,line);
        if (IsMeasure){
            DrawMeasure(g);
            if(mode=="crosshair" ? Settings.ScopeLens : Settings.LensOnMeasure)DrawLens(g);
            LabelAt(g, hasLine || dragging ? MeasureText() : PositionText(), mouse.X + S(22), mouse.Y - S(54), true);
        }
        if ((mode is "picker" or "magnifier" || Snip.Loupe && mode is "rect" or "pin" or "free" or "fixed") && !adjusted) DrawLens(g);
        var (title, hint) = BannerText();
        var view = ScreenHere;
        var yHint = mouse.Y < view.Top + S(110) ? view.Bottom - S(68) : view.Top + S(24);
        if(!skipHints&&(!IsUtility||Settings.ShowHints))Banner(g,title,hint,view,yHint);
    }

    private void DrawLens(Graphics g)
    {
        if(mode is "magnifier" or "crosshair"){if(!waitingForLens)DrawGlass(g);return;}
        var view = ScreenHere;
        bool color = mode == "picker";
        int cell = S(zoom), steps = 6;
        int size = cell * (steps * 2 + 1);
        int w = Math.Max(size + S(12), S(166)), h = size + S(color ? 68 : 39);
        int x = mouse.X + S(26), y = mouse.Y + S(24);
        if (x + w > view.Right - S(8)) x = mouse.X - w - S(26);
        if (y + h > view.Bottom - S(8)) y = mouse.Y - h - S(24);
        x = Clamp(x, view.Left, view.Right - w); y = Clamp(y, view.Top, view.Bottom - h);
        Rounded(g, new Rectangle(x, y, w, h), ink, S(11));
        var rect = new Rectangle(x + (w - size) / 2, y + S(6), size, size);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(initial, rect, mouse.X - steps, mouse.Y - steps, steps * 2 + 1, steps * 2 + 1, GraphicsUnit.Pixel);
        g.Restore(state);
        int l = rect.X + steps * cell, t = rect.Y + steps * cell;
        using var cross = new Pen(mint, Math.Max(1, Dpi));
        g.DrawRectangle(Pens.Black, l - 1, t - 1, cell + 2, cell + 2);
        g.DrawRectangle(cross, l, t, cell, cell);
        if (color)
        {
            var c = initial.GetPixel(mouse.X, mouse.Y);
            using var b = new SolidBrush(c);
            g.FillRectangle(b, x + S(12), rect.Bottom + S(10), S(18), S(18));
            g.DrawString($"#{c.R:X2}{c.G:X2}{c.B:X2}", strong!, Brushes.White, x + S(36), rect.Bottom + S(9));
            g.DrawString($"RGB   {c.R}, {c.G}, {c.B}", normal!, Brushes.White, x + S(10), rect.Bottom + S(33));
        }
        else g.DrawString(PositionText(), normal!, Brushes.White, x + S(9), rect.Bottom + S(7));
    }

    private void DrawMeasure(Graphics g)
    {
        using var pen = new Pen(mint, Math.Max(1, Dpi));
        using var border = new Pen(ink, Math.Max(3, S(3)));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (mode == "crosshair")
        {
            var state=g.Save();
            GuideLines(g,ClientRectangle,mouse,Settings.ScopeLines,Settings.ScopeThin,true);
            g.Restore(state);
        }
        if (mode == "ruler" && !hasLine && !dragging)
        {
            var view = ScreenHere;
            var start = vertical ? new Point(mouse.X, view.Top) : new Point(view.Left, mouse.Y);
            Ruler(g, start, vertical ? 90 : 0, vertical ? view.Height : view.Width);
        }
        if (hasLine || dragging)
        {
            if (mode == "ruler"&&!rectangularMeasure) Ruler(g, origin, Bearing(arm), Distance(origin, arm));
            foreach (var p in new[] { border, pen })
            {
                if(rectangularMeasure&&mode=="ruler")g.DrawRectangle(p,Box(origin,arm));else g.DrawLine(p, origin, arm);
                if (twoArms) g.DrawLine(p, origin, tip);
            }
            if (mode == "angle")
            {
                var a = Bearing(arm);
                var b = twoArms ? Bearing(tip) : 0;
                int r = S(72);
                using var disk = new SolidBrush(Color.FromArgb(175, ink));
                g.FillEllipse(disk, origin.X - r, origin.Y - r, 2 * r, 2 * r);
                for (var d = 0; d < 360; d += 5)
                {
                    var v = Math.PI * d / 180;
                    var delta = d % 30 == 0 ? S(13) : S(5);
                    g.DrawLine(Pens.White, (float)(origin.X + Math.Cos(v) * (r - delta)), (float)(origin.Y + Math.Sin(v) * (r - delta)),
                        (float)(origin.X + Math.Cos(v) * r), (float)(origin.Y + Math.Sin(v) * r));
                }
                pen.Width = S(3);
                g.DrawArc(pen, origin.X - r, origin.Y - r, r * 2, r * 2, (float)a, (float)((b - a + 540) % 360 - 180));
                g.DrawLine(pen, origin, arm);
                if (twoArms) g.DrawLine(pen, origin, tip);
            }
            foreach (var p in new[] { origin, arm })
                g.FillEllipse(Brushes.White, p.X - S(3), p.Y - S(3), S(6), S(6));
        }
    }

    private void Ruler(Graphics g, Point start, double angle, double length)
    {
        var state = g.Save();
        g.TranslateTransform(start.X, start.Y);
        g.RotateTransform((float)angle);
        using var bg = new SolidBrush(Color.FromArgb((int)(opacity*2.55), ink));
        g.FillRectangle(bg, 0, 0, (float)length, S(44));
        using var pen = new Pen(mint, Dpi);
        g.DrawLine(pen, 0, 0, (float)length, 0);
        var step = Dpi > 1.5f ? 20 : 10;
        for (var i = 0; i < length; i += step)
        {
            var major = i % (step * 5) == 0;
            g.DrawLine(Pens.White, i, 0, i, major ? S(17) : S(8));
            if (major) g.DrawString(i.ToString(), normal!, Brushes.White, i + S(1), S(19));
        }
        g.Restore(state);
    }

    private void Banner(Graphics g, string title, string hint, Rectangle screen, int y)
    {
        int a = (int)g.MeasureString(title, strong!).Width, b = (int)g.MeasureString(hint, normal!).Width;
        int w = a + b + S(60), x = screen.Left + (screen.Width - w) / 2;
        if (w > screen.Width)
        {
            LabelAt(g, title + "    "+Snip.Caption("Esc 退出"), screen.Left + S(16), y, true); return;
        }
        Rounded(g, new Rectangle(x, y, w, S(45)), ink, S(12));
        using var accent = new SolidBrush(mint);
        g.DrawString(title, strong!, accent, x + S(16), y + S(12));
        using var separator = new Pen(Color.FromArgb(75, 95, 115));
        g.DrawLine(separator, x + a + S(28), y + S(13), x + a + S(28), y + S(32));
        g.DrawString(hint, normal!, Brushes.White, x + a + S(42), y + S(13));
    }

    private void LabelAt(Graphics g, string text, int x, int y, bool accent)
    {
        int w = (int)g.MeasureString(text, normal!).Width + S(22);
        var view = ScreenHere;
        x = Clamp(x, view.Left + S(8), view.Right - w - S(8));
        y = Clamp(y, view.Top + S(8), view.Bottom - S(38));
        Rounded(g, new Rectangle(x, y, w, S(30)), ink, S(8));
        using var brush = new SolidBrush(accent ? mint : Color.White);
        g.DrawString(text, normal!, brush, x + S(11), y + S(5));
    }
    private static void Rounded(Graphics g, Rectangle r, Color c, int radius)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(c);
        using var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(b, path);
        g.SmoothingMode = old;
    }
}
