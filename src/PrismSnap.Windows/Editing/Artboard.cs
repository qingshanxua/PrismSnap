using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Buffers.Binary;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

/// <summary>One editable document. Coordinates and annotation widths use source pixels.</summary>
public partial class Artboard : UserControl
{
    // Immutable after commit. Undo shares the original bitmap and unchanged marks.
    private sealed record Mark
    {
        public string Kind { get; set; } = "";
        public Point A { get; set; }
        public Point B { get; set; }
        public string Ink { get; set; } = "#EA4946";
        public double Line { get; set; } = 4;
        public double Size { get; set; } = 26;
        public bool Solid { get; set; }
        public double Alpha { get; set; } = 1;
        public string Text { get; set; } = "";
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public StyledRange[]? Runs {get;set;}
        public string Font { get; set; } = "Microsoft YaHei UI";
        public bool Bold { get; set; } = true;
        public Appearance Style {get;set;}=new();
        public List<Point>? Path { get; set; }
        [JsonIgnore] public BitmapSource? Picture { get; set; }
        [JsonIgnore] public ImportedObject? Origin {get;set;}
        [JsonIgnore] public Rect Box => new(A, B);
        public Mark Translate(Vector v) => this with { A = A + v, B = B + v, Path = Path?.Select(p => p + v).ToList() };
    }
    private sealed record Snapshot(BitmapSource Image, List<Mark> Objects, long Revision);
    private readonly List<Snapshot> past = new(), future = new();
    private BitmapSource source;
    private List<Mark> marks = new();
    private Rect area = Rect.Empty;
    private int picked = -1;
    private Point start;
    private Mark? draft;
    private bool pressed, auto = true, syncing, panning;
    private double zoom = 1, line = 4, font = 26, alpha = 1;
    private string tool = "move", ink = "#EA4946", family = "Microsoft YaHei UI";
    private bool filled, bold = true;
    private int serial = 1;
    private Vector panOrigin;
    private readonly Board view;
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly TextBlock status = Label("", 12), sizeInfo = Label("", 12), zoomInfo = Label("", 12);
    private int W => source.PixelWidth;
    private int H => source.PixelHeight;
    private Rect Page => new(0, 0, W, H);
    private Rect Selected => area.IsEmpty ? Page : Rect.Intersect(Page, area);
    private bool HasSelection => !area.IsEmpty && area.Width > 0 && area.Height > 0;
    private Mark? Active => picked < 0 || picked >= marks.Count ? null : marks[picked];
    // Revisions identify actual saved states. Stack depth is ambiguous after an
    // undo followed by a new branch. A detached/new tab has no saved revision.
    private long revision, nextRevision, savedRevision;
    public bool Dirty { get => revision!=savedRevision; set=>savedRevision=value?-1:revision; }
    public bool HasMarks => marks.Count != 0;
    public bool HasSelectedObject => Active != null;
    public event Action? Changed;

