using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Windows.Controls;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class App
{
    // https://learn.microsoft.com/windows/win32/api/winreg/nf-winreg-regloadappkeyw
    [DllImport("advapi32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int RegLoadAppKeyW(string path,out SafeRegistryHandle handle,uint access,uint options,uint reserved);
    RegistryKey? privateSettings;
    void StartupProof(string root)
    {
        if(!Testing||!Path.IsPathFullyQualified(root)||root.StartsWith(@"\\")||SettingsRoot!=null)
            throw new InvalidOperationException("An isolated local registry is required");
        using var log=new StreamWriter(Path.Combine(root,"startup.tsv")){AutoFlush=true};
        void Check(string id,bool pass,string text){
            log.WriteLine($"startup.{id}\t{(pass?"PASS":"FAIL")}\t{text}");
            if(!pass)throw new InvalidDataException(text);
        }
        string location=Path.Combine(root,"preferences-"+Guid.NewGuid().ToString("N")+".dat");
        if(File.Exists(location)||Directory.Exists(location))throw new InvalidOperationException("Use a fresh fixture");
        void WithSettings(Action<RegistryKey> inspect)
        {
            const uint readWrite=0x2001f,processPrivate=1;
            var error=RegLoadAppKeyW(location,out var handle,readWrite,processPrivate,0);
            if(error!=0)throw new Win32Exception(error);
            using(handle)
            using(var local=RegistryKey.FromHandle(handle)){
                privateSettings=local;
                try{inspect(local);local.Flush();}
                finally{privateSettings=null;}
            }
        }
        var old=P;
        try{
            P=new(){Folder=root};ApplyProfile();
            WithSettings(local=>{
                using var run=local.CreateSubKey(StartKey);
                run.SetValue("KeepMe","fixture",RegistryValueKind.String);
                Check("blank",!LoginEnabled()&&run.ValueCount==1,"本次自建的独立注册表为空，仅有一项用于验证保留行为的标记");
                Modal(()=>Settings(null),w=>{
                    var flag=w.Field<CheckBox>("StartWhenSignedIn");
                    Check("off",flag.IsChecked==false,"首次打开登录启动未勾选");
                    flag.IsChecked=true;w.Press("取消");
                });
                Check("cancel",!LoginEnabled()&&run.ValueCount==1,"勾选后取消不写入");
                Modal(()=>Settings(null),w=>{
                    w.Field<CheckBox>("StartWhenSignedIn").IsChecked=true;
                    w.Field<CheckBox>("StartInTray").IsChecked=true;
                    w.Press("应用");
                    Check("on",LoginEnabled()&&w.IsVisible&&P.StartHidden&&run.GetValueKind("PrismSnap2")==RegistryValueKind.String&&
                        run.GetValue("PrismSnap2") as string=="\""+Environment.ProcessPath+"\" --tray","应用写入独立配置文件，类型和程序路径、引号、启动参数逐字核对");
                    w.Press("取消");
                });
            });
            WithSettings(local=>{
                using var run=local.OpenSubKey(StartKey)!;
                Check("loaded",run.ValueCount==2&&LoginEnabled()&&P.StartHidden,"关闭独立注册表全部句柄，重新装入文件后读回相同的启用状态");
                Modal(()=>Settings(null),w=>{
                    var boot=w.Field<CheckBox>("StartWhenSignedIn");
                    var tray=w.Field<CheckBox>("StartInTray");
                    Check("restore",boot.IsChecked==true&&tray.IsChecked==true,"重开偏好设置显示随登录启动和隐藏到托盘");
                    boot.IsChecked=false;tray.IsChecked=false;w.Press("确定");
                });
                Check("removed",!P.StartHidden&&!LoginEnabled()&&run.ValueCount==1&&(string?)run.GetValue("KeepMe")=="fixture","取消启动只移除自己的值，保留其他条目");
            });
            Check("closed",SettingsRoot==null&&File.Exists(location)&&new FileInfo(location).Length>0,"测试后释放私有文件，未读写实际登录项");
        }finally{privateSettings=null;P=old;ApplyProfile();DockBar.Build();}
    }
}