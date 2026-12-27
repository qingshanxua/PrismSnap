using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace PrismSnap;
internal sealed partial class App
{
    void PinTextProof(string root,Action<Window,string,int,int> view)
    {
        using var results=new StreamWriter(Path.Combine(root,"pin-text.tsv")){AutoFlush=true};
        void Assert(string id,bool ok,string text){
            results.WriteLine($"pintext.{id}\t{(ok?"PASS":"FAIL")}\t{text}");
            if(!ok)throw new InvalidDataException(text);
        }
        string Open(string initial,Action<PinTextDialog> run){
            var f=new PinTextDialog(null,initial){Topmost=false,ShowActivated=false,Opacity=0};
            Exception? fault=null;
            f.Loaded+=(_,_)=>f.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                try{run(f);}catch(Exception error){fault=error;}
                finally{if(f.IsVisible)f.Close();}
            }));
            string reply=f.Read();
            if(fault!=null)throw fault;
            return reply;
        }
        int count=Windows.Count;
        const string content="选择长截图范围\r\n    仅框选滚动正文";
        string value=Open("",f=>{
            f.Input.Text="   \r\n";
            Assert("blank",!f.Ok.IsEnabled&&f.Handle(Key.Enter,ModifierKeys.Control)&&f.IsVisible,"纯空白文字禁止提交，窗口不消失");
            f.Input.Text=content;
            Assert("newline",f.Input.AcceptsReturn&&!f.Handle(Key.Enter,ModifierKeys.None)&&f.IsVisible&&f.Ok.IsEnabled,
                "普通回车留给多行编辑，保留段落缩进");
            f.UpdateLayout();
            view(f,"pin-text",(int)Math.Ceiling(((FrameworkElement)f.Content).ActualWidth+32),(int)Math.Ceiling(((FrameworkElement)f.Content).ActualHeight+32));
            Assert("shortcut",f.Handle(Key.Enter,ModifierKeys.Control)&&f.DialogResult==true,"Ctrl+Enter 在贴图文字窗口调用确认按钮");
        });
        Assert("submit",value==content,"窗口返回两行正文与四个缩进空格");
        value=Open(content,f=>{f.Input.Text="放弃";f.Handle(Key.Escape,ModifierKeys.None);});
        Assert("escape",value=="","Esc 不返回变更");
        value=Open(content,f=>{f.Input.Text="  Ω  ";f.Ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,f.Ok));});
        Assert("exact",value=="  Ω  "&&Windows.Count==count,"按钮确认保留首尾空白，三个窗口均释放");
    }
}