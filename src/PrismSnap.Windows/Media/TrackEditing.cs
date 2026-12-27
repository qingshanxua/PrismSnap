using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static PrismSnap.MovieTools;

namespace PrismSnap;

public partial class TimelineWindow
{
    // Coordinates on these lanes always refer to source time. Title cards add output
    // time without moving any handles. Only a completed drag changes the project.
    enum Lane { Trim, Cut, Zoom, Mark, Title, Draft }
    enum Grip { Left, Body, Right }
    sealed record Segment(Lane Kind,int Index,double A,double B,int Row,string Label)
    {
        public bool IsCard=>Kind==Lane.Title||Kind==Lane.Draft;
    }
    sealed record DragSpan(Segment Original, Grip Handle, double At, double LastPosition);
    readonly List<(Segment Span,Rect Box)> hitSpans=new();
    readonly LinkedList<(MovieProject Before,string After)> trackHistory=new();
    DragSpan? trackDrag;
    Segment? candidate;
    bool scrubbing;
    double viewFrom,viewScale=1;
    const double LaneHeight=19;
    Line? needle;
    double Unit=>Math.Min(media.Duration,media.Width>0?1/Math.Max(1,media.Cadence):.001);
    double TimeWidth=>media.Duration/viewScale;
    double TrackWidth=>Math.Max(1,Tracks.ActualWidth);
    double TimePoint(double x)=>Math.Clamp(viewFrom+x*TimeWidth/TrackWidth,0,media.Duration);
    double XPoint(double t)=>(t-viewFrom)*TrackWidth/Math.Max(.000001,TimeWidth);

