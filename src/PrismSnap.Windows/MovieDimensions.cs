using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static PrismSnap.Kit;

namespace PrismSnap;

// Only the editor's coordinate space changes. Re-encoding happens at export.
internal static class MovieDimensions
{
    internal static readonly (int W,int H)[] Standard={
        (480,360),(640,480),(720,480),(800,600),(1280,800),(1920,1080)
    };
    internal static MediaInfo? Choose(Window owner,MediaInfo info)
    {
        var original=new RadioButton{Content="原始尺寸",Name="Original",IsChecked=true,GroupName="Resolution",
            FontWeight=FontWeights.SemiBold,VerticalContentAlignment=VerticalAlignment.Center};
        var smaller=new RadioButton{Content="较小尺寸",Name="Reduce",GroupName="Resolution",
            FontWeight=FontWeights.SemiBold,VerticalContentAlignment=VerticalAlignment.Center};
        var custom=new ComboBox{Name="Preset",MinHeight=31,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        foreach(string label in new[]{"自定义像素尺寸","25%","33%","50%","75%"})custom.Items.Add(label);
        foreach(var (w,h) in Standard){
            var item=new ComboBoxItem{Content=$"{w} × {h} px",IsEnabled=w<=info.Width&&h<=info.Height};
            if(!item.IsEnabled)item.ToolTip="超过原始尺寸";
            custom.Items.Add(item);
        }
        var width=new TextBox{Name="PixelWidth",Width=94,MaxLength=5,TextAlignment=TextAlignment.Center,ToolTip="编辑宽度"};
        var height=new TextBox{Name="PixelHeight",Width=94,MaxLength=5,TextAlignment=TextAlignment.Center,ToolTip="编辑高度"};
        var ratio=new CheckBox{Name="Locked",Content="保持宽高比",IsChecked=true};
        var controls=Col(custom,Row(width,T("×",16,Muted).Space(13,0,13),height,T("px",12,Muted).Space(9,0)).Space(0,10),ratio.Space(1,11,0,0));
        var preview=new Border{Width=1,Height=1,Background=B("#B0E2D9"),BorderBrush=B(Teal),BorderThickness=new Thickness(1.2),
            CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var sourceFrame=new Border{BorderBrush=B("#A1BBC2"),BorderThickness=new Thickness(1),Child=preview,Background=Brushes.White,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var visual=new Grid{Width=120,Height=84,VerticalAlignment=VerticalAlignment.Center};
        visual.Children.Add(sourceFrame);
        var result=T("",14,Ink,true);result.Name="Working";result.HorizontalAlignment=HorizontalAlignment.Center;
        var note=T("实际编辑尺寸",12,Muted);note.HorizontalAlignment=HorizontalAlignment.Center;
        var summary=Col(note,visual.Space(0,9,0,8),result);summary.Width=134;summary.VerticalAlignment=VerticalAlignment.Center;
        var columns=new DockPanel();
        DockPanel.SetDock(summary,Dock.Right);columns.Children.Add(summary.Space(15,0,0));columns.Children.Add(controls);
        var caption=T("标注和缩放以编辑尺寸为准，原视频保持不变。",13,Muted);caption.TextWrapping=TextWrapping.Wrap;
        var warning=T("",12,Muted);warning.TextWrapping=TextWrapping.Wrap;warning.Name="Feedback";
        var raw=Row(original,T($"{info.Width} × {info.Height} px",14,Teal,true).Space(16,0));
        var card=Box(Col(raw.Space(0,1,0,15),new Border{Height=1,Background=B(Line)},smaller.Space(0,15,0,9),columns,warning.Space(0,12,0,0)),pad:18);
        var root=Col(Row(Glyph("rec",22,Teal),T("选择编辑尺寸",19,Ink,true).Space(10,0)),caption.Space(0,8,0,18),card).Space(22,20,22,18);
        var pane=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Max(250,SystemParameters.WorkArea.Height-75)};
        var win=Dialog(owner,"视频编辑尺寸",520,pane);
        MediaInfo? target=null;
        var accept=Btn("开始编辑",()=>{if(target!=null)win.DialogResult=true;},"primary");accept.IsDefault=true;
        var footer=Row(Btn("取消",win.Close).Space(0,0,10),accept);footer.HorizontalAlignment=HorizontalAlignment.Right;
        root.Children.Add(footer.Space(0,17));
        double scale=Math.Min(118d/info.Width,82d/info.Height);
        sourceFrame.Width=Math.Max(3,info.Width*scale+2);sourceFrame.Height=Math.Max(3,info.Height*scale+2);
        bool updating=false;
        int Even(double n)=>Math.Max(2,(int)Math.Round(n/2,MidpointRounding.AwayFromZero)*2);
        void Update(){
            if(updating)return;
            bool reduce=smaller.IsChecked==true;
            controls.IsEnabled=reduce;
            target=null;
            warning.Foreground=B(Muted);warning.Text="缩小后，奇数宽高会向下取整为偶数。";
            int w=info.Width,h=info.Height;
            if(reduce){
                int.TryParse(width.Text,out w);int.TryParse(height.Text,out h);
            }
            if(!reduce)target=info;
            else if(w>=2&&h>=2&&w<=info.Width&&h<=info.Height){
                try{target=info.WithCanvas(w&~1,h&~1);}catch(InvalidDataException){}
            }
            if(target==null){
                warning.Text="请输入有效宽高，范围从 2 像素到原片尺寸。";warning.Foreground=B("#B63B26");result.Text="—";
                preview.Visibility=Visibility.Hidden;
            }else{
                result.Text=$"{target.Width} × {target.Height}";
                preview.Visibility=Visibility.Visible;
                preview.Width=Math.Max(1,target.Width*scale);preview.Height=Math.Max(1,target.Height*scale);
            }
            accept.IsEnabled=target!=null;
        }
        void Preset(){
            int index=custom.SelectedIndex;
            if(updating||index<=0){Update();return;}
            updating=true;
            int w,h;
            if(index<=4){
                double p=new[]{.25,.33,.5,.75}[index-1];
                w=Even(info.Width*p);h=Even(info.Height*p);ratio.IsChecked=true;
            }else{
                (w,h)=Standard[index-5];ratio.IsChecked=(long)w*info.Height==(long)h*info.Width;
            }
            width.Text=w.ToString();height.Text=h.ToString();
            updating=false;Update();
        }
        void Changed(bool byWidth){
            if(updating)return;
            updating=true;custom.SelectedIndex=0;
            if(ratio.IsChecked==true&&int.TryParse(byWidth?width.Text:height.Text,out int n)&&n>=2&&n<=(byWidth?info.Width:info.Height)){
                if(byWidth)height.Text=Math.Min(info.Height&~1,Even(n*(double)info.Height/info.Width)).ToString();
                else width.Text=Math.Min(info.Width&~1,Even(n*(double)info.Width/info.Height)).ToString();
            }
            updating=false;Update();
        }
        original.Checked+=(_,_)=>Update();smaller.Checked+=(_,_)=>Update();
        custom.SelectionChanged+=(_,_)=>Preset();
        ratio.Checked+=(_,_)=>Changed(true);
        width.TextChanged+=(_,_)=>Changed(true);height.TextChanged+=(_,_)=>Changed(false);
        custom.SelectedIndex=3;Update();
        return win.ShowDialog()==true?target:null;
    }
}
