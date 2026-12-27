using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PrismSnap;

public sealed partial class Pinned
{
    internal static Func<Window,BitmapSource,string?>? SavePinFile;
    internal static Action<string,BitmapSource>? WritePinFile;
    internal static Func<BitmapSource,BitmapSource>? Straighten=null;
    internal static Func<IReadOnlyList<BitmapSource>,bool,BitmapSource>? Combine=null;
    internal static Action<string>? OpenLocation;
    internal static Func<Window,string,string,string?>? TextPrompt;
    internal static Action<BitmapSource>? OpenAnother;
    string? outputPath;
    private sealed record PinState(BitmapSource Base,Rect Source,Rect Area,Mark[] Layers,Rect[] Crops);
    readonly LinkedList<PinState> earlier=new();
    readonly Stack<PinState> later=new();
    int activeMark=-1;
    bool moveObject;
    Point pickFrom;
    Mark? movingMark;
    private PinState State()=>new(image,frame,canvas,marks.ToArray(),crops.ToArray());
    private void PushEdit()
    {
        earlier.AddLast(State());later.Clear();undone.Clear();
        // Retain independent images only on destructive transformations. Vector edits
        // otherwise share the same immutable image and previously drawn marks.
        while(earlier.Count>64||earlier.Count>1&&earlier.Select(x=>x.Base).Distinct().Sum(x=>(long)x.PixelWidth*x.PixelHeight)>54000000)
            earlier.RemoveFirst();
        saved=false;dirty=true;
    }
    private void Recover(PinState s)
    {
        canvas=s.Area;frame=s.Source;image=s.Base;
        marks.Clear();marks.AddRange(s.Layers);crops.Clear();cropRedo.Clear();
        foreach(var crop in s.Crops.Reverse())crops.Push(crop);
        activeMark=-1;ClearSelection();saved=false;dirty=true;
        Zoom(zoom>0?zoom:1/Dpi,default,true);UpdateDrawing();
    }
    private bool Rewind(bool forward)
    {
        if(forward){
            if(!later.TryPop(out var state))return false;
            earlier.AddLast(State());Recover(state);return true;
        }
        if(earlier.Last==null)return false;
        later.Push(State());var prior=earlier.Last.Value;earlier.RemoveLast();Recover(prior);return true;
    }
    private static Rect MarkRect(Mark m)
    {
        var r=new Rect(m.Points[0],m.Points[0]);
        foreach(var p in m.Points)r.Union(p);
        if(m.Kind==Tool.Number)r.Inflate(m.Weight*5.4,m.Weight*5.4);
        else if(m.Kind==Tool.Text){
            var ft=new FormattedText(m.Label,System.Globalization.CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                new Typeface(new FontFamily(m.Face),m.Italic?FontStyles.Italic:FontStyles.Normal,m.Bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal),
                Math.Min(1000,m.Weight*m.Size/3d),Brushes.White,1);
            r=new Rect(r.TopLeft,new Size(ft.Width+4*m.Weight,ft.Height+2*m.Weight));
        }else r.Inflate(Math.Max(2,m.Weight),Math.Max(2,m.Weight));
        return r;
    }
    private static double DistanceTo(Point p,Point a,Point b)
    {
        var d=b-a;double k=d.LengthSquared<.001?0:Math.Clamp(Vector.Multiply(p-a,d)/d.LengthSquared,0,1);
        return (p-(a+k*d)).Length;
    }
    private int ObjectAt(Point p)
    {
        for(int i=marks.Count-1;i>=0;--i){
            var m=marks[i];var rect=MarkRect(m);
            var gap=3/Math.Max(.05,zoom);rect.Inflate(gap,gap);
            if(!rect.Contains(p))continue;
            if(m.Kind is Tool.Pen or Tool.Marker or Tool.Arrow){
                if(m.Points.Count==1)return i;
                double near=gap+(m.Kind==Tool.Marker?3:1.5)*m.Weight;
                for(int k=1;k<m.Points.Count;k++)if(DistanceTo(p,m.Points[k-1],m.Points[k])<=near)return i;
                continue;
            }
            return i;
        }
        return -1;
    }
    private bool Active=>activeMark>=0&&activeMark<marks.Count;
    private void HighlightActive()
    {
        ClearSelection();if(!Active)return;
        var r=Rect.Intersect(MarkRect(marks[activeMark]),canvas);if(r.IsEmpty)return;
        Canvas.SetLeft(selectionBox,(r.Left-canvas.Left)*zoom);Canvas.SetTop(selectionBox,(r.Top-canvas.Top)*zoom);
        selectionBox.Width=r.Width*zoom;selectionBox.Height=r.Height*zoom;selectionBox.Visibility=Visibility.Visible;
    }
    private void StartObject(Point p,bool editText)
    {
        activeMark=ObjectAt(p);HighlightActive();if(!Active)return;
        var m=marks[activeMark];
        if(editText&&m.Kind is Tool.Text or Tool.Number){LabelObject();return;}
        pickFrom=p;movingMark=m;moveObject=false;panel.CaptureMouse();
    }
    private void TrackObject(Point p)
    {
        if(movingMark==null||!Active)return;
        var delta=p-pickFrom;if(!moveObject&&delta.Length*zoom<2)return;
        if(!moveObject){PushEdit();moveObject=true;}
        marks[activeMark]=Offset(movingMark,delta);UpdateDrawing();HighlightActive();
    }
    private static Mark Offset(Mark m,Vector d)=>m with{Points=m.Points.Select(p=>p+d).ToList(),Patch=null,Painted=Rect.Empty};
    void RebuildPatches(){
        for(int i=0;i<marks.Count;i++){
            var mark=marks[i];if(mark.Kind is not (Tool.Mosaic or Tool.Blur))continue;
            var box=Rect.Intersect(canvas,new Rect(mark.Points[0],mark.Points[^1]));
            if(box.IsEmpty||box.Width<1||box.Height<1)continue;
            var laterMarks=marks.GetRange(i,marks.Count-i);
            BitmapSource source;
            marks.RemoveRange(i,laterMarks.Count);try{source=Snapshot();}finally{marks.AddRange(laterMarks);}
            var relative=box;relative.Offset(-canvas.X,-canvas.Y);
            marks[i]=mark with{Patch=Redact(source,relative,mark.Kind==Tool.Mosaic),Painted=box};
        }
    }
    private void FinishObject()
    {
        if(movingMark==null)return;
        movingMark=null;if(moveObject)RebuildPatches();moveObject=false;
        if(panel.IsMouseCaptured)panel.ReleaseMouseCapture();
        UpdateDrawing();HighlightActive();
    }
    private void ObjectEdit(string command,Vector step=default)
    {
        if(!Active)return;
        PushEdit();var old=marks[activeMark];
        switch(command){
            case "front":marks.RemoveAt(activeMark);marks.Add(old);activeMark=marks.Count-1;break;
            case "back":marks.RemoveAt(activeMark);marks.Insert(0,old);activeMark=0;break;
            case "delete":marks.RemoveAt(activeMark);activeMark=-1;break;
            case "clone":marks.Add(Offset(old,new Vector(12,12)));activeMark=marks.Count-1;break;
            case "nudge":marks[activeMark]=Offset(old,step);break;
            case "style":marks[activeMark]=old with{Ink=ink,Weight=thickness/Math.Max(.01,zoom),Face=Defaults.Family,
                Size=Defaults.Size,Italic=Defaults.Italic,Bold=Defaults.Bold,Shadow=Defaults.Shadow,Flat=Defaults.FlatTip,Dashed=Defaults.Dashed};break;
        }
        RebuildPatches();UpdateDrawing();HighlightActive();
    }
    void LabelObject()
    {
        if(!Active||marks[activeMark].Kind is not (Tool.Text or Tool.Number))return;
        string label=AskText(marks[activeMark].Label);
        if(string.IsNullOrWhiteSpace(label))return;
        PushEdit();marks[activeMark]=marks[activeMark] with{Label=label};RebuildPatches();UpdateDrawing();HighlightActive();
    }
    void FlattenPin(bool straighten)
    {
        var result=Snapshot();
        if(straighten&&Straighten!=null)result=Straighten(result);
        PushEdit();image=result;
        canvas=frame=new Rect(0,0,image.PixelWidth,image.PixelHeight);marks.Clear();crops.Clear();cropRedo.Clear();
        Choose(Tool.Drag);Zoom(zoom,default,true);UpdateDrawing();
    }
    internal static void RestorePins()
    {
        foreach(var item in Pins()){item.WindowState=WindowState.Normal;item.UnfoldPin();if(!item.IsVisible&&item.IsLoaded)item.Show();}
    }
    void CollectPins(bool vertical)
    {
        if(Combine==null||OpenAnother==null)return;
        var others=Pins().OrderBy(p=>vertical?p.Top:p.Left).ThenBy(p=>vertical?p.Left:p.Top).Select(p=>p.Snapshot()).ToArray();
        if(others.Length<2)return;
        OpenAnother(Combine(others,vertical));
    }
    void ObjectMenu(ContextMenu host)
    {
        MenuItem Add(ItemsControl target,string name,Action? action=null,string key="",bool enabled=true){
            var item=new MenuItem{Header=name,InputGestureText=key,IsEnabled=enabled};
            if(action!=null)item.Click+=(_,_)=>{try{action();}catch(Exception ex){Flash(ex.GetBaseException().Message);}};
            target.Items.Add(item);return item;
        }
        var layer=Add(host,"对象与画布");
        Add(layer,"选取与移动标注",()=>Choose(Tool.Object),"V");
        Add(layer,"编辑文字 / 编号",LabelObject,"F2",Active&&marks[activeMark].Kind is Tool.Text or Tool.Number);
        Add(layer,"应用当前颜色和样式",()=>ObjectEdit("style"),"",Active);
        Add(layer,"复制所选对象",()=>ObjectEdit("clone"),"Ctrl+D",Active);
        Add(layer,"移到最前",()=>ObjectEdit("front"),"Ctrl+↑",Active);
        Add(layer,"移到最后",()=>ObjectEdit("back"),"Ctrl+↓",Active);
        Add(layer,"删除所选对象",()=>ObjectEdit("delete"),"Del",Active);
        layer.Items.Add(new Separator());
        Add(layer,"选择整个画布",SelectCanvas,"Ctrl+A");
        Add(layer,"合并标注到画面",()=>FlattenPin(false),"Ctrl+G",marks.Count>0);
        if(Straighten!=null)Add(layer,"自动拉直",()=>FlattenPin(true));
        if(Combine!=null&&Pins().Length>1){
            Add(layer,"全部贴图横向拼接",()=>CollectPins(false));Add(layer,"全部贴图纵向拼接",()=>CollectPins(true));
        }
        var display=Add(host,"标题与显示");
        if(TextPrompt!=null)Add(display,"修改此贴图标题…",()=>{
            var text=TextPrompt(this,"贴图标题",Title);
            if(!string.IsNullOrWhiteSpace(text)){Title=text;Flash(Title);}
        });
        Add(display,"放大",()=>Zoom(zoom*1.2,mid),"+");
        Add(display,"缩小",()=>Zoom(zoom/1.2,mid),"−");
        Add(display,"最小化",()=>{ShowInTaskbar=true;WindowState=WindowState.Minimized;});
        Add(display,"恢复所有贴图",RestorePins);
        if(outputPath!=null&&File.Exists(outputPath)&&OpenLocation!=null)Add(display,"打开图片位置",()=>OpenLocation(outputPath));
    }
    void SelectCanvas()
    {
        Choose(Tool.Select);selectStart=canvas.TopLeft;SelectRegion(canvas.BottomRight);selectStart=null;
    }
    bool ObjectKeys(Key key,ModifierKeys modifiers)
    {
        bool ctrl=modifiers==ModifierKeys.Control;
        if(key==Key.S&&modifiers==(ModifierKeys.Control|ModifierKeys.Shift)){TrySave(true);return true;}
        if(ctrl&&key==Key.A){SelectCanvas();return true;}
        if(ctrl&&key==Key.G&&marks.Count>0){FlattenPin(false);return true;}
        if(modifiers==ModifierKeys.None&&key==Key.V){Choose(Tool.Object);return true;}
        if((modifiers==ModifierKeys.None||modifiers==ModifierKeys.Shift)&&key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract){Zoom(zoom*(key is Key.OemPlus or Key.Add?1.2:1/1.2),mid);return true;}
        if(!Active||tool!=Tool.Object)return false;
        if(ctrl&&key==Key.D)ObjectEdit("clone");
        else if(ctrl&&key==Key.Up)ObjectEdit("front");
        else if(ctrl&&key==Key.Down)ObjectEdit("back");
        else if(modifiers==ModifierKeys.None&&key==Key.Delete)ObjectEdit("delete");
        else if(modifiers==ModifierKeys.None&&key==Key.F2)LabelObject();
        else if((modifiers is ModifierKeys.None or ModifierKeys.Shift)&&key is Key.Left or Key.Right or Key.Up or Key.Down){
            int n=modifiers==ModifierKeys.Shift?10:1;
            ObjectEdit("nudge",new Vector(key==Key.Left?-n:key==Key.Right?n:0,key==Key.Up?-n:key==Key.Down?n:0));
        }else return false;
        return true;
    }
}