    static Brush Paint(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    static double ToSec(TextBox field,double orValue)=>double.TryParse(field.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out double d)&&double.IsFinite(d)&&d>=0?d:orValue;
    Segment TrimSpan=>new(Lane.Trim,0,Math.Min(media.Duration,ToSec(In,0)),Math.Min(media.Duration,ToSec(Out,media.Duration)),0,"保留范围");
    List<Segment> ProjectSegments()
    {
        var result=new List<Segment>{TrimSpan};
        for(int i=0;i<cuts.Count;i++)result.Add(new(Lane.Cut,i,cuts[i].Start,cuts[i].End,1,"剪切 "+(i+1)));
        for(int i=0;i<zooms.Count;i++)result.Add(new(Lane.Zoom,i,zooms[i].Start,zooms[i].End,2,$"{zooms[i].Factor:0.#}×"));
        // Pack concurrent overlays on separate sublanes. Very dense projects
        // retain a list of all layers in the right-hand inspector.
        var ends=new double[4];
        foreach(int i in Enumerable.Range(0,layers.Count).OrderBy(i=>layers[i].Start)){
            var layer=layers[i];
            int r=Array.FindIndex(ends,end=>end<=layer.Start);
            if(r<0)r=Array.IndexOf(ends,ends.Min());
            ends[r]=layer.End;
            result.Add(new(Lane.Mark,i,layer.Start,layer.End,3+r,"图层 "+(i+1)));
        }
        int titleRow=4+Math.Max(0,Array.FindLastIndex(ends,end=>end>0));
        for(int i=0;i<slides.Count;i++)result.Add(new(Lane.Title,i,slides[i].At,slides[i].At,titleRow,slides[i].Heading));
        if(UseCard.IsChecked==true){
            var at=ToSec(CardAt,-1);
            if(at>=0&&at<=media.Duration)result.Add(new(Lane.Draft,0,at,at,titleRow,Heading.Text));
        }
        return result;
    }

    void InstallTracks()
    {
        In.TextChanged+=(_,_)=>UpdateTracks();Out.TextChanged+=(_,_)=>UpdateTracks();
        Heading.TextChanged+=(_,_)=>UpdateTracks();
        Tracks.MouseLeftButtonDown+=(_,e)=>{
            if(media.Duration<=0||loading||rendering!=null)return;
            var p=e.GetPosition(Tracks);
            var hit=HitSegment(p);
            if(e.ClickCount>1&&hit is {} edit){InspectSpan(edit.Span,true);e.Handled=true;return;}
            Pause();Tracks.Focus();
            if(hit is {} h)StartTrack(h.Span,h.Handle,TimePoint(p.X));
            else {scrubbing=true;Position.Value=TimePoint(p.X);}
            Tracks.CaptureMouse();e.Handled=true;
        };
        Tracks.MouseMove+=(_,e)=>{
            var p=e.GetPosition(Tracks);
            if(trackDrag!=null){PreviewTrack(TimePoint(p.X),Keyboard.Modifiers!=ModifierKeys.Control);return;}
            if(scrubbing){Position.Value=TimePoint(p.X);return;}
            var h=HitSegment(p);
            Tracks.Cursor=h==null?Cursors.Hand:h.Value.Handle==Grip.Body?Cursors.SizeAll:Cursors.SizeWE;
            Tracks.ToolTip=h==null?"单击定位，Ctrl + 滚轮缩放时间轴，Shift + 滚轮平移":$"{h.Value.Span.Label}    {N(h.Value.Span.A)} s"+(h.Value.Span.IsCard?"":$" – {N(h.Value.Span.B)} s")+"\n拖动调整，双击编辑，右键更多操作";
        };
        Tracks.MouseLeftButtonUp+=(_,e)=>{
            if(trackDrag!=null)FinishTrack(true);
            scrubbing=false;Tracks.ReleaseMouseCapture();e.Handled=true;
        };
        Tracks.LostMouseCapture+=(_,_)=>{if(trackDrag!=null)FinishTrack(false);scrubbing=false;};
        Tracks.MouseRightButtonUp+=(_,e)=>{
            if(media.Duration<=0||loading||rendering!=null)return;
            if(trackDrag!=null){FinishTrack(false);Tracks.ReleaseMouseCapture();return;}
            var p=e.GetPosition(Tracks);var h=HitSegment(p);Pause();
            var menu=new ContextMenu();
            void Add(string title,Action act,bool enabled=true){
                var entry=new MenuItem{Header=title,IsEnabled=enabled,Padding=new Thickness(11,6,16,6)};
                entry.Click+=(_,_)=>{try{act();}catch(Exception ex){Info.Text=ex.GetBaseException().Message;}};
                menu.Items.Add(entry);
            }
            if(h is {} hit){
                var s=hit.Span;
                Add("转到起点",()=>Position.Value=s.A);
                if(!s.IsCard)Add("转到终点",()=>Position.Value=s.B);
                Add("编辑    "+s.Label,()=>InspectSpan(s,true));
                Add(s.Kind==Lane.Trim?"恢复完整范围":s.Kind==Lane.Cut?"撤销剪切":"删除    "+s.Label,()=>RemoveTrack(s));
                menu.Items.Add(new Separator());
            }
            Add("从这里剪切…    X",()=>{Position.Value=TimePoint(p.X);DurationDialog();});
            Add("撤销轨道操作    Ctrl+Z",()=>UndoTrack(),trackHistory.Count>0);
            Add("显示完整时间轴",()=>ChangeView(1,0),viewScale>1);
            menu.IsOpen=true;e.Handled=true;
        };
        Tracks.PreviewMouseWheel+=(_,e)=>{
            if(media.Duration<=0||trackDrag!=null)return;
            if(Keyboard.Modifiers==ModifierKeys.Control)ChangeView(viewScale*(e.Delta>0?1.5:2d/3),e.GetPosition(Tracks).X);
            else if(Keyboard.Modifiers==ModifierKeys.Shift){viewFrom=Math.Clamp(viewFrom-Math.Sign(e.Delta)*TimeWidth/4,0,Math.Max(0,media.Duration-TimeWidth));UpdateTracks();}
            else StepFrame(e.Delta<0?1:-1);
            e.Handled=true;
        };
    }
    void ChangeView(double scale,double anchor)
    {
        double t=TimePoint(anchor);
        viewScale=Math.Clamp(scale,1,Math.Max(1,Math.Min(1000,media.Duration/Math.Max(.05,Unit*3))));
        viewFrom=Math.Clamp(t-anchor*TimeWidth/TrackWidth,0,Math.Max(0,media.Duration-TimeWidth));
        UpdateTracks();
        Info.Text=$"时间轴    {viewScale:0.##}×     {N(viewFrom)} – {N(viewFrom+TimeWidth)} s    ·    Shift + 滚轮平移，右键恢复全片";
    }
    (Segment Span,Grip Handle)? HitSegment(Point p)
    {
        for(int i=hitSpans.Count-1;i>=0;i--){
            var (s,box)=hitSpans[i];
            if(!box.Contains(p))continue;
            double edge=Math.Min(7,box.Width*.28);
            if(!s.IsCard&&Math.Abs(p.X-XPoint(s.A))<=edge)return (s,Grip.Left);
            if(!s.IsCard&&Math.Abs(p.X-XPoint(s.B))<=edge)return (s,Grip.Right);
            if(s.Kind!=Lane.Trim)return (s,Grip.Body);
        }
        return null;
    }
    void UpdateTracks()
    {
        Tracks.Children.Clear();TrackLabels.Children.Clear();hitSpans.Clear();needle=null;
        if(media.Duration<=0||Tracks.ActualWidth<=0)return;
        var segments=ProjectSegments();
        int endRow=Math.Max(4,segments.Where(s=>s.Kind==Lane.Mark).Select(s=>s.Row+1).DefaultIfEmpty(4).Max());
        double height=LaneHeight*(endRow+1);
        if(Math.Abs(Tracks.Height-height)>.1)Tracks.Height=height;
        void Place(FrameworkElement o,double x,double y){Canvas.SetLeft(o,x);Canvas.SetTop(o,y);o.IsHitTestVisible=false;Tracks.Children.Add(o);}
        void Band(double x,double y,double w,double h,string color,double radius=0){
            if(w>.01)Place(new Rectangle{Width=w,Height=h,Fill=Paint(color),RadiusX=radius,RadiusY=radius},x,y);
        }
        for(int i=0;i<=endRow;i++){
            var label=new TextBlock{Text=i switch{0=>"范围",1=>"剪切",2=>"缩放",3=>"标注",_=>i==endRow?"标题":""},Foreground=Paint("#526C80"),FontSize=11,Height=LaneHeight,VerticalAlignment=VerticalAlignment.Center};
            TrackLabels.Children.Add(label);
            Band(0,i*LaneHeight,TrackWidth,LaneHeight-2,i==0?"#E1E7EF":"#F0F4F8",3);
        }
        for(int i=1;i<8;i++)Band(Math.Round(TrackWidth*i/8),0,1,height-1,"#DBE4EC");
        foreach(var original in segments){
            var s=candidate!=null&&candidate.Kind==original.Kind&&candidate.Index==original.Index?candidate:original;
            double l=XPoint(s.A),r=XPoint(s.B),y=LaneHeight*s.Row;
            if(s.IsCard){l-=6;r+=6;}
            if(l>TrackWidth||r<0||r<l)continue;
            double x=Math.Clamp(l,0,TrackWidth),w=Math.Clamp(r,0,TrackWidth)-x;
            var fill=s.Kind switch{Lane.Trim=>"#C6E0F8",Lane.Cut=>"#7C8999",Lane.Zoom=>"#F7C350",Lane.Mark=>"#35BC9A",Lane.Draft=>"#7868CC",_=>"#8372D8"};
            if(s.Kind==Lane.Trim){Band(0,y,x,17,"#7C8999",2);Band(x+w,y,TrackWidth-x-w,17,"#7C8999",2);}
            Band(x,y,Math.Max(3,w),17,fill,3);
            var fg=s.Kind==Lane.Zoom?"#51370C":s.Kind==Lane.Trim?"#194876":s.Kind==Lane.Mark?"#042F28":"#FFFFFF";
            if(w>46){
                string caption=s.Kind==Lane.Trim?$"{N(s.A)} s   –   {N(s.B)} s":s.Label;
                var tag=new TextBlock{Text=caption,Width=w-17,FontSize=11,Foreground=Paint(fg),TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center};
                Place(s.IsCard?UserContent.Keep(tag):tag,x+8,y);
            }
            if(!s.IsCard){
                if(l>=0)Band(l+2,y+3,2,11,fg,1);
                if(r<=TrackWidth)Band(r-4,y+3,2,11,fg,1);
            }
            hitSpans.Add((s,new Rect(x,y,Math.Max(6,w),18)));
        }
        needle=new Line{Stroke=Paint("#ED543E"),StrokeThickness=1.6,Y1=0,Y2=height-1,IsHitTestVisible=false};
        Tracks.Children.Add(needle);MoveNeedle();
    }
    void MoveNeedle()
    {
        if(needle==null||media.Duration<=0)return;
        var x=XPoint(Position.Value);
        needle.X1=needle.X2=Math.Round(x)+.5;
    }
    void StartTrack(Segment s,Grip handle,double at)
    {
        Pause();trackDrag=new(s,handle,at,Position.Value);candidate=s;
    }
    Segment Constrain(DragSpan drag,double at,bool snap)
    {
        var s=drag.Original;
        double left=0,right=media.Duration;
        double Step(double t)=>snap&&media.Width>0?OnBoundary(t):t;
        double delta=at-drag.At;
        if(s.IsCard){
            double point=Math.Clamp(Step(s.A+delta),0,media.Duration);
            return s with{A=point,B=point};
        }
        if(s.Kind is Lane.Cut or Lane.Zoom){
            foreach(var other in ProjectSegments().Where(o=>o.Kind==s.Kind&&o.Index!=s.Index)){
                if(other.B<=s.A)left=Math.Max(left,other.B);
                if(other.A>=s.B)right=Math.Min(right,other.A);
            }
        }
        double len=s.B-s.A;
        if(len<=0||right-left<len-.00001)return s;
        double min=Math.Min(Unit,len);
        if(drag.Handle==Grip.Left)return s with{A=Math.Clamp(Step(s.A+delta),left,Math.Max(left,s.B-min))};
        if(drag.Handle==Grip.Right)return s with{B=Math.Clamp(Step(s.B+delta),Math.Min(s.A+min,right),right)};
        var a=Math.Clamp(Step(s.A+delta),left,Math.Max(left,right-len));
        return s with{A=a,B=Math.Min(a+len,right)};
    }
    void PreviewTrack(double at,bool snap)
    {
        if(trackDrag==null)return;
        candidate=Constrain(trackDrag,at,snap);
        Position.Value=trackDrag.Handle==Grip.Right?candidate.B:candidate.A;
        Info.Text=$"{candidate.Label}    {N(candidate.A)} s"+(candidate.IsCard?"":$" – {N(candidate.B)} s     ·    {N(candidate.B-candidate.A)} s")+"     Esc 取消";
        UpdateTracks();
    }
    (MovieProject?,string) CaptureTrack()
    {
        try{var state=Collect();return (state,SnapshotText());}
        catch{return (null,"");}
    }
    void TrackChange(Action change)
    {
        var (before,key)=CaptureTrack();change();UpdateTime();UpdateTracks();
        if(before==null)return;
        var (_,after)=CaptureTrack();
        if(key==after||after=="")return;
        trackHistory.AddLast((before,after));
        while(trackHistory.Count>25)trackHistory.RemoveFirst();
    }
    bool UndoTrack()
    {
        if(trackHistory.Last is not {} last)return false;
        if(last.Value.After!=CaptureTrack().Item2){trackHistory.Clear();return false;}
        var was=Position.Value;Restore(last.Value.Before);trackHistory.RemoveLast();Position.Value=was;
        Info.Text="已撤销上一次轨道编辑。";return true;
    }
    void FinishTrack(bool commit)
    {
        if(trackDrag is not {} drag||candidate is not {} s)return;
        trackDrag=null;candidate=null;
        if(!commit){Position.Value=drag.LastPosition;Info.Text="已取消轨道编辑。";UpdateTracks();return;}
        if(s==drag.Original){
            Position.Value=drag.Handle==Grip.Right?s.B:s.A;UpdateTracks();return;
        }
        TrackChange(()=>{
            switch(s.Kind){
                case Lane.Trim:In.Text=N(s.A);Out.Text=N(s.B);break;
                case Lane.Cut:cuts[s.Index]=new(s.A,s.B);RefreshSpans();break;
                case Lane.Zoom:zooms[s.Index]=zooms[s.Index] with{Start=s.A,End=s.B};RefreshSpans();break;
                case Lane.Mark:layers[s.Index]=(layers[s.Index].Item,s.A,s.B);RefreshMarks();break;
                case Lane.Title:slides[s.Index]=slides[s.Index] with{At=s.A};RefreshCards();break;
                case Lane.Draft:CardAt.Text=N(s.A);break;
            }
        });
        Info.Text=$"已更新{s.Label}    {N(s.A)} s"+(s.IsCard?"":$" – {N(s.B)} s")+"    ·    Ctrl+Z 撤销";
    }
    void RemoveTrack(Segment s)
    {
        TrackChange(()=>{
            switch(s.Kind){
                case Lane.Trim:In.Text="0";Out.Text=N(media.Duration);break;
                case Lane.Cut:cuts.RemoveAt(s.Index);RefreshSpans();break;
                case Lane.Zoom:zooms.RemoveAt(s.Index);if(zooms.Count==0)Zoom.Value=1;RefreshSpans();break;
                case Lane.Mark:Ink.Children.Remove(layers[s.Index].Item);layers.RemoveAt(s.Index);RefreshMarks();break;
                case Lane.Title:slides.RemoveAt(s.Index);RefreshCards();break;
                case Lane.Draft:UseCard.IsChecked=false;break;
            }
        });
        Info.Text="已更新轨道。Ctrl+Z 可撤销。";
    }
    void InspectSpan(Segment s,bool focus)
    {
        Pause();Position.Value=s.A;
        switch(s.Kind){
            case Lane.Trim:In.BringIntoView();if(focus)In.Focus();break;
            case Lane.Cut:case Lane.Zoom:
                object tag=s.Kind==Lane.Cut?cuts[s.Index]:zooms[s.Index];
                DeletePart.IsExpanded=true;Edits.SelectedItem=Edits.Items.OfType<ListBoxItem>().FirstOrDefault(l=>Equals(l.Tag,tag));Edits.BringIntoView();break;
            case Lane.Mark:MarkPanel.IsExpanded=true;Objects.SelectedIndex=s.Index;Objects.BringIntoView();break;
            case Lane.Title:CardPanel.IsExpanded=true;TitlesList.SelectedIndex=s.Index;if(focus)EditTitle(this,null);CardPanel.BringIntoView();break;
            case Lane.Draft:CardPanel.IsExpanded=true;Heading.BringIntoView();if(focus)Heading.Focus();break;
        }
    }
    (double Left,double Right) AvailableCut(double t)
    {
        var bounds=TrimSpan;
        if(t<bounds.A||t>bounds.B||cuts.Any(x=>x.Start<t&&t<x.End))return(0,0);
        double start=cuts.Where(x=>x.End<=t).Select(x=>x.End).Append(bounds.A).Max();
        double end=cuts.Where(x=>x.Start>=t).Select(x=>x.Start).Append(bounds.B).Min();
        var previous=cuts.Sum(c=>Math.Max(0,Math.Min(bounds.B,c.End)-Math.Max(bounds.A,c.Start)));
        double room=Math.Max(0,bounds.B-bounds.A-previous-Unit);
        return(Math.Min(room,t-start),Math.Min(room,end-t));
    }
    bool CommitDuration(double t,double len,bool backwards)
    {
        var span=AvailableCut(t);var max=backwards?span.Left:span.Right;
        if(!double.IsFinite(len)||len<Unit*.9999||len>max+.0000005){
            Info.Text="时长至少为一帧，请保留一帧原始内容，并避开已剪掉的区间。";return false;
        }
        len=Math.Min(max,len);
        return AddDuration(backwards?t-len:t,len);
    }
    Action<Window>? DurationOpened {get;set;}
    internal void DurationDialog()
    {
        Pause();
        var t=Position.Value;
        var available=AvailableCut(t);
        if(Math.Max(available.Left,available.Right)<Unit*.9999){Info.Text="请把播放头移到保留范围中尚未剪切的位置，至少保留一帧。";return;}
        var w=new Window{Title="按时长剪切",Width=404,SizeToContent=SizeToContent.Height,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily,Background=Background};
        var body=new StackPanel{Margin=new Thickness(22)};
        body.Children.Add(new TextBlock{Text=$"播放头    {N(t)} 秒",FontSize=17,FontWeight=FontWeights.SemiBold});
        var direction=new ComboBox{MinHeight=32,Margin=new Thickness(0,14,0,0)};
        direction.Items.Add(new ComboBoxItem{Content="向后剪切    从播放头开始",IsEnabled=available.Right>=Unit*.9999});
        direction.Items.Add(new ComboBoxItem{Content="反向剪切    在播放头结束",IsEnabled=available.Left>=Unit*.9999});
        direction.SelectedIndex=available.Right>=Unit*.9999?0:1;
        var range=new DockPanel{Margin=new Thickness(0,12,0,8)};
        var edge=new Button{Padding=new Thickness(12,5,12,5),Margin=new Thickness(10,0,0,0)};
        DockPanel.SetDock(edge,Dock.Right);range.Children.Add(edge);
        var input=new TextBox{MinHeight=32,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="时长，单位为秒"};
        range.Children.Add(input);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Paint("#455C72"),MinHeight=44};
        body.Children.Add(direction);body.Children.Add(range);body.Children.Add(hint);
        var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var cancel=new Button{Content="取消",IsCancel=true,Padding=new Thickness(16,7,16,7),Margin=new Thickness(0,0,8,0)};
        var ok=new Button{Content="添加剪切段",IsDefault=true,Tag="primary",Padding=new Thickness(18,7,18,7)};
        double MaxLength()=>direction.SelectedIndex==1?available.Left:available.Right;
        void Preview(){
            var max=MaxLength();bool reverse=direction.SelectedIndex==1;
            edge.Content=reverse?"到前一边界":"到后一边界";
            double len=ToSec(input,-1);
            bool valid=len>=Unit*.9999&&len<=max+.0000005;
            ok.IsEnabled=valid;
            hint.Text=(valid?$"剪掉 {N(reverse?t-len:t)} 至 {N(reverse?t:t+len)} 秒":"输入秒数，最短一帧")+Environment.NewLine+$"当前上限 {N(max)} 秒，剪切后可继续拖动调整。";
        }
        input.TextChanged+=(_,_)=>Preview();input.Text=N(Math.Min(2,MaxLength()));
        edge.Click+=(_,_)=>input.Text=N(MaxLength());
        direction.SelectionChanged+=(_,_)=>{if(ToSec(input,0)>MaxLength())input.Text=N(MaxLength());Preview();};
        ok.Click+=(_,_)=>{
            if(CommitDuration(t,ToSec(input,-1),direction.SelectedIndex==1))w.DialogResult=true;
            else hint.Text=Info.Text;
        };
        bottom.Children.Add(cancel);bottom.Children.Add(ok);body.Children.Add(bottom);w.Content=body;
        if(DurationOpened!=null){w.Opacity=0;w.ShowActivated=false;w.ShowInTaskbar=false;}
        w.Loaded+=(_,_)=>{input.Focus();input.SelectAll();DurationOpened?.Invoke(w);};w.ShowDialog();
    }
    bool AddDuration(double from,double seconds)
    {
        int previous=cuts.Count;
        TrackChange(()=>{First.Text=N(from);Second.Text=N(from+seconds);DeletePart.IsExpanded=true;AddSpan(new Button{Tag="cut"},new RoutedEventArgs());});
        return cuts.Count==previous+1;
    }
}
