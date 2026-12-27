using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    private static Pen Stroke(Brush brush, double width) => new(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    private static Rect Bounds(List<Point> p)
    {
        var r = new Rect(p[0], p[0]);
        foreach (var v in p) r.Union(v);
        return r;
    }
    private static StreamGeometry PathGeometry(IList<Point> path, bool closed = true)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(path[0], closed, closed);
            for (int i = 1; i < path.Count; i++) g.LineTo(path[i], true, false);
        }
        shape.Freeze(); return shape;
    }
    private static void Arrow(DrawingContext dc, Point from, Point end, Pen pen)
    {
        Vector dir = end - from;
        if (dir.Length < .3) return;
        var len = Math.Min(Math.Max(12, pen.Thickness * 4.5), dir.Length * .65);
        dir.Normalize();
        var wing = new Vector(-dir.Y, dir.X) * len * .46;
        Point b = end - dir * len;
        dc.DrawLine(pen, from, end - dir * len * .68);
        dc.DrawGeometry(pen.Brush, null, PathGeometry(new[] { end, b + wing, end - dir * len * .74, b - wing }));
    }
    private static FormattedText Type(Mark m, Brush b, string? text = null, double? px = null)
    {
        var face = new Typeface(new FontFamily(m.Kind == "emoji" ? "Segoe UI Emoji" : m.Font), m.Style.Italic?FontStyles.Italic:FontStyles.Normal, m.Bold && m.Kind != "emoji" ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
        var t=new FormattedText(text ?? m.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, px ?? m.Size, b, 1.0);
        if(m.Style.Underline||m.Style.Strike){var decorations=new TextDecorationCollection();if(m.Style.Underline)decorations.Add(TextDecorations.Underline[0]);if(m.Style.Strike)decorations.Add(TextDecorations.Strikethrough[0]);t.SetTextDecorations(decorations);}
        if(text==null&&m.Runs!=null)FormatRanges(t,m,px??m.Size);
        if((text??m.Text).Contains('\n')){
            double height=(px??m.Size)*m.Style.Leading;
            if(m.Runs!=null)foreach(var run in m.Runs)height=Math.Max(height,Math.Min(2048,(px??m.Size)*(run.Face.Scale??1))*m.Style.Leading);
            t.LineHeight=height;
            if(m.Kind is "text" or "callout"&&m.Style.Align!=0){
                t.MaxTextWidth=Math.Max(1,t.WidthIncludingTrailingWhitespace+.5);
                t.TextAlignment=TextAlign(m.Style.Align);
            }
        }
        return t;
    }
    private static Mark Relayout(Mark m)
    {
        if (m.Kind == "step")
        {
            var d = m.Size * (m.Text.Length >= 3 ? 2.4 : 1.8);
            Point c = Center(m.Box);
            return m with { A = new Point(c.X - d / 2, c.Y - d / 2), B = new Point(c.X + d / 2, c.Y + d / 2) };
        }
        if (m.Kind is not ("text" or "emoji" or "callout" or "curved" or "boxtext" or "ovaltext")) return m;
        if (m.Kind == "curved") return LayoutCurve(m);
        var t = Type(m, Brushes.Black);
        double pad = m.Kind == "callout" ? m.Size * .55 : m.Kind=="ovaltext"?m.Style.Padding+Math.Max(m.Size*.4,t.Width*.16):m.Kind=="boxtext"?m.Style.Padding:3;
        double w = t.WidthIncludingTrailingWhitespace + pad * 2;
        double h = t.Height + pad * 2;
        return m with { B = m.A + new Vector(w, h) };
    }
    private void DrawCore(DrawingContext dc, Mark m)
    {
        Brush b = Brush(m.Ink);
        Pen pen = StyledPen(b,m);
        Rect r = m.Box;
        Point mid = Center(r);
        Brush? fill = m.Solid ? MarkFill(m,b) : null;
        if(m.Style.SeparateColors&&m.Kind is "rect" or "ellipse" or "polygon")pen.Brush=Brush(m.Style.Border);
        dc.PushOpacity(m.Alpha);
        switch (m.Kind)
        {
            case "wave": DrawWave(dc,m,pen);break;
            case "boxtext": case "ovaltext":DrawTextFrame(dc,m,b);break;
            case "polyline": case "marker": case "pen":
            case "polygon":
            case "lasso":
            case "clone":
            case "eraser":
                if (m.Path is { Count: > 0 } points)
                {
                    if (m.Kind == "lasso") pen = new Pen(Accent, 1.6 / zoom) { DashStyle = DashStyles.Dash };
                    if (m.Kind is "clone" or "eraser") pen = Stroke(Brush("#8BFFFFFF"), m.Line * 4);
                    if (points.Count == 1) dc.DrawEllipse(pen.Brush, null, points[0], pen.Thickness / 2, pen.Thickness / 2);
                    else {
                        if(m.Kind=="marker"){pen.Thickness*=4;dc.PushOpacity(.4);}
                        bool close=m.Kind=="polygon"||m.Kind=="polyline"&&m.Style.Closed;
                        dc.DrawGeometry(close?fill:null,pen,m.Style.Smooth&&m.Kind is "pen" or "marker" or "polyline" or "polygon"?SmoothPath(points,close):PathGeometry(points,close));
                        if(m.Kind=="marker")dc.Pop();
                    }
                }
                break;
            case "arrow": Arrow(dc, m.A, m.B, pen); break;
            case "elbow":
                Point knee = new(m.A.X, m.B.Y);
                dc.DrawLine(pen, m.A, knee); Arrow(dc, knee, m.B, pen); break;
            case "bracket":
                Bracket(dc,m,pen);break;
            case "line": DrawLineHead(dc,m,pen); break;
            case "rect": dc.DrawRoundedRectangle(fill, pen, r,m.Style.Radius,m.Style.Radius); break;
            case "ellipse": dc.DrawEllipse(fill, pen, mid, r.Width * .5, r.Height * .5); break;
            case "highlight":
                HighlightArea(dc,m,b);break;
            case "text":
            case "emoji":
            case "callout":
                bool box = m.Kind == "callout" || m.Solid;
                double pad = m.Kind == "callout" ? m.Size * .55 : 3;
                if (box)
                {
                    dc.DrawRoundedRectangle(b, null, r, Math.Min(pad, 9), Math.Min(pad, 9));
                    if (m.Kind == "callout")
                    {
                        Point corner = r.BottomLeft;
                        dc.DrawGeometry(b, null, PathGeometry(new[] { corner + new Vector(pad, -1), corner + new Vector(pad, pad), corner + new Vector(2.4 * pad, -1) }));
                    }
                }
                Lettering(dc,m,Type(m,m.Style.SeparateColors?Brush(m.Style.Fore):box?Contrast(b):b), m.A + new Vector(pad, pad));
                break;
            case "curved": PaintCurve(dc,m,b);break;
            case "step":
                PaintNumber(dc,m,b);break;
            case "pointer":
                DrawIcon(dc,m,b);break;
            case "magnify":
                if (r.Width > 1 && r.Height > 1)
                {
                    var lens = new EllipseGeometry(r);
                    dc.PushClip(lens);
                    double k=m.Style.Magnification;
                    dc.DrawImage(source, new Rect(mid.X*(1-k),mid.Y*(1-k),W*k,H*k)); dc.Pop();
                    if(m.Style.LensGlow)dc.DrawGeometry(Brush("#30FFE135"),Stroke(Brush("#88FFCB31"),m.Line+7),lens);
                    dc.DrawGeometry(null, pen, lens);
                }
                break;
            case "image": if (m.Picture != null) dc.DrawImage(m.Picture, r); break;
            case "spotlight":
            case "softtrack":case "pixeltrack":PaintMovieMask(dc,m);break;
            case "mosaic":
            case "blur":
            case "crop":
                dc.DrawRectangle(Brush("#24136F63"), new Pen(Accent, 1.3 / zoom) { DashStyle = DashStyles.Dash }, r);
                break;
        }
        dc.Pop();
    }
    private static Brush Contrast(Brush b)
    {
        var c = ((SolidColorBrush)b).Color;
        return .299 * c.R + .587 * c.G + .114 * c.B > 165 ? Brush("#162432") : Brushes.White;
    }
    private static double Dist(Point a, Point b, Point p)
    {
        Vector v = b - a;
        if (v.LengthSquared == 0) return (p - a).Length;
        return (p - a - v * Math.Clamp(((p - a) * v) / v.LengthSquared, 0, 1)).Length;
    }
    private int Hit(Point target)
    {
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            var a = marks[i]; double d = Math.Max(5 / zoom, a.Line * .6+a.Style.Outline);
            Matrix local=ObjectMatrix(a);local.Invert();var p=local.Transform(target);
            var box = a.Box;
            if (!Rect.Inflate(box, d, d).Contains(p)) continue;
            if (a.Kind is "line" or "arrow" && Dist(a.A, a.B, p) > d * 1.5) continue;
            if (a.Kind == "pen" && a.Path is { Count: > 1 } path)
            {
                bool near = false;
                for (int j = 1; j < path.Count; j++) if (Dist(path[j - 1], path[j], p) <= d) { near = true; break; }
                if (!near) continue;
            }
            if (a.Kind == "rect" && !a.Solid && Rect.Inflate(box, -d, -d).Contains(p)) continue;
            if (a.Kind == "ellipse" && !a.Solid && box.Width > 0 && box.Height > 0)
            {
                var v = p - Center(box);
                if (Math.Abs(Math.Sqrt(Math.Pow(v.X * 2 / box.Width, 2) + Math.Pow(v.Y * 2 / box.Height, 2)) - 1) * Math.Min(box.Width, box.Height) > d * 2) continue;
            }
            return i;
        }
        return -1;
    }
    private static Mark Scale(Mark a, Vector d)
    {
        var r = a.Box;
        double sx = Math.Max(.03, (r.Width + d.X) / Math.Max(1, r.Width));
        double sy = Math.Max(.03, (r.Height + d.Y) / Math.Max(1, r.Height));
        if (UniformText(a))
            return Relayout(a with { Size = Math.Clamp(Math.Round(a.Size * Math.Max(sx, sy)), 5, 500) });
        Point Project(Point p) => new(r.X + (p.X - r.X) * sx, r.Y + (p.Y - r.Y) * sy);
        return a with { A = Project(a.A), B = Project(a.B), Path = a.Path?.Select(Project).ToList() };
    }
}

