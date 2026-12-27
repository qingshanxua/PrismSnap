using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PrismSnap;

internal sealed partial class Preferences
{
    public List<string> Swatches {get;set;}=InkSet.Defaults.ToList();
}
internal sealed class InkSet
{
    internal static readonly string[] Defaults={"#EA4946","#F79431","#F6D339","#22B78F","#287BEA","#8359DA","#172635","#FFFFFF"};
    public readonly List<string> Values;
    public int Index;
    internal InkSet(IEnumerable<string>? entries)
    {
        Values=(entries??Defaults).Where(Valid).Select(x=>x.ToUpperInvariant()).Distinct().Take(48).ToList();
        if(Values.Count==0)Values.AddRange(Defaults);
    }
    internal static bool Valid(string? s)=>s!=null&&s.Length==7&&s[0]=='#'&&s.Skip(1).All(Uri.IsHexDigit);
    internal void Change(string op,string color="")
    {
        if(op is "add" or "insert" or "edit"){
            if(!Valid(color))throw new ArgumentException("输入六位十六进制颜色，例如 #147D74。");
            color=color.ToUpperInvariant();
            int i=Values.IndexOf(color);
            if(i>=0&&(op!="edit"||i!=Index)){Index=i;return;}
            if(op!="edit"&&Values.Count>=48)throw new InvalidOperationException("最多可保留 48 种颜色。");
        }
        switch(op){
            case "add":Values.Add(color);Index=Values.Count-1;break;
            case "insert":Values.Insert(Index,color);break;
            case "edit":Values[Index]=color;break;
            case "delete":if(Values.Count>1)Values.RemoveAt(Index);Index=Math.Min(Index,Values.Count-1);break;
            case "up":case "down":
                int j=Index+(op=="up"?-1:1);
                if(j>=0&&j<Values.Count){(Values[Index],Values[j])=(Values[j],Values[Index]);Index=j;}
                break;
            case "reset":Values.Clear();Values.AddRange(Defaults);Index=0;break;
        }
    }
}
public partial class Artboard
{
    readonly StackPanel colorsRow=new(){Orientation=Orientation.Horizontal};
    void RefreshSwatches()
    {
        var set=new InkSet((Application.Current as App)?.P.Swatches);
        colorsRow.Children.Clear();chips.Clear();
        foreach(var c in set.Values.Take(8)){
            var chip=new Border{Width=23,Height=23,CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1.5),
                BorderBrush=c==ink?Brush(c=="#FFFFFF"?"#647186":c):Brushes.Transparent,Padding=new Thickness(2),
                Child=new Ellipse{Fill=Brush(c),Stroke=c=="#FFFFFF"?Edge:null,StrokeThickness=1},VerticalAlignment=VerticalAlignment.Center};
            var color=Btn(chip,()=>SetInk(c),c+"   ·   右键管理预设");
            color.Background=Brushes.Transparent;color.Padding=new Thickness(0);color.Margin=new Thickness(0);color.BorderThickness=new Thickness(0);color.Height=29;
            color.PreviewMouseRightButtonUp+=(_,args)=>{args.Handled=true;PresetInk(c);};
            colorsRow.Children.Add(color);chips[c]=chip;
        }
    }
    void PresetInk(string? select=null)
    {
        var prefs=((App)Application.Current).P;
        var set=new InkSet(prefs.Swatches);
        set.Index=Math.Max(0,set.Values.IndexOf(select??ink));
        var header=Label("工具栏显示前八种颜色。右键色块可管理全部预设。",12);
        var panel=Kit.Col(header);
        var sheet=Sheet("预设颜色",panel,Window.GetWindow(this),520);
        var list=new WrapPanel{Margin=new Thickness(4)};
        panel.Children.Add(new ScrollViewer{Content=list,Height=142,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Brush("#F0F5F7"),Margin=new Thickness(0,12,0,10)});
        var chip=new Border{Width=36,Height=28,BorderBrush=Edge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4)};
        var code=new TextBox{Width=111};
        var error=Label("",12);error.Foreground=Brush("#B44325");
        code.TextChanged+=(_,_)=>{if(InkSet.Valid(code.Text))chip.Background=Brush(code.Text);};
        void List()
        {
            list.Children.Clear();code.Text=set.Values[set.Index];error.Text="";
            for(int i=0;i<set.Values.Count;i++){
                int idx=i;var color=set.Values[i];var tile=new Border{Width=37,Height=30,CornerRadius=new CornerRadius(5),Background=Brush(color)};
                var b=Btn(tile,()=>{set.Index=idx;List();},color);
                b.Background=Brushes.Transparent;b.Padding=new Thickness(3);b.Margin=new Thickness(2);b.BorderThickness=new Thickness(2);
                b.BorderBrush=i==set.Index?Accent:Brushes.Transparent;b.Height=41;
                b.MouseDoubleClick+=(_,_)=>sheet.DialogResult=true;list.Children.Add(b);
            }
        }
        void Act(string op)
        {
            try{set.Change(op,code.Text.Trim());List();}catch(Exception ex){error.Text=ex.Message;}
        }
        var choose=Btn("调色器…",()=>{
            using var d=new System.Windows.Forms.ColorDialog{FullOpen=true};
            if(InkSet.Valid(code.Text)){
                var c=Brush(code.Text).Color;d.Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B);
            }
            if(d.ShowDialog()==System.Windows.Forms.DialogResult.OK)code.Text=$"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}";
        });
        var screen=Btn("屏幕取色",()=>{if(Snip.SampleScreenColor() is {} c)code.Text=$"#{c.R:X2}{c.G:X2}{c.B:X2}";});
        panel.Children.Add(Kit.Row(chip,code.Space(10),choose,screen,Btn("当前画笔",()=>code.Text=ink)));
        panel.Children.Add(Kit.Row(Btn("添加",()=>Act("add")),Btn("插入",()=>Act("insert")),Btn("更新",()=>Act("edit")),Btn("删除",()=>Act("delete")),Btn("前移",()=>Act("up")),Btn("后移",()=>Act("down")),Btn("重置",()=>Act("reset"))).Space(0,10));
        panel.Children.Add(error.Space(0,6));
        Buttons(sheet,panel,"应用颜色",()=>InkSet.Valid(code.Text));List();
        if(sheet.ShowDialog()!=true)return;
        prefs.Swatches=set.Values.ToList();prefs.Save();RefreshSwatches();SetInk(code.Text.ToUpperInvariant());
    }
}
