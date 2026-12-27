using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace PrismSnap;

// In-process tests only. Exercise the real modal dispatcher and routed handlers.
internal static class DialogProof
{
    internal static void Modal(Action open,Action<Window> test)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var app=Application.Current;
        var old=app.Windows.OfType<Window>().Where(w=>w.IsVisible).ToHashSet();
        bool observed=false;
        Exception? error=null;
        var probe=app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            Window? dialog=null;
            try{
                dialog=app.Windows.OfType<Window>().Last(w=>w.IsVisible&&!old.Contains(w));
                observed=true;dialog.UpdateLayout();
                test(dialog);
            }catch(Exception ex){error=ex;}
            finally{if(dialog?.IsVisible==true)dialog.Close();}
        }));
        try{open();}finally{probe.Abort();}
        if(error!=null)throw new InvalidDataException("对话框回归检查失败",error);
        if(!observed)throw new InvalidDataException("没有打开预期的对话框");
    }
    internal static T Field<T>(this Window w,string name) where T:FrameworkElement =>
        App.UiTree(w).OfType<T>().Single(x=>x.Name==name);
    internal static void Record(this Window w,string name,Action<Window,string,int,int> view)
    {
        w.UpdateLayout();
        var frame=(FrameworkElement)w.Content;
        view(w,name,(int)Math.Ceiling(frame.ActualWidth+frame.Margin.Left+frame.Margin.Right),(int)Math.Ceiling(frame.ActualHeight+frame.Margin.Top+frame.Margin.Bottom));
    }
    internal static async Task ModalAsync(Action open,Func<Window,Task> exercise)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var app=Application.Current;
        var old=app.Windows.OfType<Window>().Where(w=>w.IsVisible).ToHashSet();
        bool started=false;
        var result=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe=app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(async()=>{
            Window? w=null;
            started=true;
            try{
                w=app.Windows.OfType<Window>().Last(dialog=>dialog.IsVisible&&!old.Contains(dialog));
                w.UpdateLayout();
                await exercise(w);result.TrySetResult();
            }catch(Exception e){result.TrySetException(e);}
            finally{if(w?.IsVisible==true)w.Close();}
        }));
        try{open();}finally{probe.Abort();}
        if(!started)throw new InvalidDataException("未弹出预期的窗口");
        await result.Task;
    }
    internal static async Task Until(Func<bool> ready,string label)
    {
        for(int i=0;i<600&&!ready();i++)await Task.Delay(25);
        if(!ready())throw new TimeoutException(label);
    }
    internal static void Press(this Window w,string name)
    {
        var btn=App.UiTree(w).OfType<Button>().SingleOrDefault(b=>Equals(b.Content,name)&&b.IsVisible);
        if(btn==null)throw new InvalidDataException("未找到可见按钮 "+name+" @ "+w.Title);
        Press(btn);
    }
    internal static void Press(Button b)
    {
        if(!b.IsEnabled)throw new InvalidDataException("禁用按钮 "+b.Content);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    internal static void RunItem(this object[] items,string name)
    {
        var m=items.OfType<MenuItem>().Single(x=>Equals(x.Header,name));
        if(!m.IsEnabled)throw new InvalidDataException("禁用菜单 "+name);
        m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    internal static byte[] Bytes(BitmapSource b)
    {
        var dst=new byte[b.PixelWidth*b.PixelHeight*4];
        new FormatConvertedBitmap(b,PixelFormats.Pbgra32,null,0).CopyPixels(dst,b.PixelWidth*4,0);
        return dst;
    }
    internal static bool Same(BitmapSource a, BitmapSource b)=>a.PixelWidth==b.PixelWidth&&a.PixelHeight==b.PixelHeight&&Bytes(a).SequenceEqual(Bytes(b));
}

internal sealed partial class App
{
    async System.Threading.Tasks.Task RouteProof(string root,Action<Window,string,int,int> view)
    {
        await PageStudio.QueueProof(this,root,view);
        await Artboard.FileCommands(this,root,view);
        await SheetPrint.CheckDialog(this,root,view);
        await MailProof(root,view);
        await PreferenceRoutes(root,view);
        await Artboard.SampleProof(this,root,view);
        Artboard.CurveProof(root,view);
        Artboard.HandleProof(root);
        await EditorRoutes(root,view);
        await LaunchProof(root,view);
    }
}
