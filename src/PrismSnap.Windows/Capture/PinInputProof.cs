using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public sealed partial class Pinned
{
    internal static void VerifyPinInput(BitmapSource card, string folder, Action<string,bool,string> check)
    {
        if(!App.Testing) throw new InvalidOperationException();
        var before = Defaults;
        var paste = PasteNew;
        var capture = NewCapture;
        var recognize = RecognizeImage;
        var store = SavePinFile;
        var write = WritePinFile;
        BitmapSource? copied = null, edited = null, areaSaved = null, ocr = null;
        int pasted = 0, snipped = 0, askSave = 0;
        bool closed = false;
        void Test(string name, bool pass, string note) => check("pin." + name, pass, note);
        static byte[] Pixels(BitmapSource b)
        {
            byte[] bytes = new byte[b.PixelWidth * b.PixelHeight * 4];
            // Compare WPF's actual premultiplied channels. WIC's conversion
            // to straight alpha may truncate a channel before a PNG round trip.
            bool raw = b.Format == PixelFormats.Pbgra32;
            var read = raw || b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
            read.CopyPixels(bytes,b.PixelWidth*4,0);
            if (!raw) for (int i=0; i<bytes.Length; i+=4)
            {
                int alpha=bytes[i+3];
                if (alpha==255) continue;
                for(int c=i;c<i+3;c++)bytes[c]=(byte)((bytes[c]*alpha+127)/255);
            }
            return bytes;
        }
        static bool Same(BitmapSource? a, BitmapSource b) => a != null && a.PixelWidth == b.PixelWidth &&
            a.PixelHeight == b.PixelHeight && Pixels(a).SequenceEqual(Pixels(b));
        Defaults = new PinProfile();
        var pin = new Pinned(card, b => edited = b, b => areaSaved = b, b => copied = b)
            {Left = 130, Top = 120, ShowInTaskbar = false, ShowActivated = false};
        const ModifierKeys ctrl = ModifierKeys.Control, shift = ModifierKeys.Shift, none = ModifierKeys.None;
        bool Keyed(Key key, ModifierKeys mod = none, bool repeat = false) => pin.DispatchPin(key, mod, repeat);
        string path = Path.Combine(folder, "快捷键贴图.png");
        try
        {
            pin.Closed += (_,_) => closed = true;
            PasteNew = () => pasted++;
            NewCapture = () => snipped++;
            RecognizeImage = b => ocr = b;
            WritePinFile = (f,b) => Images.Save(f,b);
            SavePinFile = (_,b) => { askSave++; Images.Save(path,b); return path; };
            pin.Zoom(1,pin.mid);
            Test("mods", !Keyed(Key.Q, ctrl|shift) && !Keyed(Key.Q, ModifierKeys.Alt) &&
                !Keyed(Key.Enter, shift) && !Keyed(Key.P, ModifierKeys.Windows) && !Keyed(Key.V, ctrl, true) &&
                !Keyed(Key.Space, ctrl) && snipped == 0 && pasted == 0 && copied == null && pin.tool == Tool.Drag,
                "带额外修饰键的单键操作、按住 Ctrl+V 重复输入均不触发");
            Test("paste", Keyed(Key.V, ctrl) && pasted == 1, "Ctrl+V 只调用一次贴图粘贴入口，使用隔离接收器");
            Test("new", Keyed(Key.Q) && snipped == 1, "Q 触发新建贴图，已在调用截图前截获");
            foreach(var (key,mode) in new[] {
                (Key.P,Tool.Pen), (Key.A,Tool.Arrow), (Key.R,Tool.Rect), (Key.O,Tool.Ellipse),
                (Key.H,Tool.Highlight), (Key.F,Tool.Marker), (Key.B,Tool.Mosaic), (Key.U,Tool.Blur),
                (Key.N,Tool.Number), (Key.T,Tool.Text), (Key.V,Tool.Object), (Key.C,Tool.Select), (Key.M,Tool.Drag)})
                Test("tool" + key, Keyed(key) && pin.tool == mode, "贴图按 " + key + " 切换至 " + mode);
            Test("tap", Keyed(Key.Space) && Keyed(Key.Space, none, true) && !pin.folded && pin.EndSpace() &&
                pin.folded && !pin.EndSpace() && Keyed(Key.Space) && pin.EndSpace() && !pin.folded,
                "按住空格收到重复键，释放时只折叠一次，再轻按恢复");
            foreach(var key in new[]{Key.V, Key.R, Key.C, Key.M})
            {
                Keyed(key); var tool = pin.tool;
                Test("pan"+key, Keyed(Key.Space) && pin.TakePan() && pin.EndSpace() && !pin.folded &&
                    !pin.TakePan() && pin.tool == tool && pin.marks.Count == 0, "在 "+key+" 模式下按住空格请求移动窗口，松开保留原工具，未收起");
            }
            Keyed(Key.Space); pin.CancelSpace();
            Test("focus", !pin.EndSpace() && !pin.folded && Keyed(Key.Space) &&
                pin.WheelStep(120, none, pin.mid) && pin.EndSpace() && !pin.folded && pin.zoom > 1,
                "切换焦点或按住空格滚轮缩放后，释放空格未执行折叠");
            var z = pin.zoom;
            Test("lock", Keyed(Key.L) && pin.WheelStep(-120, none, pin.mid) && z == pin.zoom &&
                Keyed(Key.L) && pin.WheelStep(-120, none, pin.mid) && Math.Abs(pin.zoom-1)<.00001,
                "L 锁定时滚轮保持比例，解锁后滚轮恢复原比例");
            Test("opacity", pin.WheelStep(-120, ctrl, pin.mid) && Math.Abs(pin.Opacity-.9)<.0001 &&
                pin.WheelStep(120, ctrl, pin.mid) && pin.Opacity == 1 && Same(pin.Snapshot(),card),
                "Ctrl+滚轮调整窗口不透明度，导出像素无变化");
            Test("zoom", Keyed(Key.Add) && Keyed(Key.OemPlus, shift) && pin.zoom>1.4 &&
                Keyed(Key.Subtract) && Keyed(Key.OemMinus) && Math.Abs(pin.zoom-1)<.00001 &&
                Keyed(Key.D0,ctrl) && Math.Abs(pin.zoom*pin.Dpi-1)<.0001, "主键盘和小键盘加减键缩放，Ctrl+0 还原实际像素");
            pin.Zoom(1,pin.mid);
            pin.PrepareDrawing(ctrl);
            pin.BeginAnnotation(new Point(66,77),false);
            pin.drawing!.Points.Add(new Point(156,100));
            var inProgress = Keyed(Key.Space) && pin.EndSpace() && !pin.folded && !pin.WheelStep(120,none,pin.mid);
            pin.EndStroke();
            var drawn = pin.Snapshot();
            Test("control", inProgress && pin.tool == Tool.Drag && pin.marks.Count==1 && pin.marks[0].Kind == Tool.Pen &&
                !pin.ctrlPen && !Same(drawn,card), "移动模式按 Ctrl 临时画笔，落笔及收笔后核对像素变化并回到移动");
            Test("history", Keyed(Key.Z,ctrl) && Same(pin.Snapshot(),card) && Keyed(Key.Y,ctrl) &&
                Same(pin.Snapshot(),drawn), "Ctrl+Z 和 Ctrl+Y 逐像素返回底图及笔迹");
            Test("as", Keyed(Key.S,ctrl|shift) && askSave == 1 && pin.outputPath == path &&
                Same(Images.Load(path),drawn), "Ctrl+Shift+S 另存贴图，打开实际 PNG 逐像素核对");
            Keyed(Key.V); pin.activeMark=0;
            Test("clone", Keyed(Key.D,ctrl) && pin.marks.Count == 2 && pin.activeMark==1,
                "选中对象后 Ctrl+D 复制为第二个可编辑图层");
            var pt = pin.marks[1].Points[0];
            Test("move", Keyed(Key.Up,shift) && Keyed(Key.Left) && pin.marks[1].Points[0] == new Point(pt.X - 1,pt.Y - 10)
                && !Keyed(Key.Delete,ctrl) && !Keyed(Key.Down,ModifierKeys.Alt), "方向键一步 1 像素，Shift 方向键一步 10 像素，并过滤修饰键冲突");
            Test("order", Keyed(Key.Down,ctrl) && pin.activeMark == 0 && Keyed(Key.Up,ctrl) && pin.activeMark == 1 &&
                Keyed(Key.Delete) && pin.marks.Count == 1 && Same(pin.Snapshot(),drawn), "Ctrl+方向键置底再置顶，Del 仅删所选对象");
            Test("flatten", Keyed(Key.G,ctrl) && pin.marks.Count == 0 && Same(pin.Snapshot(),drawn) &&
                Keyed(Key.Z,ctrl) && pin.marks.Count == 1 && Same(pin.Snapshot(),drawn), "Ctrl+G 合并标注，撤销后图层数量恢复，合并前后像素一致");
            Keyed(Key.M); Keyed(Key.N);pin.BeginAnnotation(new Point(191,60),false);Keyed(Key.V);pin.activeMark=1;
            pin.AskLabel = old => old == "1" ? "88" : "0";
            Test("label", Keyed(Key.F2) && pin.marks[1].Label == "88", "标注对象选中编号后按 F2，核对编辑结果");
            pin.Ask = (_,_) => MessageBoxResult.Cancel;
            Test("saveCancel", Keyed(Key.S,ctrl) && !pin.saved && Same(Images.Load(path),drawn), "已有路径时 Ctrl+S 取消覆盖，原件保持不变");
            pin.Ask = (_,_) => MessageBoxResult.OK;
            var updated = pin.Snapshot();
            bool pressed = Keyed(Key.S,ctrl);
            File.WriteAllBytes(Path.Combine(folder,"pin-source.pbgra"),Pixels(updated));
            var reopened = Images.Load(path);
            int different = Pixels(updated).Zip(Pixels(reopened), (x,y)=>x!=y).Count(v=>v);
            Test("save", pressed && pin.saved && askSave == 1 && !Same(updated,drawn) &&
                Same(reopened,updated), "Ctrl+S 确认写回，按键处理 "+pressed+"、已保存 "+pin.saved+"、另存对话框共 "+askSave+
                " 次、图像已变化 "+(!Same(updated,drawn))+"、回读通道差异 "+different);
            Test("all", Keyed(Key.A,ctrl) && pin.selectedArea == pin.canvas && Same(pin.SelectionImage(), updated),
                "Ctrl+A 选中整张贴图，像素与当前合成一致");
            pin.selectStart = new Point(41,44);pin.SelectRegion(new Point(144,104));pin.selectStart = null;
            var region = new CroppedBitmap(updated, new Int32Rect(41,44,103,60));
            Test("region", Keyed(Key.C,ctrl) && Same(copied,region) && Keyed(Key.S,ctrl) && Same(areaSaved,region) &&
                Same(Images.Load(path),updated) && Keyed(Key.F4) && Same(ocr,region), "选区 Ctrl+C、Ctrl+S 和 F4 仅发送 103 × 60 图像，磁盘完整贴图未变");
            Test("crop", Keyed(Key.Enter) && Same(pin.Snapshot(),region) && Keyed(Key.Z,ctrl|shift) && Same(pin.Snapshot(),updated) &&
                Keyed(Key.Y,ctrl|shift) && Same(pin.Snapshot(),region) && Keyed(Key.Z,ctrl|shift), "Enter 裁剪，Ctrl+Shift+Z / Y 撤销与重做裁剪，逐像素核对");
            Test("send", Keyed(Key.C,ctrl) && Same(copied,updated) && Keyed(Key.E,ctrl) && Same(edited,updated),
                "没有选区时 Ctrl+C 复制整幅，Ctrl+E 将完整像素传给编辑器回调");
            copied = null;
            Test("enter", Keyed(Key.Enter) && Same(copied,updated) && !closed, "无选区时 Enter 执行设置中的复制，保留窗口");
            Defaults.Escape = 5; edited = null;
            Test("escape", Keyed(Key.P) && Keyed(Key.Escape) && pin.tool == Tool.Drag && edited == null &&
                Keyed(Key.Escape) && Same(edited,updated) && !closed, "第一次 Esc 返回移动模式，第二次执行自选的发送至编辑器");
            Defaults.ConfirmClose = true; pin.dirty = true;pin.saved = false;
            pin.Ask = (_,_) => MessageBoxResult.Cancel;
            Test("cancel", Keyed(Key.Enter,ctrl) && !closed, "Ctrl+Enter 关闭有修改的贴图，取消询问时保留");
            pin.Ask = (_,_) => MessageBoxResult.No;
            Test("close", Keyed(Key.Enter,ctrl) && closed, "Ctrl+Enter 经确认关闭贴图");
        }
        finally
        {
            if(!closed) {pin.allowClose = true; pin.Close();}
            Defaults=before; PasteNew=paste;NewCapture=capture;RecognizeImage=recognize;
            SavePinFile=store; WritePinFile=write;
        }
    }
}
