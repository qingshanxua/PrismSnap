using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PrismSnap;

public partial class Artboard
{
    // 0–7 clockwise from top left. 8 rotates. 9 and 10 edit line endpoints.
    int objectGrip=-1;
    static Matrix ObjectMatrix(Mark m)
    {
        var s=m.Style;Point center=Center(m.Box);
        var x=Matrix.Identity;
        if(s.MirrorX||s.MirrorY)x.ScaleAt(s.MirrorX?-1:1,s.MirrorY?-1:1,center.X,center.Y);
        if(s.Rotation!=0)x.RotateAt(s.Rotation,center.X,center.Y);
        return x;
    }
    static Rect VisualBox(Mark m)=>new MatrixTransform(ObjectMatrix(m)).TransformBounds(m.Box);
    static bool HasEnds(Mark m)=>m.Kind is "line" or "arrow" or "wave" or "elbow";
    static bool UniformText(Mark m)=>m.Kind is "text" or "step" or "callout" or "emoji" or "curved" or "boxtext" or "ovaltext";
    IEnumerable<(int Index,Point Position)> ObjectHandles(Mark m)
    {
        var matrix=ObjectMatrix(m);
        var corners=Corners(m.Box);
        if(HasEnds(m)){
            yield return (9,matrix.Transform(m.A));yield return (10,matrix.Transform(m.B));
        }else{
            for(int i=0;i<8;i++){
                if(i%2==1&&(UniformText(m)||Math.Min(m.Box.Width,m.Box.Height)*zoom<29))continue;
                yield return (i,matrix.Transform(corners[i]));
            }
        }
        yield return (8,matrix.Transform(corners[1]-new Vector(0,23/zoom)));
    }
    int ObjectHandle(Point point)
    {
        if(Active is not {} a)return -1;
        int result=-1;double dist=7.6/zoom;
        foreach(var (key,pos) in ObjectHandles(a)){
            var d=(point-pos).Length;
            if(d<=dist){result=key;dist=d;}
        }
        return result;
    }
    Cursor ObjectCursor(Point p)
    {
        int i=ObjectHandle(p);
        if(i<0||Active is not {} a)return Hit(p)>=0?Cursors.SizeAll:Cursors.Cross;
        if(i>=8)return i==8?Cursors.Hand:Cursors.Cross;
        var dir=ObjectMatrix(a).Transform(Corners(new Rect(-1,-1,2,2))[i]-new Point());
        int octant=(int)Math.Round(Math.Atan2(dir.Y,dir.X)*4/Math.PI);
        return ((octant%4+4)%4) switch{0=>Cursors.SizeWE,1=>Cursors.SizeNWSE,2=>Cursors.SizeNS,_=>Cursors.SizeNESW};
    }
    void ObjectGuide(DrawingContext dc,Mark m,bool active)
    {
        double px=1/zoom;
        var matrix=ObjectMatrix(m);
        var border=Brush("#008776");
        var corners=Corners(m.Box);
        var contour=PathGeometry(new[]{matrix.Transform(corners[0]),matrix.Transform(corners[2]),matrix.Transform(corners[4]),matrix.Transform(corners[6])});
        dc.DrawGeometry(null,new Pen(Brushes.White,2*px),contour);
        dc.DrawGeometry(null,new Pen(border,1.15*px){DashStyle=DashStyles.Dash},contour);
        if(!active)return;
        foreach(var (index,pos) in ObjectHandles(m)){
            if(index==8){
                dc.DrawLine(new Pen(border,1.3*px),matrix.Transform(corners[1]),pos);
                dc.DrawEllipse(border,new Pen(Brushes.White,1.3*px),pos,5.6*px,5.6*px);
                dc.DrawEllipse(Brushes.White,null,pos,1.7*px,1.7*px);
            }else if(index>8)dc.DrawEllipse(Brushes.White,new Pen(border,1.45*px),pos,4.1*px,4.1*px);
            else dc.DrawRoundedRectangle(Brushes.White,new Pen(border,1.3*px),new Rect(pos.X-3.3*px,pos.Y-3.3*px,6.6*px,6.6*px),px,px);
        }
    }
    static Mark DragObject(Mark m,int grip,Point start,Point target,bool snap)
    {
        var delta=target-start;
        if(grip<0)return m.Translate(delta);
        var center=Center(m.Box);
        if(grip==8){
            if((start-center).Length<.01||(target-center).Length<.01)return m;
            var degrees=m.Style.Rotation+Vector.AngleBetween(start-center,target-center);
            var angle=(int)(snap?Math.Round(degrees/15)*15:Math.Round(degrees));
            return m with{Style=m.Style with{Rotation=angle%360}};
        }
        var matrix=ObjectMatrix(m);var inverse=matrix;inverse.Invert();
        Vector local=inverse.Transform(delta);
        if(grip is 9 or 10){
            Point fixedEnd=matrix.Transform(grip==9?m.B:m.A);
            var tip=matrix.Transform(grip==9?m.A:m.B)+delta;
            if(snap){
                Vector v=tip-fixedEnd;
                double theta=Math.Round(Math.Atan2(v.Y,v.X)*4/Math.PI)*Math.PI/4;
                tip=fixedEnd+new Vector(Math.Cos(theta),Math.Sin(theta))*v.Length;
            }
            // A line rotates about its changing midpoint. Apply the inverse linear
            // part around the NEW center so the untouched end stays at fixedEnd.
            var half=inverse.Transform((tip-fixedEnd)*.5);
            var c=fixedEnd+(tip-fixedEnd)*.5;
            return grip==9?m with{A=c+half,B=c-half}:m with{A=c-half,B=c+half};
        }
        int dx=grip is 0 or 6 or 7?-1:grip is 2 or 3 or 4?1:0;
        int dy=grip is 0 or 1 or 2?-1:grip is 4 or 5 or 6?1:0;
        var box=m.Box;
        var change=new Vector(dx*local.X,dy*local.Y);
        if(UniformText(m)||snap){
            var axis=new Vector(dx==0?0:box.Width,dy==0?0:box.Height);
            double factor=(axis*change)/Math.Max(1,axis.LengthSquared);
            change=new Vector(box.Width*factor,box.Height*factor);
        }
        int opposite=(grip+4)%8;
        Point anchor=matrix.Transform(Corners(box)[opposite]);
        var resized=Scale(m,change);
        Point shifted=ObjectMatrix(resized).Transform(Corners(resized.Box)[opposite]);
        return resized.Translate(anchor-shifted);
    }
    Mark LiveMark(int index)
    {
        var item=marks[index];
        if(draft==null||tool!="move")return item;
        if(index==picked)return draft;
        if(objectGrip<0&&groupSelection.Contains(index)&&Active is {} a)return item.Translate(draft.A-a.A);
        return item;
    }
}
