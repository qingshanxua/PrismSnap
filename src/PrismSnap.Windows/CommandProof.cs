using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using static PrismSnap.DialogProof;
namespace PrismSnap;

internal sealed partial class App
{
    Action<string>? ObserveStart;
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern IntPtr SendOwnMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);
    // Exercise real controls; stop at the command boundary before a screenshot, scan or dialog can run.
    async Task CommandProof(string root)
    {
        if(!Testing||hotkeys.Count!=0)throw new InvalidOperationException();
        using var log = new StreamWriter(Path.Combine(root,"commands.tsv")){AutoFlush=true};
        void Check(string key,bool pass,string detail){
            log.WriteLine($"commands.{key}\t{(pass?"PASS":"FAIL")}\t{detail}");
            if(!pass)throw new InvalidOperationException(key+" "+detail);
        }
        var old=P;var prev=handle;bool visible=DockBar.IsVisible;
        var seen=new List<string>();
        object[]? menu=null;
        try{
            P=new(){Folder=root,AutoFold=false,Actions=Array.Empty<string>()};
            DockBar.Build();DockBar.Show();DockBar.UpdateLayout();
            var expected="window active full monitor workarea scroll free fixed multi last ocr pin rec interval open new paste scan stitch pdf lastfolder video picker magnifier ruler angle crosshair focus".Split(' ');
            Modal(()=>Settings(null),w=>{
                var boxes=App.UiTree(w.Field<System.Windows.Controls.Primitives.UniformGrid>("QuickActions")).OfType<CheckBox>().ToArray();
                Check("options",boxes.Length==expected.Length&&boxes.All(c=>c.IsChecked==false)&&expected.All(k=>boxes.Any(b=>b.Name=="Quick_"+k)),"常规设置从空选项中勾选全部 28 个快捷按钮");
                var area=w.Field<System.Windows.Controls.Primitives.UniformGrid>("QuickActions");
                Check("labels",area.ActualWidth>0&&boxes.All(c=>UiLanguage.WidthOf(c.Content.ToString()!,c.FontSize)+27<=area.ActualWidth/area.Columns+1),
                    $"完整显示 28 个中文按钮，{area.Columns} 列，每列宽度 {area.ActualWidth/area.Columns:F1}");
                foreach(var box in boxes)box.IsChecked=true;
                w.Press("确定");
            });
            Check("apply",P.Actions.SequenceEqual(expected),"确定后核对 28 个命令标识和显示顺序");
            DockBar.UpdateLayout();
            ObserveStart=seen.Add;
            Kit.ObserveMenu=(_,items)=>menu=items;
            void Run(string key,Action hit,string cmd){
                seen.Clear();hit();
                Check(key+"."+cmd,seen.SequenceEqual(new[]{cmd}),Names[cmd]+" → "+cmd+"，触发一次");
            }
            foreach(bool mini in new[]{false,true}){
                P.Compact=mini;DockBar.Build();DockBar.UpdateLayout();
                void Click(string key)=>Press(DockBar.Field<Button>(key));
                string prefix=mini?"small":"large";
                Run(prefix,()=>Click("RegionCapture"),"rect");
                foreach(var cmd in expected.Append("editor"))Run(prefix,()=>Click("Capture_"+cmd),cmd);
                menu=null;Click("MoreCaptures");
                var a=menu!.OfType<MenuItem>().Take(Captures.Length).ToArray();
                foreach(var (k,i) in Captures.Select((k,i)=>(k,i)))
                    Run(prefix+".capture",()=>a[i].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,a[i])),k);
                menu=null;Click("Capture_tools");
                var b=menu!.OfType<MenuItem>().Take(Tools.Length+4).ToArray();
                foreach(var (k,i) in Tools.Concat(new[]{"interval","video","scan","stitch"}).Select((k,i)=>(k,i)))
                    Run(prefix+".tools",()=>b[i].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,b[i])),k);
            }
            await TrayProof(seen,Check);
            // A second invisible window owns one temporary key. No keystrokes are generated or
            // sent to the foreground application. Only this process's own palette receives WM_HOTKEY.
            handle=new WindowInteropHelper(DockBar).EnsureHandle();
            var target=HwndSource.FromHwnd(handle)!;
            using var conflict=new HwndSource(new HwndSourceParameters("PrismSnap.CommandTest"){Width=1,Height=1,WindowStyle=0});
            target.AddHook(Hook);
            try{
                string normal="",shifted="",alias="";
                uint vk=0;int number=24;
                for(;number>=17;number--){
                    vk=(uint)KeyInterop.VirtualKeyFromKey(Enum.Parse<Key>("F"+number));
                    if(!RegisterHotKey(conflict.Handle,3051,0x4003,vk))continue;
                    if(!RegisterHotKey(conflict.Handle,3052,0x4007,vk)){UnregisterHotKey(conflict.Handle,3051);continue;}
                    UnregisterHotKey(conflict.Handle,3052);
                    normal="Ctrl+Alt+F"+number;shifted="Ctrl+Alt+Shift+F"+number;alias="Shift+Alt+Ctrl+F"+number;break;
                }
                Check("reserve",normal!="","另一测试窗口已占用 "+normal);
                P.Keys=new(){{"bar",normal}};Bind();
                Check("fallback",Failed.Count==0&&hotkeys.Count==1&&BindingId(KeyOf("bar"))==BindingId(shifted)&&P.Keys["bar"]==normal,"占用时仅对本次运行补 Shift，保留原始设置");
                seen.Clear();
                SendOwnMessage(handle,0x312,hotkeys.Single().Key,(IntPtr)((vk<<16)|7));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check("dispatch",seen.SequenceEqual(new[]{"bar"}),"通过本进程悬浮窗收到的 WM_HOTKEY 核验冲突后的命令");
                P.Keys=new(){{"bar",normal},{"ruler",alias},{"new","bad-shortcut"}};Bind();
                Check("priority",hotkeys.Values.SequenceEqual(new[]{"ruler"})&&Failed.Contains(normal)&&Failed.Contains("bad-shortcut")&&alternate.Count==0,"Shift+Alt+Ctrl 和 Ctrl+Alt+Shift 视为同一组合，指定按键保留，错误格式单独提示");
                UnregisterHotKey(conflict.Handle,3051);Bind();
                Check("retry",hotkeys.Count==2&&Failed.SequenceEqual(new[]{"bad-shortcut"})&&KeyOf("bar")==normal,"占用解除后重新注册原组合和显式指定组合");
                P.Keys=new(){{"bar",normal},{"ruler","Alt+Ctrl+F"+number},{"ghost",shifted},{"active",""}};Bind();
                Check("duplicate",hotkeys.Values.SequenceEqual(new[]{"bar"})&&Failed.Count==2&&alternate.Count==0,"重复绑定不挪用新组合，忽略空键并识别未知命令");
                Unbind();
                Check("release",RegisterHotKey(conflict.Handle,3051,0x4003,vk)&&RegisterHotKey(conflict.Handle,3052,0x4007,vk),"注销后两组按键均可被另一测试窗口注册");
            }finally{
                target.RemoveHook(Hook);Unbind();
                UnregisterHotKey(conflict.Handle,3051);UnregisterHotKey(conflict.Handle,3052);
            }
        }finally{
            ObserveStart=null;Kit.ObserveMenu=null;Failed.Clear();
            handle=prev;P=old;ApplyProfile();DockBar.Build();if(!visible)DockBar.Hide();
        }
    }
}
