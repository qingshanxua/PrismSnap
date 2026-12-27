using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace PrismSnap;

public partial class Artboard
{
    internal static System.Windows.Media.Imaging.BitmapSource ShortcutCard()=>SampleImage();
    internal void KeyProof(Desk editor,Preferences prefs, Action<string,bool,string> test)
    {
        bool Press(Key k,ModifierKeys m=ModifierKeys.None)
            =>editor.DispatchShortcut(k,m,view)||DispatchCanvasKey(k,m);
        const ModifierKeys ctrl=ModifierKeys.Control,shift=ModifierKeys.Shift;
        bool Is(double target)=>Math.Abs(zoom*ScreenScale-target)<.00001;
        var image=Images.Bytes(Render());
        for(int n=1;n<=9;n++){
            bool a=Press(Key.D0+n)&&Is(n);Press(Key.D0);
            bool b=Press(Key.NumPad0+n)&&Is(n);Press(Key.NumPad0);
            test("zoom"+n,a&&b&&auto,$"数字键和小键盘的 {n} 键设置 {100*n}% 后按 0，恢复适应窗口");
        }
        test("actual",Press(Key.Space)&&Is(1)&&Press(Key.D8)&&Press(Key.OemQuestion)&&Is(1)&&Press(Key.D7)&&Press(Key.Divide)&&Is(1),"空格、斜杠与数字键盘除号均恢复实际尺寸");
        prefs.SpaceFits=true;
        test("fitSpace",Press(Key.D8)&&!auto&&Press(Key.Space)&&auto&&Press(Key.OemQuestion)&&!auto&&Is(1),"开启空格适合窗口后，从 800% 恢复自适应，斜杠仍恢复实际尺寸");
        prefs.SpaceFits=false;
        test("relative",Press(Key.OemPlus)&&Is(1.25)&&Press(Key.Subtract)&&Is(1)&&Press(Key.Add)&&Is(1.25)&&Press(Key.OemMinus)&&Is(1),"两组加减键按相反比例调整缩放");
        test("all",Press(Key.A,ctrl)&&HasSelection&&Selected==Page&&Press(Key.D,ctrl)&&!HasSelection,"Ctrl+A 全选，Ctrl+D 取消");
        SetArea(new Rect(125,92,85,46));
        test("focus",Press(Key.Z)&&zoom*ScreenScale>1&&HasSelection,"Z 放大选区，保留选框");
        test("shift",Press(Key.Left)&&Press(Key.Down)&&Selected==new Rect(124,93,85,46)&&Press(Key.Right,shift)&&Press(Key.Up,shift)&&Selected==new Rect(124,93,86,45),"方向键各移动一像素，Shift 与方向键改变宽高一像素");
        test("guard",!DispatchCanvasKey(Key.Left,ctrl)&&!DispatchCanvasKey(Key.Right,ModifierKeys.Alt)&&Selected==new Rect(124,93,86,45),"带 Ctrl 或 Alt 的导航不移动选区");
        test("copy",Press(Key.C,ctrl)&&Images.Paste() is {PixelWidth:86,PixelHeight:45}&&HasSelection,"Ctrl+C 仅复制选区，核对隔离剪贴板中的尺寸");
        test("escape",Press(Key.Escape)&&!HasSelection&&editor.IsVisible&&Images.Bytes(Render()).SequenceEqual(image),"Esc 先取消选区，保留编辑器及图像内容");
        SetArea(new Rect(20,40,98,32));
        test("enter",Press(Key.Enter)&&W==98&&H==32&&Press(Key.Z,ctrl)&&W==960&&H==540,"Enter 裁剪并撤销，尺寸恢复");
        SetArea(new Rect(26,39,102,76));
        test("crop",Press(Key.X)&&W==102&&H==76&&Press(Key.Z,ctrl)&&W==960&&H==540&&Press(Key.Y,ctrl)&&W==102&&H==76&&Press(Key.Z,ctrl),"X 裁剪、Ctrl+Z 撤销、Ctrl+Y 重做");
        foreach(var k in new[]{Key.B,Key.O}){
            SetArea(new Rect(42,36,274,126));
            bool changed=Press(k)&&!Images.Bytes(Render()).SequenceEqual(image);
            test(k==Key.B?"blur":"spot",changed&&Press(Key.Z,ctrl)&&Images.Bytes(Render()).SequenceEqual(image),k+" 修改选区效果，撤销后原像素恢复");
        }
        SetArea(new Rect(33,54,70,45));
        bool blocked=true;
        foreach(var input in new IInputElement[]{new TextBox(),new ComboBoxItem(),new PasswordBox(),new RichTextBox()})
            blocked&=!editor.DispatchShortcut(Key.X,ModifierKeys.None,input)&&!editor.DispatchShortcut(Key.A,ctrl,input)&&!editor.DispatchShortcut(Key.V,ctrl,input);
        test("field",blocked&&Selected==new Rect(33,54,70,45),"文本、密码、富文本和下拉项输入保留原有编辑操作");
        var combo=new ComboBox();
        test("combo",!editor.DispatchShortcut(Key.Space,ModifierKeys.None,combo)&&editor.DispatchShortcut(Key.D,ctrl,combo)&&!HasSelection,"关闭的下拉框保留空格，Ctrl+D 仍可清除画布选区");
    }
}
internal sealed partial class App
{
    internal void EditorKeyProof(string root)
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"keyboard")).FullName;
        using var log=new StreamWriter(Path.Combine(folder,"keys.tsv")){AutoFlush=true};
        void Test(string id,bool ok,string text){
            log.WriteLine($"keys.{id}\t{(ok?"PASS":"FAIL")}\t{text}");
            if(!ok)throw new InvalidOperationException(text);
        }
        var old=P;var oldDesk=Desk;var oldClip=Images.LocalClipboard;Images.LocalClipboard=new DataObject();
        P=new(){Folder=folder,RememberFiles=true,ClassicKeys=true};
        var edit=new Desk(this){ShowActivated=false,Opacity=0,ShowInTaskbar=false,Width=1210,Height=780};
        try{
            edit.Show();edit.Add(Artboard.ShortcutCard());edit.UpdateLayout();
            var board=edit.Current!.Editor;board.KeyProof(edit,P,Test);
            edit.Add(Images.Draw(114,88,_=>{},Brushes.SteelBlue));
            edit.Add(Images.Draw(62,97,_=>{},Brushes.YellowGreen));
            var docs=edit.Docs.ToArray();
            bool Go(Key key,ModifierKeys mods,int index)=>edit.DispatchShortcut(key,mods,edit)&&edit.Current==docs[index];
            const ModifierKeys alt=ModifierKeys.Alt;
            Test("navigation",Go(Key.Left,alt,1)&&Go(Key.Right,alt,2)&&Go(Key.Home,alt,0)&&Go(Key.End,alt,2),"Alt+方向和 Home、End 在三个标签间导航");
            Test("cycle",Go(Key.Tab,ModifierKeys.None,0)&&Go(Key.Tab,ModifierKeys.Shift,2),"Tab、Shift+Tab 正向和反向循环");
            string[] files=Enumerable.Range(0,9).Select(i=>Path.Combine(folder,$"本地图片 {i+1}.png")).ToArray();
            foreach(var file in files)Images.Save(file,docs[1].Editor.Render());
            for(int i=0;i<9;i++){
                P.Recent=new[]{Path.Combine(folder,"missing.png")}.Concat(files).ToList();
                Test("recent"+(i+1),edit.DispatchShortcut(Key.D1+i,alt,edit)&&edit.Current?.Path==files[i],"Alt+"+(i+1)+" 按有效记录的顺序打开图片");
            }
            P.Recent=files.Take(3).ToList();
            int count=edit.Docs.Count;
            Test("recentAll",edit.DispatchShortcut(Key.A,alt,edit)&&edit.Docs.Count==count+3&&edit.Docs.TakeLast(3).Select(x=>x.Path).SequenceEqual(files.Take(3)),"Alt+A 打开所有近期图片并保持原顺序");
            P.ClassicKeys=false;
            Test("numspace",edit.DispatchShortcut(Key.NumPad2,ModifierKeys.Control,edit)&&edit.Current==null&&P.Space==P.Spaces.Keys.ElementAt(1)&&
                edit.DispatchShortcut(Key.NumPad1,ModifierKeys.Control,edit)&&P.Space==P.Spaces.Keys.First(),"Ctrl 加小键盘 2 切换到第二工作区，再返回第一工作区");
            Test("toggle",!edit.DispatchShortcut(Key.X,ModifierKeys.None,edit)&&!edit.DispatchShortcut(Key.Z,ModifierKeys.None,edit),"关闭经典单键后不拦截 X 和 Z");
        }finally{edit.Close();P=old;Desk=oldDesk;Images.LocalClipboard=oldClip;}
    }
}
