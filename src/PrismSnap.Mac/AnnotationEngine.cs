using System;
using System.Collections.Generic;
using System.IO;
using SkiaSharp;

namespace PrismSnap.Mac;

public enum ToolKind
{
    Select,
    Rect,
    Arrow,
    Brush,
    Mosaic,
    Blur,
    Text
}

public sealed class AnnotationItem
{
    public ToolKind Kind { get; init; }
    public SKPoint Start { get; set; }
    public SKPoint End { get; set; }
    public List<SKPoint> Points { get; } = new();
    public SKColor Color { get; init; } = SKColors.Red;
    public float StrokeWidth { get; init; } = 3f;
    public string Text { get; init; } = string.Empty;
}

public sealed class AnnotationEngine : IDisposable
{
    private SKBitmap? _baseBitmap;
    private readonly List<AnnotationItem> _items = new();
    private readonly Stack<AnnotationItem> _redo = new();

    public bool HasImage => _baseBitmap is not null;
    public int Width => _baseBitmap?.Width ?? 0;
    public int Height => _baseBitmap?.Height ?? 0;
    public int AnnotationCount => _items.Count;
    public bool CanUndo => _items.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void LoadFromFile(string path)
    {
        var decoded = SKBitmap.Decode(path) ?? throw new InvalidDataException($"Unable to decode image: {path}");
        _baseBitmap?.Dispose();
        _baseBitmap = decoded;
        _items.Clear();
        _redo.Clear();
    }