    public Artboard(BitmapSource source)
    {
        this.source = Normalize(source ?? throw new ArgumentNullException(nameof(source)));
        view = new Board(this) { Width = W, Height = H, ClipToBounds = true, Focusable = true, Cursor = Cursors.Arrow };
        view.MouseDown += Down;
        view.MouseMove += Move;
        view.MouseUp += Up;
        view.PreviewMouseRightButtonDown += StartRight;
        view.PreviewMouseRightButtonUp += EndRight;
        view.LostMouseCapture+=(_,_)=>{rightArm=rightMoving=false;};
        view.LostMouseCapture += (_, _) => { if (pressed || panning) Cancel(); };
        PreviewKeyDown += Keypress;
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (!WantZoom(wheelToZoom,Keyboard.Modifiers)) return;
            e.Handled = true;
            DisplayGestures.Shift(scroll,view,e.GetPosition(scroll),new Vector(),e.Delta>0?1.2:1/1.2,f=>SetZoom(zoom*f));
        };
        AttachTouchControls();
        Build();
        PickTool("move");
        Loaded += (_, _) => { if (auto) Fit(); };
        scroll.SizeChanged += (_, _) => { if (auto) Fit(); };
        DataObject.AddPastingHandler(this, (_, e) => { if (e.DataObject.GetDataPresent(DataFormats.Bitmap) && e.DataObject.GetData(DataFormats.Bitmap) is BitmapSource b) { e.CancelCommand(); PasteImage(b); } });
    }

    // Use straight alpha for the editable base and image layers. This matches PNG
    // storage and prevents premultiplication rounding drift after re-opening.
    sealed class ConvertedImage
    {
        WeakReference<BitmapSource>? last;
        internal BitmapSource Get(BitmapSource input)
        {
            lock(this)
            {
                if(last!=null&&last.TryGetTarget(out var shared))return shared;
                var converted=Straight(input);
                if(converted.IsFrozen)last=new(converted);
                return converted;
            }
        }
    }
    // The source and converted pixels both have weak lifetime here. Reuse frozen
    // layers within or across documents without retaining a closed document.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource,ConvertedImage> straight=new();
    private static BitmapSource Straight(BitmapSource b)
        =>PngSource.Exact(b);
    private static BitmapSource Normalize(BitmapSource b)
    {
        CheckSize(b.PixelWidth, b.PixelHeight);
        if (b.Format == PixelFormats.Pbgra32) return b.IsFrozen?straight.GetValue(b,_=>new ConvertedImage()).Get(b):Straight(b);
        return !b.IsFrozen && b.CanFreeze ? (BitmapSource)b.GetAsFrozen() : b;
    }

    private void SetZoom(double factor, bool fit = false)
    {
        if (!double.IsFinite(factor)) return;
        auto = fit;
        zoom = Math.Clamp(factor, (fit ? 0.0001 : 0.01)/ScreenScale, 50/ScreenScale);
        view.LayoutTransform = new ScaleTransform(zoom, zoom);

        RenderOptions.SetBitmapScalingMode(view,zoom*ScreenScale>=1?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.Fant);
        zoomInfo.Text = (zoom * ScreenScale * 100).ToString(zoom*ScreenScale < .1 ? "0.##" : "0.#", CultureInfo.InvariantCulture) + "%";
        sizeInfo.Text = $"{W:N0} × {H:N0} px";
        view.InvalidateVisual();
    }
    private void Fit()
    {
        if (scroll.ActualWidth > 65 && scroll.ActualHeight > 65)
            SetZoom(Math.Min(1/ScreenScale, Math.Min((scroll.ActualWidth - 65) / W, (scroll.ActualHeight - 65) / H)), true);
    }

    private void SavePoint()
    {
        past.Add(new(source, new(marks),revision));
        future.Clear();
        TrimHistory(past);
    }
    private const int MaxHistory=80;
    private const long HistoryBytes=256L<<20;
    // A bitmap or an unchanged path can be shared by many edits. Charge it only
    // once. This is an estimate of retained payload, not a process memory limit.
    private sealed class HistoryMeter
    {
        readonly HashSet<object> seen=new(ReferenceEqualityComparer.Instance);
        internal long Bytes{get;private set;}
        internal int Bitmaps{get;private set;}
        void Image(BitmapSource b)
        {
            if(!seen.Add(b))return;
            Bitmaps++;
            long stride=((long)b.PixelWidth*Math.Max(32,b.Format.BitsPerPixel)+31)/32*4;
            Bytes+=stride*b.PixelHeight;
        }
        internal void Count(Snapshot entry)
        {
            Image(entry.Image);
            Bytes+=80L+(long)IntPtr.Size*entry.Objects.Capacity;
            foreach(var item in entry.Objects)
            {
                if(!seen.Add(item))continue;
                Bytes+=288;
                if(item.Picture is {} bitmap)Image(bitmap);
                if(item.Path is {} pts&&seen.Add(pts))Bytes+=48L+16L*pts.Capacity;
                if(item.Text.Length>0&&seen.Add(item.Text))Bytes+=24L+2L*item.Text.Length;
                if(seen.Add(item.Style))Bytes+=320;
                if(item.Runs is {} spans&&seen.Add(spans))Bytes+=24L+spans.Length*440L;
                if(item.Origin is {} cached&&seen.Add(cached))Bytes+=cached.Footprint;
            }
        }
    }
    private static void TrimHistory(List<Snapshot> first,List<Snapshot>? second=null)
    {
        // Keep the nearest revisions in both directions, never a gap. Preserve
        // at least the most recent undo/redo even if that one image is enormous.
        var meter=new HistoryMeter();
        int a=0,b=0,other=second?.Count??0;
        bool Accept(Snapshot s){
            if(a+b>=MaxHistory)return false;
            meter.Count(s);
            return a+b==0||meter.Bytes<=HistoryBytes;
        }
        while(a<first.Count||b<other){
            if(a<first.Count){
                if(!Accept(first[first.Count-1-a]))break;
                a++;
            }
            if(b<other){
                if(!Accept(second![other-1-b]))break;
                b++;
            }
        }
        if(a<first.Count)first.RemoveRange(0,first.Count-a);
        if(b<other)second!.RemoveRange(0,other-b);
    }
    private void Undo(List<Snapshot> from, List<Snapshot> to)
    {
        Cancel();
        if (from.Count == 0) return;
        to.Add(new(source, marks,revision));
        var old = from[^1];
        from.RemoveAt(from.Count - 1);
        (source, marks, revision) = (old.Image, old.Objects, old.Revision);
        TrimHistory(to,from);
        serial = marks.Where(m => m.Kind == "step").Select(m => int.TryParse(m.Text, out int v) ? v : 0).DefaultIfEmpty().Max() % 999 + 1;
        ClearPick();
        Notify(true);
    }
    private void Notify(bool restored=false)
    {
        if(!restored)revision=++nextRevision;
        if (view.Width != W || view.Height != H)
        {
            view.Width = W; view.Height = H;
            if (auto) Fit(); else SetZoom(zoom);
        }
        view.InvalidateVisual();
        Changed?.Invoke();
    }
    private void Replace(BitmapSource bitmap,bool changeResolution=false)
    {
        bitmap = Normalize(changeResolution?bitmap:Images.WithResolution(bitmap,source.DpiX));
        SavePoint();
        source = bitmap;
        marks = new(); ClearPick();
        Notify();
    }
    private void Add(Mark m, bool select = true)
    {
        if (m.Picture != null) m = m with { Picture = Normalize(m.Picture) };
        SavePoint();
        marks.Add(m);groupSelection.Clear();
        area = Rect.Empty;
        picked = select ? marks.Count - 1 : -1;
        Notify();
    }
    private void Edit(Mark m)
    {
        if (Active == null || syncing || marks[picked] == m) return;
        SavePoint();
        marks[picked] = m;
        Notify();
    }
    private void Remove()
    {
        if (Active == null) return;
        SavePoint();
        foreach(int i in groupSelection.Append(picked).OrderByDescending(i=>i))marks.RemoveAt(i);
        ClearPick();
        Notify();
    }
    private void ArrangeLayer(bool up)
    {
        if (Active is not { } a) return;
        SavePoint(); marks.RemoveAt(picked);groupSelection.Clear();
        picked = up ? marks.Count : 0;
        marks.Insert(picked, a); Notify();
    }
    private sealed class Board(Artboard owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => owner.Paint(dc, true);
    }
    private void Paint(DrawingContext dc, bool guides)
    {
        if (guides)
        {
            dc.DrawRectangle(gridBackground?Checker():Brushes.White, null, Page);
            dc.PushClip(new RectangleGeometry(Page));
        }
        if(guides&&videoPlate!=null)dc.DrawImage(videoPlate,Page);
        if(guides&&movingContent is {} cutout){PaintTransfer(dc,cutout);PaintArea(dc);dc.Pop();return;}
        dc.DrawImage(source, Page);
        long textBudget=12_000_000;
        for (int i = 0; i < marks.Count; i++)
        {
            var m = guides ? LiveMark(i) : marks[i];
            if(!guides&&m.Kind is "softtrack" or "pixeltrack")continue;
            if(!guides&&m.Runs is {Length:>0}&&textBudget>0){
                // Use the same transparent layer at 1:1 for PNG, clipboard, video
                // and compatibility export. Opaque targets otherwise lose a level
                // of alpha around directly rendered WPF text. Zoom stays vector.
                var group=ObjectDrawing(m);
                if(!group.Bounds.IsEmpty&&TryLayer(group,ref textBudget,out var layer))
                    dc.DrawImage(PngSource.Exact(layer!.Picture!),new Rect(layer.A,layer.B));
                else dc.DrawDrawing(group);
            }else DrawMark(dc, m);
        }
        if (!guides) return;
        if (draft != null && tool != "move") DrawMark(dc, draft);
        if (HasSelection)
        {
            PaintArea(dc);
        }
        else if (Active is not null) ObjectGuide(dc,LiveMark(picked),true);
        foreach(int i in groupSelection)if(i>=0&&i<marks.Count)ObjectGuide(dc,LiveMark(i),false);
        dc.Pop();
    }
    /// <summary>Render committed content at source size, independent of selection, zoom and guides.</summary>
    public BitmapSource Render() => marks.Count == 0 ? source : Images.WithResolution(Raster(W, H, dc => Paint(dc, false)),source.DpiX);
    public BitmapSource SelectionOrAll() => HasSelection ? Crop(Render(), Selected) : Render();

    private sealed class ProjectImages
    {
        // Keep every original v1 entry for older versions. Repeated immutable
        // bitmaps need only one PNG encoding while writing the same project.
        readonly ZipArchive archive;
        readonly Dictionary<BitmapSource,int> counts=new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<BitmapSource,ArraySegment<byte>> saved=new(ReferenceEqualityComparer.Instance);
        int available=24<<20;
        internal ProjectImages(ZipArchive archive,BitmapSource source,IEnumerable<Mark> marks){
            this.archive=archive;
            counts[source]=1;
            foreach(var mark in marks)if(mark.Picture is {} p)counts[p]=counts.GetValueOrDefault(p)+1;
        }
        internal void Put(string name,BitmapSource bitmap)
        {
            if(!saved.TryGetValue(bitmap,out var bytes)){
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(PngSource.Exact(bitmap)));
                using var buffer=new MemoryStream();
                encoder.Save(buffer);
                if(!buffer.TryGetBuffer(out bytes))bytes=new ArraySegment<byte>(buffer.ToArray());
                if(counts[bitmap]>1&&bitmap.IsFrozen&&bytes.Array!.Length<=available){
                    saved.Add(bitmap,bytes);available-=bytes.Array.Length;
                }
            }
            using var stream=archive.CreateEntry(name,CompressionLevel.NoCompression).Open();
            stream.Write(bytes.AsSpan());
            if(--counts[bitmap]==0&&saved.Remove(bitmap))available+=bytes.Array!.Length;
        }
    }
    private static BitmapSource ReadImage(Stream stream)
    {
        if (!stream.CanSeek)
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            buffer.Position = 0;
            return ReadImage(buffer);
        }
        var img = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        CheckSize(img.PixelWidth, img.PixelHeight);
        img.Freeze(); return img;
    }
    private static BitmapSource ProjectLayer(ZipArchiveEntry entry,Dictionary<string,BitmapSource> decoded)
    {
        if (entry.Length < 33 || entry.Length > 600L * 1024 * 1024) throw new InvalidDataException("工程图片大小异常");
        using var stream = entry.Open();
        Span<byte> header = stackalloc byte[24];
        stream.ReadExactly(header);
        if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) || !header[12..16].SequenceEqual("IHDR"u8))
            throw new InvalidDataException("图层需要 PNG 图片");
        CheckSize(BinaryPrimitives.ReadInt32BigEndian(header[16..20]), BinaryPrimitives.ReadInt32BigEndian(header[20..24]));
        var bytes=new byte[checked((int)entry.Length)];
        header.CopyTo(bytes);
        stream.ReadExactly(bytes.AsSpan(header.Length));
        if(stream.ReadByte()!=-1)throw new InvalidDataException("工程图片大小异常");
        // Deduplicate only identical PNG payloads, including resolution and alpha.
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        if(decoded.TryGetValue(hash,out var old))return old;
        using var buffer=new MemoryStream(bytes,false);
        var result=ReadImage(buffer);
        decoded.Add(hash,result);
        return result;
    }
    public void SaveProject(string path)
    {
        WriteProjectCopy(path);
        Dirty=false;
    }
    internal void WriteProjectCopy(string path)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var content=new ProjectImages(archive,source,marks);
                content.Put("base.png",source);
                using (var data = archive.CreateEntry("annotations.v1.json").Open()) JsonSerializer.Serialize(data, marks);
                for (int i = 0; i < marks.Count; i++) if (marks[i].Picture is { } p) content.Put($"layers/{i}.png",p);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static void ValidateMark(Mark m)
    {
        if (m == null || m.Text == null || m.Text.Length > 100000 || m.Line < 0 || m.Line > 5000 || m.Size < 1 || m.Size > 2048 ||
           m.Alpha < 0 || m.Alpha > 1 || m.Ink is null || m.Ink.Length is 0 or > 10 || m.Ink[0] != '#' || m.Font == null ||
           m.Font.IndexOfAny(new[] { ':', '/', '\\', '#', ',' }) >= 0 || m.Font.Length > 128 ||
           Math.Abs(m.A.X) + Math.Abs(m.A.Y) + Math.Abs(m.B.X) + Math.Abs(m.B.Y) > 1e8)
            throw new InvalidDataException("标注参数超出范围");
        _ = Brush(m.Ink);
        CheckRanges(m);
        if(m.Style==null||!AdvancedValid(m.Style)||m.Style.Outline is <0 or >40||m.Style.Magnification is <1 or >16||m.Style.ShadowStrength is <0 or >100||
            m.Style.Leading is <.6 or >5||m.Style.Radius is <0 or >1000||m.Style.Padding is <0 or >200||m.Style.Rotation is < -360 or >360||
            m.Style.Background is null||m.Style.OutlineColor is null||!m.Style.Background.StartsWith('#')||!m.Style.OutlineColor.StartsWith('#')||
            m.Path is { Count:>2000000 }||m.Path?.Any(p=>Math.Abs(p.X)>1e8||Math.Abs(p.Y)>1e8)==true) throw new InvalidDataException("标注样式不正确");
        _=Brush(m.Style.Background);_=Brush(m.Style.OutlineColor);
    }
    public static Artboard LoadProject(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entry = archive.GetEntry("annotations.v1.json");
        if (entry == null || entry.Length > 64L * 1024 * 1024) throw new InvalidDataException("工程版本未知或数据不完整");
        using var json = entry.Open();
        var list = JsonSerializer.Deserialize<List<Mark>>(json) ?? throw new InvalidDataException("标注文件为空");
        var img = archive.GetEntry("base.png") ?? throw new InvalidDataException("缺少底图");
        var decoded=new Dictionary<string,BitmapSource>();
        var board = new Artboard(ProjectLayer(img,decoded)) { marks = list };
        for (int i = 0; i < list.Count; i++)
        {
            var m = list[i];
            ValidateMark(m);
            if (m.Kind == "image")
            {
                var layer = archive.GetEntry($"layers/{i}.png") ?? throw new InvalidDataException($"缺少第 {i + 1} 个图层");
                m.Picture = ProjectLayer(layer,decoded);
            }
            if (m.Kind == "step" && int.TryParse(m.Text, out int n) && n >= 0) board.serial = n % 999 + 1;
        }
        return board;
    }
}


