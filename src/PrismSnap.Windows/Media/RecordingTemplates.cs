using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace PrismSnap;

internal sealed class RecordingTemplates
{
    internal readonly ObservableCollection<string> Items;
    internal RecordingTemplates(IEnumerable<string> prior)
    {
        Items=new(prior);
    }
    internal static string Check(string value)
    {
        string name=value.Trim();
        if(string.IsNullOrWhiteSpace(name)||name.Trim('.').Length==0||name.Length>165||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new ArgumentException("请检查文件名模板长度与字符。");
        _=CaptureEngine.FileName?.Invoke(name,DateTime.Today,1,1920,1080);
        return name;
    }
    internal int Put(int index,string text)
    {
        string item=Check(text);
        if(Items.Where((_,i)=>i!=index).Contains(item,StringComparer.OrdinalIgnoreCase))throw new ArgumentException("该模板已在列表中。");
        if(index<0){Items.Add(item);return Items.Count-1;}
        Items[index]=item;return index;
    }
    internal int Shift(int index,int offset)
    {
        int next=index+offset;
        if(index<0||next<0||next>=Items.Count)return index;
        Items.Move(index,next);return next;
    }
    internal int Remove(int index)
    {
        if(index<0)return -1;
        Items.RemoveAt(index);return Math.Min(index,Items.Count-1);
    }
}

public partial class RecorderWindow
{
    Window PatternDialog(Window owner,IEnumerable<string> templates,string value,Action<string,List<string>> changed)
    {
        var dlg=PanelFor("录制文件名模板","每一种模板都能预览，保存选项后生效。",out var panel,out var buttons,out var status,635);
        if(owner.IsVisible)dlg.Owner=owner;
        var collection=new RecordingTemplates(templates);
        var rows=new ListBox{ItemsSource=collection.Items,Height=162,FontSize=14,Padding=new Thickness(7)};
        panel.Children.Add(rows);
        var edit=Entry(value,403);
        var sample=Words("",14,true,"#167266");
        var keys=Words("###  连续编号     @  随机字符     $Y $M $D  年月日     $H $N $S  时分秒",12);
        keys.Margin=new Thickness(0,10,0,8);panel.Children.Add(keys);
        Pair(panel,"文件名模板",edit);Pair(panel,"输出预览",sample);
        void Preview(){
            try{var pattern=RecordingTemplates.Check(edit.Text);sample.Text=(CaptureEngine.FileName?.Invoke(pattern,DateTime.Now,prefs.Count,prefs.FixedWidth,prefs.FixedHeight)??pattern)+Session.Suffix(Format.SelectedIndex);status.Text="";}
            catch(Exception ex){sample.Text="";status.Text=ex.Message;}
        }
        rows.SelectionChanged+=(_,_)=>{if(rows.SelectedItem is string s)edit.Text=s;};
        edit.TextChanged+=(_,_)=>Preview();
        void Put(int index){
            try{int n=collection.Put(index,edit.Text);rows.SelectedIndex=n;rows.ScrollIntoView(rows.SelectedItem);Preview();}
            catch(Exception ex){status.Text=ex.Message;}
        }
        panel.Children.Add(Across(Cmd("添加",()=>Put(-1)),Cmd("更新",()=>{if(rows.SelectedIndex>=0)Put(rows.SelectedIndex);}),
            Cmd("上移",()=>rows.SelectedIndex=collection.Shift(rows.SelectedIndex,-1)),Cmd("下移",()=>rows.SelectedIndex=collection.Shift(rows.SelectedIndex,1)),
            Cmd("移除",()=>rows.SelectedIndex=collection.Remove(rows.SelectedIndex))));
        buttons.Children.Add(Cmd("取消",dlg.Close));
        buttons.Children.Add(Cmd("使用模板",()=>{
            try{changed(RecordingTemplates.Check(edit.Text),collection.Items.ToList());dlg.DialogResult=true;}
            catch(Exception ex){status.Text=ex.Message;}
        },true));
        rows.SelectedIndex=collection.Items.IndexOf(value);Preview();return dlg;
    }
}