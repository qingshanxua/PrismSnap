using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;

internal sealed record AppLink(string Name,string Path)
{
    public override string ToString()=>Name;
}
internal sealed partial class Preferences
{
    public List<AppLink> Editors{get;set;}=new();
    public int DefaultEditor{get;set;}
    public bool IndexedClipboard{get;set;}
    public bool AdvancedSave{get;set;}
    public bool ShowSaveProgress{get;set;}
}

internal static partial class ExternalApps
{
    internal static AppLink? Manage(Window? owner,Preferences p,bool choose)
    {
        var catalog=new Catalog(p);
        var entries=catalog.Items;
        var list=new ListBox{Height=200,MinWidth=350,FontSize=14};
        var title=new TextBox{Width=344,MinHeight=31};
        var path=new TextBox{Width=344,MinHeight=31};
        var message=T("",12,"#B34237");message.TextWrapping=TextWrapping.Wrap;
        var panel=Col(T("外部编辑器",20,Ink,true),T("选择应用或维护常用编辑器，星标表示默认应用。",13,Muted).Space(0,4,0,14)).Space(21,18,21,17);
        var dialog=Dialog(owner,"外部编辑器",590,panel);
        var target=(AppLink?)null;
        void Fill(int i)
        {
            list.ItemsSource=entries.Select((e,index)=>(index==catalog.Primary?"★   ":"     ")+e.Name).ToArray();
            list.SelectedIndex=entries.Count==0?-1:Math.Clamp(i,0,entries.Count-1);
        }
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedIndex is int i&&i>=0&&i<entries.Count){title.Text=entries[i].Name;path.Text=entries[i].Path;}
        };
        void Pick(){
            var open=new OpenFileDialog{Title="选择图片编辑器",Filter="Windows 应用|*.exe",CheckFileExists=true};
            if(open.ShowDialog(dialog)!=true)return;
            path.Text=open.FileName;title.Text=Path.GetFileNameWithoutExtension(open.FileName);message.Text="";
        }
        void Update(bool add)
        {
            try{Fill(catalog.Change(title.Text,path.Text,add?-1:list.SelectedIndex));message.Text="";}
            catch(Exception ex){message.Text=ex.GetBaseException().Message;}
        }
        void Move(int direction)
        {
            if(list.SelectedIndex>=0)Fill(catalog.Move(list.SelectedIndex,direction));
        }
        void Remove()
        {
            int i=list.SelectedIndex;if(i<0)return;
            if(MessageBox.Show(dialog,"从列表中移除“"+entries[i].Name+"”？","外部编辑器",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            catalog.Remove(i);
            title.Clear();path.Clear();Fill(i);
        }
        void Apply(bool launch)
        {
            if(launch&&list.SelectedIndex<0){message.Text="请先选中一个编辑器。";return;}
            if(launch)target=entries[list.SelectedIndex];
            catalog.Apply(p);dialog.DialogResult=true;
        }
        var buttons=Col(Btn("上移",()=>Move(-1)),Btn("下移",()=>Move(1)),Btn("设为默认",()=>{if(list.SelectedIndex>=0){catalog.Primary=list.SelectedIndex;Fill(catalog.Primary);}}),Btn("移除",Remove));
        panel.Children.Add(Row(list,buttons.Space(14)));
        panel.Children.Add(Row(T("名称").Space(0,0,12),title,Btn("添加",()=>Update(true)).Space(8)).Space(0,13));
        panel.Children.Add(Row(T("路径").Space(0,0,12),path,Btn("选择…",Pick).Space(8),Btn("更新",()=>Update(false))).Space(0,9));
        panel.Children.Add(message.Space(0,6));
        var footer=Row(Btn("取消",dialog.Close),Btn("保存列表",()=>Apply(false),choose?"flat":"primary").Space(8));
        if(choose)footer.Children.Add(Btn("用选中的程序打开",()=>Apply(true),"primary").Space(8));
        footer.HorizontalAlignment=HorizontalAlignment.Right;
        panel.Children.Add(footer.Space(0,10));Fill(catalog.Primary);
        dialog.ShowDialog();return target;
    }
    internal static Guid? TestReceiver;
    internal static void Open(Window? owner,Preferences p,BitmapSource image,AppLink? link=null,bool prompt=true,string? saved=null)
    {
        if(link==null){
            if(!prompt&&p.Editors.Count>0)link=p.Editors[Math.Clamp(p.DefaultEditor,0,p.Editors.Count-1)];
            else link=Manage(owner,p,true);
        }
        if(link==null)return;
        if(!File.Exists(link.Path)||!link.Path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!Path.IsPathFullyQualified(link.Path))
            throw new IOException("外部程序已移动，请重新选择。");
        string tmp;
        if(saved==null){
            string folder=Directory.CreateDirectory(App.Testing?p.Folder:Path.Combine(Path.GetTempPath(),"PrismSnap2","Export")).FullName;
            tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".png");
            Images.Save(tmp,image);
        }else{
            tmp=Path.GetFullPath(saved);
            if(!File.Exists(tmp))throw new FileNotFoundException("文件不存在。",tmp);
        }
        try{
            var launch=Request(link,tmp);
            if(App.Testing){
                if(TestReceiver is not {} code||!string.Equals(launch.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("仅限本次测试的图像接收端。");
                launch.WindowStyle=ProcessWindowStyle.Hidden;launch.CreateNoWindow=true;
                launch.ArgumentList.Insert(0,code.ToString("N"));launch.ArgumentList.Insert(0,"--proof-forward");
            }
            using var process=Process.Start(launch)??throw new InvalidOperationException("未能启动编辑器。");
            if(App.Testing&&(!process.WaitForExit(10000)||process.ExitCode!=0))throw new IOException("接收端未确认文件。");
        }catch{if(saved==null&&File.Exists(tmp))File.Delete(tmp);throw;}
    }
}
