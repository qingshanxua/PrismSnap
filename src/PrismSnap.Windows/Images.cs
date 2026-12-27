using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using System.Text;
using System.Globalization;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;
using Windows.Storage.Streams;
using static PrismSnap.Kit;

namespace PrismSnap;
internal static class Images
{
    internal static BitmapSource WithResolution(BitmapSource src,double dpi)
    {
        if(Math.Abs(src.DpiX-dpi)<.01&&Math.Abs(src.DpiY-dpi)<.01)return src;
        return PixelCopy(src,dpi,dpi);
    }
    // A frozen BitmapFrame can still own an apartment-bound decoder. Pass only
    // pixels to an encoder on another thread, preserving DPI and the color table.
    internal static BitmapSource ForWorker(BitmapSource src)
        =>src.IsFrozen&&src is not BitmapFrame?src:PixelCopy(src,src.DpiX,src.DpiY);
    private static BitmapSource PixelCopy(BitmapSource src,double dpiX,double dpiY)
    {
        int stride=checked((src.PixelWidth*src.Format.BitsPerPixel+7)/8);
        var bytes=new byte[checked(stride*src.PixelHeight)];src.CopyPixels(bytes,stride,0);
        var resolved=BitmapSource.Create(src.PixelWidth,src.PixelHeight,dpiX,dpiY,src.Format,src.Palette,bytes,stride);
        resolved.Freeze();return resolved;
    }
    internal const string RawPatterns = "*.dng;*.arw;*.cr2;*.cr3;*.crw;*.nef;*.nrw;*.raf;*.rw2;*.rwl;*.orf;*.pef;*.sr2;*.srf;*.srw;*.mef;*.mrw;*.kdc;*.dcr;*.erf;*.x3f;*.mos;*.iiq;*.fff;*.k25;*.mdc";
    private static readonly HashSet<string> CameraExtensions=new(RawPatterns.Split(';').Select(s=>s[1..]),StringComparer.OrdinalIgnoreCase);
    internal static bool CameraSource(string? file)=>file!=null&&CameraExtensions.Contains(Path.GetExtension(file));
    internal const string OpenFilter = "图片与棱镜工程|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tif;*.tiff;*.gif;*.pcx;*.tga;*.ico;*.jp2;*.avif;*.jxl;*.psd;*.prism;*.fsc;*.fscx;"+RawPatterns+"|工程副本（试验）|*.fsc;*.fscx|相机 RAW 原片|"+RawPatterns+"|所有文件|*.*";
    internal static readonly string[] Formats = { "png", "jpg", "webp", "bmp", "gif", "tif", "tga", "pcx", "pdf", "prism" };
    internal static string Filter(bool project) => string.Join("|", Formats.Take(project ? 10 : 9).Select(x => (x == "prism" ? "棱镜工程（保留标注）" : x.ToUpperInvariant()) + "|*." + x));
    public static BitmapSource Decode(Stream stream)
    {
        var b = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        b.Freeze();
        int direction=ReadOrientation(b);
        if(direction<=1||direction>8)return b;
        var matrix=direction switch{
            2=>new Matrix(-1,0,0,1,0,0),
            3=>new Matrix(-1,0,0,-1,0,0),
            4=>new Matrix(1,0,0,-1,0,0),
            5=>new Matrix(0,1,1,0,0,0),
            6=>new Matrix(0,1,-1,0,0,0),
            7=>new Matrix(0,-1,-1,0,0,0),
            _=>new Matrix(0,-1,1,0,0,0)
        };
        var adjusted=new TransformedBitmap(b,new MatrixTransform(matrix));
        adjusted.Freeze();
        // Materialize once to discard stale EXIF orientation, including for clipboard/worker copies.
        return PixelCopy(adjusted,direction>=5?b.DpiY:b.DpiX,direction>=5?b.DpiX:b.DpiY);
    }
    static int ReadOrientation(BitmapFrame frame)
    {
        string? query=frame.Decoder switch{
            JpegBitmapDecoder=>"/app1/ifd/{ushort=274}",
            TiffBitmapDecoder=>"/ifd/{ushort=274}",
            _=>null
        };
        if(query==null)return 1;
        try{
            return frame.Metadata is BitmapMetadata meta&&meta.GetQuery(query) is ushort n?n:1;
        }catch(Exception ex)when(ex is NotSupportedException or InvalidOperationException or ArgumentException or IOException or System.Runtime.InteropServices.COMException){
            return 1;
        }
    }
    static byte[] ConvertFile(string path, string format)
    {
        var exe = ToolPaths.Resolve("ffmpeg");
        string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + "." + format);
        try
        {
            var p = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var a in new[] { "-loglevel", "error", "-nostdin", "-i", path, "-frames:v", "1" }) p.ArgumentList.Add(a);
            if (format == "webp") { p.ArgumentList.Add("-lossless"); p.ArgumentList.Add("1"); }
            if (format == "pcx") { p.ArgumentList.Add("-pix_fmt"); p.ArgumentList.Add("rgb24"); }
            p.ArgumentList.Add(temp);
            using var proc = Process.Start(p)!;
            var error = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(45000)) { proc.Kill(true); throw new Exception("格式转换超时"); }
            if (proc.ExitCode != 0) throw new IOException("格式转换失败。" + error.Result);
            return File.ReadAllBytes(temp);
        }
        finally { File.Delete(temp); }
    }
    internal static Func<string,BitmapSource>? AlternateLoad{get;set;}
    public static BitmapSource Load(string file)
    {
        if(AlternateLoad!=null&&(CameraSource(file)||Path.GetExtension(file).ToLowerInvariant() is ".fsc" or ".fscx"))return AlternateLoad(file);
        if(AlternateLoad!=null&&Path.GetExtension(file).ToLowerInvariant() is ".webp" or ".pcx" or ".tga" or ".jp2" or ".avif" or ".jxl" or ".psd")return AlternateLoad(file);
        if (Path.GetExtension(file).ToLowerInvariant() is ".webp" or ".pcx" or ".tga") return Decode(new MemoryStream(ConvertFile(file, "png")));
        using var fs = File.OpenRead(file); return Decode(fs);
    }
    public static byte[] Bytes(BitmapSource img, string ext = "png", int quality = 95)
    {
        ext = ext.TrimStart('.').ToLowerInvariant();
        if (ext is "webp" or "tga" or "pcx")
        {
            var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
            try { File.WriteAllBytes(tmp, Bytes(img)); return ConvertFile(tmp, ext); } finally { File.Delete(tmp); }
        }
        using var ms = new MemoryStream();
        if (ext == "pdf") WritePdf(ms, new[] { img });
        else
        {
            System.Windows.Media.Imaging.BitmapEncoder enc = ext switch
            {
                "jpg" or "jpeg" => new JpegBitmapEncoder { QualityLevel = quality },
                "tif" or "tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Zip },
                "bmp" => new BmpBitmapEncoder(),
                "gif" => new GifBitmapEncoder(),
                "png" => new PngBitmapEncoder(),
                _ => throw new ArgumentException("不支持该扩展名")
            };
            if (ext is "jpg" or "jpeg" or "gif" or "bmp") img = WithResolution(Draw(img.PixelWidth, img.PixelHeight, d => d.DrawImage(img, new Rect(0, 0, img.PixelWidth, img.PixelHeight)), Brushes.White),img.DpiX);
            enc.Frames.Add(BitmapFrame.Create(ext=="png"?PngSource.Exact(img):img)); enc.Save(ms);
        }
        return ms.ToArray();
    }
    public static void Write(string path, Action<string> create)
    {
        string tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "." + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
        try { create(tmp); File.Move(tmp, path, true); } finally { File.Delete(tmp); }
    }
    public static void Save(string path, BitmapSource img, int quality = 95) => Write(path, t => File.WriteAllBytes(t, Bytes(img, Path.GetExtension(path), quality)));
    public static BitmapSource Draw(int w, int h, Action<DrawingContext> action, Brush? bg = null)
    {
        if (w < 1 || h < 1 || w > 32766 || h > 32766 || (long)w * h > 100000000) throw new Exception("画布过大或尺寸无效，请缩小尺寸或分批处理。");
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) { if (bg != null) dc.DrawRectangle(bg, null, new Rect(0, 0, w, h)); action(dc); }
        var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(visual); b.Freeze(); return b;
    }
    public static BitmapSource Join(IReadOnlyList<BitmapSource> images, bool vertical, int gap = 0)
    {
        int w = images.Max(i => i.PixelWidth), h = images.Max(i => i.PixelHeight);
        if (vertical) h = images.Sum(i => i.PixelHeight) + (images.Count - 1) * gap;
        else w = images.Sum(i => i.PixelWidth) + (images.Count - 1) * gap;
        return Draw(w, h, dc =>
        {
            int n = 0; foreach (var i in images) { dc.DrawImage(i, new Rect(vertical ? (w - i.PixelWidth) / 2 : n, vertical ? n : (h - i.PixelHeight) / 2, i.PixelWidth, i.PixelHeight)); n += gap + (vertical ? i.PixelHeight : i.PixelWidth); }
        }, Brushes.White);
    }
    public static BitmapSource Stamp(BitmapSource img, string text)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), Math.Clamp(img.PixelWidth / 58, 11, 44), Brushes.White, 1);
        double w = ft.Width + 20, h = ft.Height + 10, x = Math.Max(0, img.PixelWidth - w - 12), y = Math.Max(0, img.PixelHeight - h - 12);
        return Draw(img.PixelWidth, img.PixelHeight, d => { d.DrawImage(img, new Rect(0, 0, img.PixelWidth, img.PixelHeight)); d.DrawRoundedRectangle(B("#AA132631"), null, new Rect(x, y, w, h), 4, 4); d.DrawText(ft, new Point(x + 10, y + 5)); });
    }
    internal static Func<BitmapSource,BitmapSource>? PrepareClipboard{get;set;}
    public static void Copy(BitmapSource img)
    {
        if(PrepareClipboard!=null)img=PrepareClipboard(img);
        DeliverClipboard(ClipboardBitmap.Pack(img));
    }
    internal static DataObject? LocalClipboard {get;set;}
    internal static void DeliverText(string text)
    {
        var data=new DataObject();data.SetText(text);DeliverClipboard(data);
    }
    internal static void DeliverClipboard(DataObject data)
    {
        if(LocalClipboard!=null)LocalClipboard=data;
        else Clipboard.SetDataObject(data,true);
    }
    internal static object? Data(string format)=>LocalClipboard is {} c?c.GetData(format):Clipboard.GetData(format);
    internal static string TextData()=>LocalClipboard is {} c?c.GetText():Clipboard.GetText();
    internal static bool HasText()=>LocalClipboard is {} c?c.ContainsText():Clipboard.ContainsText();
    internal static string[] FileData()=>LocalClipboard is {} c?(c.ContainsFileDropList()?c.GetFileDropList().Cast<string>().ToArray():Array.Empty<string>()):
        Clipboard.ContainsFileDropList()?Clipboard.GetFileDropList().Cast<string>().ToArray():Array.Empty<string>();
    public static BitmapSource? Paste()
    {
        if(LocalClipboard is {} local)return ClipboardBitmap.Read(format=>local.GetData(format,false),()=>local.ContainsImage()?local.GetImage():null);
        var current=Clipboard.GetDataObject();
        if(current==null)return null;
        return ClipboardBitmap.Read(format=>current.GetData(format,false),()=>current.GetData(DataFormats.Bitmap,true) as BitmapSource);
    }
    // White matte. Quality 100 uses lossless Flate. Lower values encode JPEG pages.
    public static void WritePdf(Stream output, IReadOnlyList<BitmapSource> images,int quality=100,bool gray=false)
    {
        var offsets = new List<long> { 0 };
        void Ascii(string s) => output.Write(Encoding.ASCII.GetBytes(s + "\n"));
        void Begin() { offsets.Add(output.Position); Ascii((offsets.Count - 1) + " 0 obj"); }
        Ascii("%PDF-1.4"); Begin(); Ascii("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
        Begin(); Ascii("<< /Type /Pages /Count " + images.Count + " /Kids [" + string.Join(" ", Enumerable.Range(0, images.Count).Select(i => $"{3 + i * 3} 0 R")) + "] >>\nendobj");
        foreach (var original in images)
        {
            int w = original.PixelWidth, h = original.PixelHeight;
            var img = Draw(w, h, d => d.DrawImage(original, new Rect(0, 0, w, h)), Brushes.White);
            var rgb = new FormatConvertedBitmap(img,gray?PixelFormats.Gray8:PixelFormats.Rgb24,null,0);
            using var ms = new MemoryStream();
            bool compressed=quality<100;
            if(compressed){
                var jpeg=new JpegBitmapEncoder{QualityLevel=Math.Clamp(quality,1,99)};jpeg.Frames.Add(BitmapFrame.Create(rgb));jpeg.Save(ms);
            }
            else using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true))
            {
                byte[] line = new byte[w * (gray?1:3)];
                for (int row = 0; row < h; row++) { rgb.CopyPixels(new Int32Rect(0, row, w, 1), line, line.Length, 0); z.Write(line); }
            }
            int page = offsets.Count;
            double factor = Math.Min(0.75, 14000.0 / Math.Max(w, h));
            string dim = FormattableString.Invariant($"{w * factor:F3} 0 0 {h * factor:F3}");
            string size = FormattableString.Invariant($"{w * factor:F3} {h * factor:F3}");
            Begin(); Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {size}] /Resources << /XObject << /Im {page + 1} 0 R >> >> /Contents {page + 2} 0 R >>\nendobj");
            Begin(); Ascii($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /{(gray?"DeviceGray":"DeviceRGB")} /BitsPerComponent 8 /Filter /{(compressed?"DCTDecode":"FlateDecode")} /Length {ms.Length} >>\nstream");
            ms.Position = 0; ms.CopyTo(output); Ascii("\nendstream\nendobj");
            var ops = $"q {dim} 0 0 cm /Im Do Q\n"; Begin(); Ascii($"<< /Length {ops.Length} >>\nstream\n{ops}endstream\nendobj");
        }
        var xref = output.Position; Ascii($"xref\n0 {offsets.Count}\n0000000000 65535 f ");
        foreach (var offset in offsets.Skip(1)) Ascii($"{offset:D10} 00000 n ");
        Ascii($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
    }
}
internal static partial class TextLens
{
    internal static async Task<string> Read(BitmapSource img, string? language = null)
        =>(await Scan(img,language)).Text;
    public static async Task Show(Window? parent, BitmapSource src)
    {
        var langs = OcrEngine.AvailableRecognizerLanguages;
        var pick = new ComboBox { ItemsSource = langs.Select(l => l.NativeName).ToArray(), SelectedIndex = 0, MinWidth = 135 };
        var box = new TextBox { Height = 300, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 16, Padding = new Thickness(12), Text = "正在识别…" };
        var status = T("本机离线识别", 12, Muted);
        var area = Col(Row(T("提取文字", 20, Ink, true).Space(0, 0, 22), pick), box.Space(0, 16, 0, 14)).Space(24, 24, 24, 22);
        var win = Dialog(parent, "文字识别", 620, area);
        int version = 0;
        async Task Go()
        {
            int v = ++version;
            try
            {
                var text = await Read(src, pick.SelectedIndex < 0 ? null : langs[pick.SelectedIndex].LanguageTag);
                if (v != version) return; box.Text = text; status.Text = text.Length == 0 ? "未识别到文字" : $"共 {text.Length} 个字符";
            }
            catch (Exception ex) { status.Text = "识别失败"; box.Text = ex.Message; }
        }
        var row = Row(Btn("合并为一行", () => box.Text = box.Text.ReplaceLineEndings(" ")), Btn("导出 TXT", () =>
        {
            var file = new Microsoft.Win32.SaveFileDialog { Filter = "文本文件|*.txt" }; if (file.ShowDialog(win) == true) File.WriteAllText(file.FileName, box.Text);
        }).Space(5, 0, 10), Btn("复制文字", () => { Clipboard.SetText(box.Text); status.Text = "已复制"; }, "primary"));
        var dock = new DockPanel(); DockPanel.SetDock(row, Dock.Right); dock.Children.Add(row); dock.Children.Add(status); area.Children.Add(dock);
        pick.SelectionChanged += async (_, _) => await Go(); win.Show(); await Go();
    }
}

