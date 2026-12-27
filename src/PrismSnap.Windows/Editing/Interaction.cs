using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    private Point? clonePoint;
    private Geometry? mask;
    private static readonly Dictionary<Key, string> shortcuts = new()
    {
        [Key.V] = "move",
        [Key.C] = "crop",
        [Key.A] = "arrow",
        [Key.P] = "pen",
        [Key.L] = "line",
        [Key.R] = "rect",
        [Key.O] = "ellipse",
        [Key.H] = "highlight",
        [Key.T] = "text",
        [Key.S] = "step",
        [Key.M] = "mosaic",
        [Key.B] = "blur",
        [Key.E] = "eraser",
        [Key.J] = "stamp"
    };
    private void Keypress(object sender, KeyEventArgs e)
    {
        if(e.OriginalSource==view&&DispatchCanvasKey(e.Key,Keyboard.Modifiers))e.Handled=true;
    }
    internal bool DispatchCanvasKey(Key key,ModifierKeys modifiers)
    {
        if((modifiers&~ModifierKeys.Shift)!=0)return false;
        if (shortcuts.TryGetValue(key, out var cmd)) Run(cmd);
        else if (key == Key.Escape) PickTool("move");
        else if (key == Key.Delete) Run("delete");
        else if (key == Key.Enter && HasSelection) Run("crop");
        else if (key == Key.Enter && tool is "polygon" or "selectpoly" or "polyline") ClosePolygon();
        else if (HasSelection && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var v=key switch {Key.Left=>new Vector(-1,0),Key.Right=>new Vector(1,0),Key.Up=>new Vector(0,-1),_=>new Vector(0,1)};
            NudgeArea(v,modifiers.HasFlag(ModifierKeys.Shift));
        }
        else if (key == Key.Enter || key == Key.F2) EditText();
        else if (key == Key.Tab)
        {
            int i = Array.FindIndex(tools, t => t.id == tool), n = tools.Length - 1;
            PickTool(tools[(i + n + (modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1)) % n].id);
        }
        else if (Active is { } a && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var v = key switch { Key.Left => new Vector(-1, 0), Key.Right => new Vector(1, 0), Key.Up => new Vector(0, -1), _ => new Vector(0, 1) };
            MoveGroup(a.Translate(v * (modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1)));
        }
        else return false;
        return true;
    }
    private void Cancel()
    {
        if(movingContent!=null){area=movingContent.Start;mask=dragShape;movingContent=null;}
        pressed = panning = false;objectGrip=-1;edge=-1;dragShape=null;
        view.ReleaseMouseCapture();
        draft = null;
        view.InvalidateVisual();
    }
    private void Right(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (pressed || draft != null) { Cancel(); return; }
        var mouse = e.GetPosition(view);
        if (!HasSelection)
        {
            var hit = Hit(mouse);
            if (hit >= 0&&hit!=picked&&!groupSelection.Contains(hit)) { PickTool("move"); SelectMark(hit); }
        }
        var menu = new ContextMenu();
        if (Active is { } a)
        {
            GroupMenu(menu,a);
            if (a.Text.Length > 0&&!AcceptsText(a)) { Item(menu, "编辑文字", EditText); Item(menu, "字体与字号…", ChooseFont); }
            if (a.Kind == "image" && a.Picture != null)
            {
                Item(menu, "旋转图片", () => { var b = Transform(a.Picture, "rotate"); Edit(a with { Picture = b, B = a.A + new Vector(a.Box.Height, a.Box.Width) }); });
                Item(menu, "镜像图片", () => Edit(a with { Picture = Transform(a.Picture, "flip") }));
            }
            Item(menu, "复制一份", () => Add(a.Translate(new Vector(16, 16))));
            Item(menu, "置于顶层", () => ArrangeLayer(true)); Item(menu, "置于底层", () => ArrangeLayer(false));
            Item(menu, "删除标注     Del", Remove);
            menu.Items.Add(new Separator());
        }
        if (HasSelection)
        {
            Item(menu, "裁切到选区     Enter", () => Run("crop"));
            Item(menu, "复制选区", () => Run("copy"));
            Item(menu, "剪切选区     Ctrl+X", () => Run("cut"));
            Item(menu, "用画笔色填充", () => Run("eraseink"));
            Item(menu, "反向选择     Ctrl+Shift+I", () => Run("inverse"));
            Item(menu, "设置位置与大小…", () => Run("numbers"));
            Item(menu, "放大选区", () => Run("zoomarea"));
            Item(menu, "局部模糊", () => Run("blur"));
            Item(menu, "马赛克", () => Run("mosaic"));
            Item(menu, "聚光灯", () => Run("spotlight"));
            Item(menu, "选区统计", () => Run("stats"));
            Item(menu, "取消选择", () => PickTool("move"));
        }
        else
        {
            Item(menu, "选中整幅图", () => Run("select"));
            Item(menu, "复制整幅图", () => Run("copy"));
        }
        Item(menu, "从剪贴板插入图层", () => Run("paste"));
        Item(menu, "吸取此处颜色", () => Sample(mouse));
        if(Window.GetWindow(this) is Desk d){
            menu.Items.Add(new Separator());menu.Items.Add(d.SpaceMenu("移动到工作区",false,false));menu.Items.Add(d.SpaceMenu("复制到工作区",false,true));
        }
        menu.IsOpen = true;
    }
    private Point? inputOverride;
    private ModifierKeys pointerOverride;
    private int? clicksOverride;
    private ModifierKeys PointerModifiers=>inputOverride==null?Keyboard.Modifiers:pointerOverride;
    private Point ReadPoint(MouseEventArgs e,IInputElement target)=>inputOverride??e.GetPosition(target);
    private Point MouseAt(MouseEventArgs e)
    {
        var p = ReadPoint(e,view);
        return new Point(Math.Clamp(p.X, 0, W), Math.Clamp(p.Y, 0, H));
    }
    private Mark StartMark(Point p) => new() { Kind = tool, A = p, B = p, Ink = ink, Alpha = alpha, Size = font, Solid = filled, Line = line, Font = family, Bold = bold,Style=look };
    private void Down(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right) return;
        e.Handled = true; view.Focus();
        if (e.ChangedButton == MouseButton.Middle || inputOverride==null&&Keyboard.IsKeyDown(Key.Space)||tool=="pan"&&!PointerModifiers.HasFlag(ModifierKeys.Control))
        {
            panning = true;
            panOrigin = new Vector(scroll.HorizontalOffset, scroll.VerticalOffset);
            start = ReadPoint(e,scroll);
            if(inputOverride==null)view.CaptureMouse(); view.Cursor = Cursors.Hand; return;
        }
        if (e.ChangedButton != MouseButton.Left || pressed) return;
        if(tool=="pan"){PickTool("selectrect");temporarySelection=true;}
        var p = MouseAt(e); start = p;
        selectMore=IsAreaTool&&HasSelection&&PointerModifiers.HasFlag(ModifierKeys.Shift);
        initialMask=selectMore?Region:null;
        int clicks=clicksOverride??e.ClickCount;
        if(!selectMore&&StartAreaDrag(p,clicks))return;
        switch (tool)
        {
            case "move":
                int selectedGrip=ObjectHandle(p);
                int ix = selectedGrip>=0 ? picked : Hit(p);
                if(ix>=0&&selectedGrip<0&&PointerModifiers.HasFlag(ModifierKeys.Shift)){ToggleMark(ix);return;}
                if (ix < 0 && HasSelection && area.Contains(p) && clicks > 1) { Run("crop"); return; }
                if(ix!=picked||ix<0)SelectMark(ix);
                if (clicks > 1 && ix >= 0) { EditText(); return; }
                objectGrip=selectedGrip;
                break;
            case "selectrect": case "selectoval": case "selectround": case "crop":
                if (HasSelection && area.Contains(p) && clicks > 1) { Run("crop"); return; }
                ClearPick(); break;
            case "boxtext": case "ovaltext": case "text":
            case "callout":
            case "curved":
            case "emoji":
                InsertText(p); return;
            case "step":
                var number = Relayout(StartMark(p) with { Text = StepText(serial,sequence) });
                Add(number, false); serial = serial % 999 + 1; PickTool("step"); return;
            case "pointer":
                Add(StartMark(p) with { B = p + new Vector(font, font * 1.25) }, false); return;
            case "polyline": case "selectpoly": case "polygon":
                if (clicks > 1) { ClosePolygon(); return; }
                draft ??= StartMark(p) with { Kind=tool=="polyline"?"polyline":"polygon", Path = new List<Point>() };
                draft.Path!.Add(p);
                view.InvalidateVisual(); return;
            case "picker": Sample(p); PickTool("move"); return;
            case "fill":
            case "transparent":
                Guard(() => Flood(p, tool == "transparent")); return;
            case "clone":
                if (clonePoint == null || (PointerModifiers.HasFlag(ModifierKeys.Alt)||PointerModifiers.HasFlag(ModifierKeys.Control)))
                {
                    cloneImage=null;clonePoint = p; status.Text = $"已采样 ({(int)p.X}, {(int)p.Y})，在目标位置按住拖动"; return;
                }
                goto case "pen";
            case "eraser":
                int hit = Hit(p);
                if (hit >= 0) { picked = hit; Remove(); return; }
                goto case "pen";
            case "marker":case "pen":
            case "lasso":
                draft = StartMark(p) with { Path = new List<Point> { p } }; break;
            default: draft = StartMark(p); break;
        }
        pressed = true; if(inputOverride==null)view.CaptureMouse(); view.InvalidateVisual();
    }
    private void ClosePolygon()
    {
        if (draft?.Path is { Count: >= 2 } pts&&(tool=="polyline"||pts.Count>=3))
        {
            var r = Bounds(pts);
            if(tool=="selectpoly"){PickTool("move");SetArea(r,PathGeometry(pts));}
            else Add(draft with { A = r.TopLeft, B = r.BottomRight }, false);
        }
        Cancel();
    }
    private void Move(object sender, MouseEventArgs e)
    {
        if(MoveRight(e))return;
        if (panning)
        {
            Vector v = panOrigin - (ReadPoint(e,scroll) - start);
            scroll.ScrollToHorizontalOffset(v.X); scroll.ScrollToVerticalOffset(v.Y); return;
        }
        var p = MouseAt(e);
        if (!pressed)
        {
            if(AreaHit(p) is int handle && handle>=0)
                view.Cursor=handle switch{0 or 4=>Cursors.SizeNWSE,2 or 6=>Cursors.SizeNESW,1 or 5=>Cursors.SizeNS,3 or 7=>Cursors.SizeWE,_=>Cursors.SizeAll};
            else if (tool == "move")
            {
                view.Cursor=ObjectCursor(p);
            }
            else if(IsAreaTool)view.Cursor=Cursors.Cross;
            return;
        }
        UpdateDrag(p);
    }
    private void UpdateDrag(Point p)
    {
        Vector delta = p - start;
        if(PointerModifiers.HasFlag(ModifierKeys.Control)&&tool is "line" or "pen" or "marker" or "arrow" or "wave" or "eraser")
            p=Math.Abs(delta.X)>Math.Abs(delta.Y)?new Point(p.X,start.Y):new Point(start.X,p.Y);
        if(edge>=0){AlterArea(delta);return;}
        if (!selectMore&&PointerModifiers.HasFlag(ModifierKeys.Shift))
        {
            if (tool is "rect" or "ellipse" or "magnify" or "crop" or "selectrect" or "selectoval" or "selectround")
            {
                double length = Math.Min(Math.Abs(delta.X), Math.Abs(delta.Y));
                p = start + new Vector(Math.Sign(delta.X) * length, Math.Sign(delta.Y) * length);
            }
            else if (tool is "line" or "arrow")
            {
                double theta = Math.Round(Math.Atan2(delta.Y, delta.X) * 4 / Math.PI) * Math.PI / 4;
                p = start + new Vector(Math.Cos(theta), Math.Sin(theta)) * delta.Length;
            }
        }
        if (tool == "move" && Active is { } m)
        {
            draft = delta.Length > .01 ? DragObject(m,objectGrip,start,p,PointerModifiers.HasFlag(ModifierKeys.Shift)) : null;
        }
        else if (IsAreaTool)
        {
            area = new Rect(new Point(Math.Round(start.X),Math.Round(start.Y)), new Point(Math.Round(p.X),Math.Round(p.Y)));
            var shape=Shape(tool,area);AddShape(area,shape);ShowArea();
        }
        else if (draft != null)
        {
            if(tool=="bracket")PlaceBracket(draft,start,p,PointerModifiers.HasFlag(ModifierKeys.Control));
            else draft.B = p;
            if (draft.Path is { } pts && (p - pts[^1]).Length * zoom > .7) pts.Add(p);
            if (tool == "highlight" && Math.Abs(p.Y - start.Y) < line * 2) draft.B = new Point(p.X, start.Y + line * 4);
        }
        view.InvalidateVisual();
    }

    private void Up(object sender, MouseButtonEventArgs e)
    {
        if (!pressed && !panning) return;
        if (panning) { Cancel(); view.Cursor = Cursors.Arrow; return; }
        var p = MouseAt(e);
        UpdateDrag(p); var m = draft;bool handleEdit=objectGrip>=0;
        if(movingContent!=null)Guard(TransferNow);
        Cancel();
        if(temporarySelection){temporarySelection=false;tool="pan";scroll.IsManipulationEnabled=false;modeLabel.Text="平移";view.Cursor=Cursors.Hand;}
        if (tool == "move" && Active != null) { if (m != null) { if(handleEdit)Edit(m);else MoveGroup(m); } return; }
        if (IsAreaTool||tool=="pan") { SelectionTools(); return; }
        if (m == null) return;
        if (m.Path is { Count: > 0 } pts)
        {
            var r = Bounds(pts); m.A = r.TopLeft; m.B = r.BottomRight;
            if (tool == "lasso")
            {
                if (pts.Count >= 3)
                {
                    PickTool("move"); area = r; mask = PathGeometry(pts);
                    SelectionTools();
                }
                return;
            }
            if (tool is "eraser" or "clone") { Guard(() => Dab(m)); return; }
        }
        else if ((p - start).Length * zoom < 1.25) return;
        if (tool is "blur" or "mosaic" or "spotlight")
        {
            if (m.Box.Width > 0 && m.Box.Height > 0) Guard(() => LocalFilter(tool, m.Box));
        }
        else Add(m, false);
    }
    public void PasteImage(BitmapSource image)
    {
        var target = HasSelection ? Selected : Page;
        double f = Math.Min(1, Math.Min(target.Width / image.PixelWidth, target.Height / image.PixelHeight));
        var half = new Vector(image.PixelWidth * f / 2, image.PixelHeight * f / 2);
        Point c = Center(target);
        PickTool("move");
        Add(new Mark { Kind = "image", A = c - half, B = c + half, Picture = image });
        SelectMark(marks.Count - 1);
    }
    private void InsertText(Point p)
    {
        Mark m;
        if(RichType(tool)){
            if(ComposeType(StartMark(p)) is not {} edited)return;
            m=edited;
        }else{
            string? text = tool == "emoji" ? Emoji() : Input("添加文字", "在下方输入文字，Ctrl + Enter 完成", "", true);
            if (string.IsNullOrWhiteSpace(text)) return;
            if (tool == "curved") text = text.ReplaceLineEndings(" ");
            m = Relayout(StartMark(p) with { Text = text });
        }
        var v = new Vector(-Math.Min(p.X, Math.Max(0, m.B.X - W)), -Math.Min(p.Y, Math.Max(0, m.B.Y - H)));
        PickTool("move"); Add(m.Translate(v)); SelectMark(marks.Count - 1);
    }
    private void EditText()
    {
        if(Active is {} lineMark&&AcceptsText(lineMark)){LineCaption();return;}
        if (Active is not { Text.Length: > 0 } m) return;
        if(RichType(m.Kind)){
            if(ComposeType(m) is {} changed)Edit(changed);
            return;
        }
        string? text = m.Kind == "emoji" ? Emoji() : Input("编辑标注", m.Kind == "step" ? "序号 0 – 999" : "Ctrl + Enter 完成", m.Text, m.Kind != "step");
        if (string.IsNullOrWhiteSpace(text)) return;
        if(m.Kind=="step"&&text.Length>6)return;
        if (m.Kind == "curved") text = text.ReplaceLineEndings(" ");
        Edit(Relayout(m with { Text = text }));
    }
    private bool testing;
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) when (!testing) { MessageBox.Show(ex.Message, "图片编辑", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}

