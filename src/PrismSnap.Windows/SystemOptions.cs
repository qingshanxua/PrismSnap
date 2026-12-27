using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class App
{
    // Seven system capture gestures. Keep the remaining shortcuts independent.
    internal static readonly Dictionary<string,string> ClassicCaptureKeys=new()
    {
        ["active"]="Alt+PrintScreen",["window"]="Shift+PrintScreen",["rect"]="Ctrl+PrintScreen",
        ["free"]="Ctrl+Shift+PrintScreen",["full"]="PrintScreen",["scroll"]="Ctrl+Alt+PrintScreen",["fixed"]="Ctrl+Alt+Shift+PrintScreen"
    };
    internal static KeyGesture ParseShortcut(string value)
    {
        var g=(KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(value)!;
        if(g.Key==Key.None||KeyInterop.VirtualKeyFromKey(g.Key)==0)throw new ArgumentException(value);
        return g;
    }
    internal static string FormatShortcut(KeyGesture key)
    {
        // WPF serializes VK_SNAPSHOT as Snapshot on some runtime builds.
        // Keep the UI spelling consistent with the preset, including on key-up.
        string raw=new KeyGestureConverter().ConvertToInvariantString(key)??"";
        return key.Key==Key.Snapshot ? raw.Replace("Snapshot","PrintScreen",StringComparison.OrdinalIgnoreCase) : raw;
    }
    internal static string BindingId(string value)
    {
        var g=ParseShortcut(value);return $"{(int)g.Modifiers}+{KeyInterop.VirtualKeyFromKey(g.Key)}";
    }
    static void SetKeys(Dictionary<string,TextBox> fields,IReadOnlyDictionary<string,string> keys,bool preset=false)
    {
        foreach(var pair in fields){
            if(keys.TryGetValue(pair.Key,out string? raw))pair.Value.Text=raw;
            else if(!preset)pair.Value.Clear();
        }
    }
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"棱镜截图 2.lnk");
    static bool UpdateLink(string path,bool create)
    {
        if(!Path.IsPathFullyQualified(path)||!Path.GetExtension(path).Equals(".lnk",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("请选择本地快捷方式文件。");
        var src=Environment.ProcessPath??throw new IOException("程序路径不可用。");
        bool exists=File.Exists(path);
        if(!exists&&!create)return false;
        object? instance=null,shortcut=null;
        try{
            var shell=Type.GetTypeFromProgID("WScript.Shell",true)!;
            instance=Activator.CreateInstance(shell)!;
            shortcut=((dynamic)instance).CreateShortcut(path);
            dynamic link=shortcut;
            if(exists){
                string old=link.TargetPath;
                if(!string.Equals(old,src,StringComparison.OrdinalIgnoreCase))throw new IOException("该位置有同名快捷方式指向其他程序，请先重命名。");
                if(!create){File.Delete(path);return false;}
            }
            if(create){
                link.TargetPath=src;
                link.WorkingDirectory=Path.GetDirectoryName(src)!;
                link.Description="棱镜截图 2  ·  截图与录屏";
                link.IconLocation=src+",0";
                link.Save();
            }
            return File.Exists(path);
        }finally{
            if(shortcut!=null&&Marshal.IsComObject(shortcut))Marshal.FinalReleaseComObject(shortcut);
            if(instance!=null&&Marshal.IsComObject(instance))Marshal.FinalReleaseComObject(instance);
        }
    }
    static Button ShortcutButton()
    {
        Button btn=null!;
        string Label()=>File.Exists(DesktopLink)?"移除桌面快捷方式":"创建桌面快捷方式";
        btn=Btn(Label(),()=>{
            if(Testing)return;
            bool remove=File.Exists(DesktopLink);
            if(remove&&MessageBox.Show("移除指向当前程序的桌面快捷方式？","棱镜截图",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            try{UpdateLink(DesktopLink,!remove);btn.Content=Label();}
            catch(Exception ex){Warn(ex.GetBaseException().Message);}
        });return btn;
    }
    void TogglePalette()
    {
        if(busy)return;
        if(DockBar.IsVisible&&!DockBar.IsRetracted){DockBar.Hide();return;}
        DockBar.Reveal();if(!Testing)DockBar.Activate();
    }
    internal static bool OpenBarWhenStarting(IEnumerable<string> args,bool hide)=>!args.Contains("--tray")||!hide;
    internal static void LoginSetting(bool enabled,string path,Action<string,string?> write)
        =>write("PrismSnap2",enabled?"\""+path+"\" --tray":null);
    const string StartKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    // Tests may only use a private file-backed registry. Never fall back to HKCU in a test.
    RegistryKey? SettingsRoot=>Testing?privateSettings:Registry.CurrentUser;
    bool LoginEnabled()
    {
        using var rk=SettingsRoot?.OpenSubKey(StartKey);
        return rk?.GetValue("PrismSnap2") is string;
    }
    void ChangeLogin(bool enable)
    {
        using var rk=SettingsRoot?.CreateSubKey(StartKey)??throw new InvalidOperationException("测试模式禁止更改开机设置。");
        var executable=Environment.ProcessPath??throw new IOException("程序路径不可用。");
        LoginSetting(enable,executable,(key,value)=>{
            if(value==null)rk.DeleteValue(key,false);
            else rk.SetValue(key,value,RegistryValueKind.String);
        });
        if(LoginEnabled()!=enable)throw new IOException("设置登录启动失败。");
    }
    internal void CheckSystemOptions(string root)
    {
        string log=Path.Combine(root,"system.tsv");
        void Check(string id,bool ok,string note){
            File.AppendAllText(log,"system."+id+"\t"+(ok?"PASS":"FAIL")+"\t"+note+"\n");if(!ok)throw new Exception(id+" "+note);
        }
        var proposed=new Dictionary<string,string>();
        void Simulate(string key,string? value){if(value==null)proposed.Remove(key);else proposed[key]=value;}
        LoginSetting(true,@"C:\Demo Apps\PrismSnap.exe",Simulate);
        Check("login",proposed.Count==1&&proposed["PrismSnap2"]=="\"C:\\Demo Apps\\PrismSnap.exe\" --tray","含空格程序路径使用引号，登录启动携带托盘参数，操作对象为字典");
        LoginSetting(false,"",Simulate);Check("disable",proposed.Count==0,"取消启动时只移除对应记录");
        Check("trayMode",!OpenBarWhenStarting(new[]{"--tray"},true)&&OpenBarWhenStarting(new[]{"--tray"},false)&&
            OpenBarWhenStarting(Array.Empty<string>(),true),"直接双击仍显示面板，随系统启动可选隐藏或显示");
        var boxes=Names.Keys.ToDictionary(k=>k,_=>new TextBox());
        SetKeys(boxes,new Preferences().Keys);
        SetKeys(boxes,ClassicCaptureKeys,true);
        foreach(var pair in ClassicCaptureKeys){
            var g=ParseShortcut(boxes[pair.Key].Text);
            var modifiers=(pair.Value.Contains("Alt")?1:0)|(pair.Value.Contains("Ctrl")?2:0)|(pair.Value.Contains("Shift")?4:0);
            Check("print."+pair.Key,KeyInterop.VirtualKeyFromKey(g.Key)==44&&(int)g.Modifiers==modifiers,pair.Value+" → "+Names[pair.Key]);
        }
        Check("unique",boxes.Values.Where(b=>b.Text!="").GroupBy(b=>BindingId(b.Text)).All(g=>g.Count()==1)&&boxes["ocr"].Text=="Ctrl+Alt+T","按虚拟键去重，保留识别快捷键");
        SetKeys(boxes,new Preferences().Keys);
        Check("reset",boxes["rect"].Text=="Ctrl+Alt+A"&&boxes["active"].Text=="","恢复快捷键默认值");
        SetKeys(boxes,new Dictionary<string,string>());
        Check("clear",boxes.Values.All(t=>t.Text==""),"清空所有快捷键");
        // This location is inside the isolated test directory, never the user's desktop.
        string local=Path.Combine(root,"program-link.lnk");
        Check("create",UpdateLink(local,true)&&new FileInfo(local).Length>64,"隔离目录创建程序快捷方式");
        Check("remove",!UpdateLink(local,false)&&!File.Exists(local),"校对目标程序路径后移除自己的快捷方式");
        bool before=DockBar.IsVisible;
        TogglePalette();Check("toggle",DockBar.IsVisible!=before,"托盘左键在显示和隐藏间切换");TogglePalette();
        Check("restore",DockBar.IsVisible==before,"第二次操作恢复原状态");
    }
}