    public void CreateBlankCanvas(int width = 1200, int height = 750)
    {
        _baseBitmap?.Dispose();
        var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(30, 34, 42));
            using var paint = new SKPaint
            {
                Color = new SKColor(150, 165, 190),
                TextSize = 24,
                IsAntialias = true,
                TextAlign = SKTextAlign.Center
            };
            canvas.DrawText("PrismSnap for macOS — Capture or Open an Image to Annotate", width / 2f, height / 2f, paint);
        }
        _baseBitmap = bmp;
        _items.Clear();
        _redo.Clear();
    }

    public void AddItem(AnnotationItem item)
    {
        _items.Add(item);
        _redo.Clear();
    }

    public bool Undo()
    {
        if (_items.Count == 0) return false;
        var last = _items[^1];
        _items.RemoveAt(_items.Count - 1);
        _redo.Push(last);
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        _items.Add(_redo.Pop());
        return true;
    }

    public void ClearAnnotations()
    {
        _items.Clear();
        _redo.Clear();
    }

    public SKBitmap? RenderComposite(AnnotationItem? preview = null)
    {
        if (_baseBitmap is null) return null;

        var result = new SKBitmap(_baseBitmap.Width, _baseBitmap.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
        canvas.DrawBitmap(_baseBitmap, 0, 0);

        foreach (var item in _items) DrawItem(canvas, result, item);
        if (preview is not null) DrawItem(canvas, result, preview);
        return result;
    }

    public byte[] Encode(SKEncodedImageFormat format, int quality = 95)
    {
        using var composite = RenderComposite() ?? throw new InvalidOperationException("No image loaded.");
        using var image = SKImage.FromBitmap(composite);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    private static void DrawItem(SKCanvas canvas, SKBitmap surface, AnnotationItem item)
    {
        switch (item.Kind)
        {
            case ToolKind.Rect:
            {
                var rect = NormalizeRect(item.Start, item.End);
                using var paint = new SKPaint
                {
                    Color = item.Color,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = item.StrokeWidth,
                    IsAntialias = true
                };
                canvas.DrawRect(rect, paint);
                break;
            }
            case ToolKind.Arrow:
            {
                using var paint = new SKPaint
                {
                    Color = item.Color,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = item.StrokeWidth,
                    StrokeCap = SKStrokeCap.Round,
                    IsAntialias = true
                };
                canvas.DrawLine(item.Start, item.End, paint);

                var dx = item.End.X - item.Start.X;
                var dy = item.End.Y - item.Start.Y;
                var len = MathF.Sqrt(dx * dx + dy * dy);
                if (len > 4f)
                {
                    var headLen = MathF.Max(14f, item.StrokeWidth * 4.5f);
                    var angle = MathF.Atan2(dy, dx);
                    const float spread = 0.45f;
                    var p1 = new SKPoint(
                        item.End.X - headLen * MathF.Cos(angle - spread),
                        item.End.Y - headLen * MathF.Sin(angle - spread));
                    var p2 = new SKPoint(
                        item.End.X - headLen * MathF.Cos(angle + spread),
                        item.End.Y - headLen * MathF.Sin(angle + spread));
                    using var fill = new SKPaint { Color = item.Color, Style = SKPaintStyle.Fill, IsAntialias = true };
                    using var path = new SKPath();
                    path.MoveTo(item.End);
                    path.LineTo(p1);
                    path.LineTo(p2);
                    path.Close();
                    canvas.DrawPath(path, fill);
                }
                break;
            }
            case ToolKind.Brush:
            {
                if (item.Points.Count < 2) break;
                using var paint = new SKPaint
                {
                    Color = item.Color,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = item.StrokeWidth,
                    StrokeCap = SKStrokeCap.Round,
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true
                };
                using var path = new SKPath();
                path.MoveTo(item.Points[0]);
                for (var i = 1; i < item.Points.Count; i++) path.LineTo(item.Points[i]);
                canvas.DrawPath(path, paint);
                break;
            }
            case ToolKind.Mosaic:
            {
                var rect = NormalizeRect(item.Start, item.End);
                ApplyMosaic(canvas, surface, rect, Math.Max(8, (int)(item.StrokeWidth * 3)));
                break;
            }
            case ToolKind.Blur:
            {
                var rect = NormalizeRect(item.Start, item.End);
                ApplyBlur(canvas, surface, rect, Math.Max(6f, item.StrokeWidth * 2.5f));
                break;
            }
            case ToolKind.Text:
            {
                if (string.IsNullOrWhiteSpace(item.Text)) break;
                using var paint = new SKPaint
                {
                    Color = item.Color,
                    TextSize = Math.Max(16f, item.StrokeWidth * 6f),
                    IsAntialias = true,
                    FakeBoldText = true
                };
                canvas.DrawText(item.Text, item.Start.X, item.Start.Y, paint);
                break;
            }
        }
    }

    private static SKRect NormalizeRect(SKPoint a, SKPoint b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    private static void ApplyMosaic(SKCanvas canvas, SKBitmap surface, SKRect rect, int blockSize)
    {
        var left = Math.Clamp((int)rect.Left, 0, surface.Width);
        var top = Math.Clamp((int)rect.Top, 0, surface.Height);
        var right = Math.Clamp((int)rect.Right, 0, surface.Width);
        var bottom = Math.Clamp((int)rect.Bottom, 0, surface.Height);
        if (right - left < 2 || bottom - top < 2) return;

        using var fill = new SKPaint { Style = SKPaintStyle.Fill };
        for (var y = top; y < bottom; y += blockSize)
        {
            for (var x = left; x < right; x += blockSize)
            {
                var sx = Math.Min(x + blockSize / 2, surface.Width - 1);
                var sy = Math.Min(y + blockSize / 2, surface.Height - 1);
                fill.Color = surface.GetPixel(sx, sy);
                canvas.DrawRect(x, y, Math.Min(blockSize, right - x), Math.Min(blockSize, bottom - y), fill);
            }
        }
    }

    private static void ApplyBlur(SKCanvas canvas, SKBitmap surface, SKRect rect, float sigma)
    {
        var left = Math.Clamp((int)rect.Left, 0, surface.Width);
        var top = Math.Clamp((int)rect.Top, 0, surface.Height);
        var right = Math.Clamp((int)rect.Right, left, surface.Width);
        var bottom = Math.Clamp((int)rect.Bottom, top, surface.Height);
        if (right - left < 2 || bottom - top < 2) return;

        var iRect = new SKRectI(left, top, right, bottom);
        using var subset = new SKBitmap();
        if (!surface.ExtractSubset(subset, iRect)) return;

        canvas.Save();
        canvas.ClipRect(rect);
        using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma, sigma) };
        canvas.DrawBitmap(subset, iRect.Left, iRect.Top, paint);
        canvas.Restore();
    }

    public void Dispose()
    {
        _baseBitmap?.Dispose();
        _baseBitmap = null;
    }
}
