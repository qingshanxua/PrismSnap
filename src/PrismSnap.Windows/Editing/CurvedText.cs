using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace PrismSnap;

public partial class Artboard
{
    private sealed partial record Appearance
    {
        public int Arc { get; init; } = 90;
    }

    // Shape the full line before bending its outline. This preserves kerning, combining
    // marks, connected scripts and continuous decorations. The cache follows the object
    // lifetime and is never written to a project.
    sealed record CurveShape(string Text,string Face,double Size,bool Bold,bool Italic,
                             bool Underline,bool Strike,int Angle,Geometry Path)
    {
        internal bool Matches(Mark m)=>Text==m.Text&&Face==m.Font&&Size==m.Size&&Bold==m.Bold&&
            Italic==m.Style.Italic&&Underline==m.Style.Underline&&Strike==m.Style.Strike&&Angle==m.Style.Arc;
    }
    static readonly ConditionalWeakTable<Mark,CurveShape> bentLines=new();
    static Geometry Bend(Mark m)
    {
        if(bentLines.TryGetValue(m,out var old)&&old.Matches(m))return old.Path;
        var type=Type(m,Brushes.Black,m.Text.ReplaceLineEndings(" "));
        var shape=type.BuildGeometry(new Point());
        if(m.Style.Arc!=0&&!shape.Bounds.IsEmpty)
        {
            var flat=shape.GetFlattenedPathGeometry(.08,ToleranceType.Absolute);
            var curve=new StreamGeometry{FillRule=flat.FillRule};
            double width=Math.Max(type.WidthIncludingTrailingWhitespace,1),center=type.Height/2;
            double sign=Math.Sign(m.Style.Arc);
            // Limit compression at the inner edge of very short labels.
            double radius=Math.Max(1.8*Math.Max(Math.Abs(flat.Bounds.Top-center),Math.Abs(flat.Bounds.Bottom-center)),
                width/Math.Abs(m.Style.Arc*Math.PI/180));
            double step=Math.Max(.5,Math.Sqrt(.4*radius));
            Point Warp(Point p)
            {
                double theta=(p.X-width/2)/radius;
                double r=radius-sign*(p.Y-center);
                return new Point(r*Math.Sin(theta),sign*(radius-r*Math.Cos(theta)));
            }
            using(var ctx=curve.Open()){
                foreach(var figure in flat.Figures){
                    var last=figure.StartPoint;
                    ctx.BeginFigure(Warp(last),figure.IsFilled,figure.IsClosed);
                    void To(Point point)
                    {
                        var d=point-last;
                        // A single straight segment may span a whole underline.
                        int count=Math.Max(1,(int)Math.Ceiling(Math.Abs(d.X)/step));
                        for(int i=1;i<=count;i++)ctx.LineTo(Warp(last+d*((double)i/count)),true,true);
                        last=point;
                    }
                    foreach(var part in figure.Segments){
                        if(part is LineSegment line)To(line.Point);
                        else if(part is PolyLineSegment poly)foreach(var pt in poly.Points)To(pt);
                    }
                    if(figure.IsClosed&&last!=figure.StartPoint)To(figure.StartPoint);
                }
            }
            shape=curve;
        }
        shape.Freeze();
        bentLines.AddOrUpdate(m,new(m.Text,m.Font,m.Size,m.Bold,m.Style.Italic,m.Style.Underline,m.Style.Strike,m.Style.Arc,shape));
        return shape;
    }
    static Mark LayoutCurve(Mark m)
    {
        Rect bounds=Bend(m).Bounds;
        double pad=3+m.Style.Outline;
        m=m with {B=m.A+new Vector(bounds.IsEmpty?m.Size:bounds.Width+2*pad,bounds.IsEmpty?m.Size:bounds.Height+2*pad)};
        return m;
    }
    static void PaintCurve(DrawingContext dc,Mark m,Brush ink)
    {
        var path=Bend(m);
        if(path.Bounds.IsEmpty)return;
        var delta=Center(m.Box)-Center(path.Bounds);
        dc.PushTransform(new TranslateTransform(delta.X,delta.Y));
        if(m.Style.Outline>0)dc.DrawGeometry(null,Stroke(Brush(m.Style.OutlineColor),m.Style.Outline*2),path);
        dc.DrawGeometry(m.Style.SeparateColors?Brush(m.Style.Fore):ink,null,path);
        dc.Pop();
    }
    static void Lettering(DrawingContext dc,Mark m,FormattedText text,Point origin)
    {
        if(m.Runs!=null&&RichType(m.Kind)){
            foreach(var part in m.Runs)
                if(part.Face.Paper is {} paper&&text.BuildHighlightGeometry(origin,part.At,part.Length) is {} area)
                    dc.DrawGeometry(Brush(paper),null,area);
        }
        if(m.Style.Outline>0)dc.DrawGeometry(null,Stroke(Brush(m.Style.OutlineColor),m.Style.Outline*2),text.BuildGeometry(origin));
        dc.DrawText(text,origin);
    }
}
