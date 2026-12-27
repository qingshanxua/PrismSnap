using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static PrismSnap.Kit;
using SizeI=System.Drawing.Size;
namespace PrismSnap;

internal sealed record SizePreset(int Width,int Height)
{
    public override string ToString()=>$"{Width}  ×  {Height} px";
    internal static List<SizePreset> Standard()=>new(){
        new(320,240),new(400,300),new(640,480),new(800,600),new(1024,768),new(1200,900),new(1280,800),
        new(480,270),new(640,360),new(854,480),new(960,540),new(1024,576),new(1280,720),new(1366,768),
        new(1600,900),new(1920,1080),new(2560,1440),new(3840,2160)
    };
    internal static void Move(ObservableCollection<SizePreset> list,int from,int to)
    {
        if(from<0||to<0||from>=list.Count||to>=list.Count)return;list.Move(from,to);
    }
}
internal sealed partial class Preferences
{
    public List<SizePreset> Sizes {get;set;}=SizePreset.Standard();
}
internal sealed partial class App
{
    internal Window SizePanel(Window? owner,SizeI start,Action<SizeI,List<SizePreset>> save)
    {
        var w=Field(start.Width,121);var h=Field(start.Height,121);
        var presets=new ObservableCollection<SizePreset>(P.Sizes);
        var list=new ListBox{ItemsSource=presets,Height=Math.Min(317,SystemParameters.WorkArea.Height-272),BorderBrush=B(Line),Padding=new Thickness(10),FontSize=15};
        var page=Col(T("固定区域",19,Ink,true),Row(w,T("×",15,Muted).Space(11,0,11),h,T("px",13,Muted).Space(11)).Space(0,13,0,13));
        var win=Dialog(owner,"固定区域大小",469,page.Space(20,18,20,18));win.Topmost=owner==null;
        win.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SizePreset? Read()=>Range(w,1,32766,out int a)&&Range(h,1,32766,out int b)?new(a,b):null;
        void Accept(){if(Read() is {} pair){save(new SizeI(pair.Width,pair.Height),presets.ToList());win.DialogResult=true;}}
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is SizePreset pair){w.Text=pair.Width.ToString();h.Text=pair.Height.ToString();}};
        list.MouseDoubleClick+=(_,_)=>Accept();
        void Move(int dir){
            int i=list.SelectedIndex;if(i<0||i+dir<0||i+dir>=presets.Count)return;
            SizePreset.Move(presets,i,i+dir);list.SelectedIndex=i+dir;list.ScrollIntoView(presets[i+dir]);
        }
        var actions=Col(Btn("添加",()=>{if(Read() is {} p){if(!presets.Contains(p))presets.Add(p);list.SelectedItem=p;list.ScrollIntoView(p);}}),
            Btn("更新所选",()=>{int i=list.SelectedIndex;if(i>=0&&Read() is {} p){presets[i]=p;list.SelectedIndex=i;}}),
            Btn("移除",()=>{if(list.SelectedIndex>=0)presets.RemoveAt(list.SelectedIndex);}),Btn("上移",()=>Move(-1)),Btn("下移",()=>Move(1)),
            Btn("恢复预设",()=>{presets.Clear();foreach(var p in SizePreset.Standard())presets.Add(p);}));
        actions.Width=116;
        var panel=new DockPanel();DockPanel.SetDock(actions,Dock.Right);panel.Children.Add(actions.Space(12));panel.Children.Add(list);page.Children.Add(panel);
        var ok=Btn("确定",Accept,"primary");ok.IsDefault=true;
        var bottom=Row(Btn("重置尺寸",()=>{w.Text="800";h.Text="600";}),Btn("取消",win.Close).Space(13,0,7),ok);
        bottom.HorizontalAlignment=HorizontalAlignment.Right;page.Children.Add(bottom.Space(0,15));
        return win;
    }
    internal SizeI? FixedChoice(SizeI initial)
    {
        SizeI? answer=null;
        SizePanel(null,initial,(size,list)=>{answer=size;P.Width=size.Width;P.Height=size.Height;P.Sizes=list;P.Save();}).ShowDialog();
        return answer;
    }
}
