using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;

namespace PrismSnap;
public partial class Artboard
{
    internal static void VerifyDrawingKeys(Window parent,BitmapSource card,Preferences prefs,Action<string,bool,string> check)
    {
        const ModifierKeys ctrl=ModifierKeys.Control;
        string[] tools={"move","selectrect","boxtext","text","step","line","pen","polyline","rect","ellipse","marker","highlight"};
        foreach(bool movie in new[]{false,true}){
            string kind=movie?"movie":"picture";
            var original=new Artboard(card);
            MovieOverlay? overlay=null;
            void Open(){if(movie)overlay=DrawingDialog(parent,card,null);else new DrawingSession(parent,original,prefs).ShowDialog();}
            void Test(string name,bool success,string text)=>check("draw."+kind+"."+name,success,(movie?"视频绘图":"图像绘图")+" · "+text);
            Modal(Open,w=>{
                var art=App.UiTree(w).OfType<Artboard>().Single();
                var send=art.DrawingProbe!;
                foreach(IInputElement input in new IInputElement[]{new TextBox(),new RichTextBox(),new ComboBox{IsEditable=true},new PasswordBox()})
                    foreach(var (key,mods) in new[]{(Key.S,ctrl),(Key.F4,ModifierKeys.None),(Key.Escape,ModifierKeys.None),(Key.Z,ctrl)})
                        if(send(key,mods,input))throw new InvalidDataException("intercepted "+key);
                Test("input",w.IsVisible&&!send(Key.Escape,ModifierKeys.Alt,art)&&!send(Key.S,ctrl|ModifierKeys.Shift,art),
                    "四种输入控件保留键盘操作，额外修饰键不触发保存或退出");
                for(int index=0;index<tools.Length;index++){
                    var k=Key.F1+index;
                    Test(k.ToString(),send(k,ModifierKeys.None,art)&&art.tool==tools[index],k+" 切换到 "+tools[index]);
                }
                foreach(var (key,toolName) in new[]{(Key.F3,"ovaltext"),(Key.F6,"wave"),(Key.F7,"eraser"),(Key.F8,"polygon"),(Key.F9,"rect"),(Key.F10,"ellipse")})
                    Test("ctrl"+key,send(key,ctrl,art)&&art.tool==toolName&&(key<Key.F8||art.filled),"Ctrl+"+key+" 切换到 "+toolName);
                Test("fills",send(Key.F9,ModifierKeys.None,art)&&!art.filled&&send(Key.F10,ctrl,art)&&art.filled&&send(Key.F10,ModifierKeys.None,art)&&!art.filled,
                    "在实心与空心图形间切换，填充状态与按键一致");
                var empty=art.Render();
                art.ProofAnnotation();var drawn=art.Render();
                Test("history",!Same(drawn,empty)&&send(Key.Z,ctrl,art)&&Same(art.Render(),empty)&&send(Key.Y,ctrl,art)&&Same(art.Render(),drawn),
                    "Ctrl+Z 和 Ctrl+Y 在空画布和箭头图层之间往返，每个像素与对应状态相同");
                if(!movie){
                    Modal(()=>send(Key.P,ctrl,art),dialog=>Test("print",dialog.Owner==w&&dialog.Title.Contains("打印预览"),
                        "Ctrl+P 在当前绘图窗口打开打印预览"));
                }else Test("noPrint",!send(Key.P,ctrl,art),"视频层不响应图片打印快捷键");
                Test("escape",send(Key.Escape,ModifierKeys.None,art)&&!w.IsVisible,"Esc 关闭未提交的绘图");
            });
            Test("discard",overlay==null&&Same(card,original.Render())&&!original.HasMarks,"取消后的原稿和对象列表均保持不变");
            foreach(var key in new[]{Key.S,Key.Enter}){
                var owner=new Artboard(card);
                MovieOverlay? accepted=null;
                void Accept(){if(movie)accepted=DrawingDialog(parent,card,null);else new DrawingSession(parent,owner,prefs).ShowDialog();}
                BitmapSource? applied=null;
                Modal(Accept,w=>{
                    var art=App.UiTree(w).OfType<Artboard>().Single();
                    art.ProofAnnotation();applied=art.Render();
                    if(!art.DrawingProbe!(key,ctrl,art)||w.IsVisible)throw new InvalidDataException("commit "+key);
                });
                var restored=movie?NewMovieBoard(card,accepted):owner;
                Test(key==Key.Enter?"saveReturn":"saveS",(!movie||accepted!=null)&&restored.HasMarks&&Same(restored.Render(),applied!)&&(!movie||Same(ImageCodec.Decode(accepted!.Png,"png"),applied!)),
                    "Ctrl+"+(key==Key.Enter?"Enter":"S")+" 提交实际箭头，重新读取可编辑对象与合成像素");
            }
        }
    }
}
