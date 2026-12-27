using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Globalization;
using static PrismSnap.Kit;
namespace PrismSnap;
internal sealed partial class Preferences
{
    public PinProfile Pins{get;set;}=new();
}
internal sealed partial class App
{
    void BindPins()
    {
        Pinned.Defaults=P.Pins;
        Pinned.RecognizeImage=async img=>await OcrStudio.Open(null,img);
        Pinned.SavePinFile=(owner,img)=>{string? path=null;SaveAs(img,owner,p=>path=p);return path;};
        Pinned.WritePinFile=(path,img)=>{ImageCodec.Save(path,img,P);Remember(path);};
        Pinned.OpenAnother=Pin;
        Pinned.Combine=(list,vertical)=>Images.Join(list,vertical,0);
        Pinned.Straighten=img=>Artboard.Deskew(img);
        Pinned.OpenLocation=RevealFile;
        Pinned.TextPrompt=(owner,caption,seed)=>Input(owner,caption,"输入此窗口的标题",seed);
        Pinned.NewCapture=()=>Start("pin");Pinned.PasteNew=PastePin;
        Pinned.Options=PinOptions;
    }
    void PastePin()
    {
        if(Images.Paste() is {} img){Pin(img);return;}
        if(!Images.HasText()){Warn("剪贴板没有图片或文字。");return;}
        var s=Images.TextData();if(s.Length>30000)s=s[..30000];
        var f=new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(P.Pins.Family),P.Pins.Size,B(Ink),1)
            {MaxTextWidth=720,MaxTextHeight=3500,Trimming=TextTrimming.CharacterEllipsis};
        Pin(Images.Draw((int)Math.Ceiling(f.Width)+32,(int)Math.Ceiling(f.Height)+26,d=>d.DrawText(f,new Point(16,13)),Brushes.White));
    }
    internal void PinOptions()
    {
        var p=P.Pins;
        var zoom=Toggle("锁定缩放",p.LockZoom);var percent=Toggle("显示缩放比例",p.ShowZoom);var close=Toggle("显示关闭按钮",p.ShowClose);
        var confirm=Toggle("关闭前提醒保存改动",p.ConfirmClose);var all=Toggle("关闭全部时确认",p.ConfirmAll);
        var top=Toggle("靠近顶部后自动收起",p.AutoHide);var arrange=Toggle("自动贴顶排列",p.AutoArrange);
        var draw=Toggle("直接进入绘图",p.AutoDraw);var edge=Toggle("白色边框",p.WhiteEdge);
        var dash=Toggle("虚线",p.Dashed);var tip=Toggle("平头荧光笔",p.FlatTip);var shadow=Toggle("文字框阴影",p.Shadow);
        var dbl=Choice(PinProfile.Choices,p.DoubleClick);var enter=Choice(PinProfile.Choices,p.Enter);
        var escape=Choice(PinProfile.Choices,p.Escape);var space=Choice(PinProfile.Choices,p.Space);
        var family=new ComboBox{ItemsSource=Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(x=>x).ToArray(),SelectedItem=p.Family,IsEditable=true,MaxWidth=224};
        var size=Field(p.Size,60);var bold=Toggle("粗体",p.Bold);var italic=Toggle("斜体",p.Italic);
        var heading=Field(p.Title,280);
        var panel=Col(T("屏幕贴图",19,Ink,true).Space(0,0,0,12),Row(zoom,percent,close),
            Row(top,arrange),Row(confirm,all),Row(draw,edge),Setting("窗口标题",heading),
            T("移动模式的快捷动作",14,Teal,true).Space(0,12,0,4),Setting("双击",dbl),Setting("Enter",enter),Setting("Esc",escape),Setting("空格",space),
            T("新标注样式",14,Teal,true).Space(0,12,0,4),Row(dash,tip,shadow),Setting("字体",family),Setting("字号",size,bold.Space(12),italic),
            T("在贴图内按 Ctrl 拖动画笔，按 Ctrl 拖动边缘调整画布。",12,Muted).Space(0,10));
        var view=new ScrollViewer{Content=panel,MaxHeight=Math.Min(620,SystemParameters.WorkArea.Height-168),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var root=Col(view).Space(23,18,23,18);
        var dialog=Dialog(Windows.OfType<Pinned>().FirstOrDefault(x=>x.IsActive),"贴图选项",535,root);
        void Reset()
        {
            var d=new PinProfile();
            zoom.IsChecked=d.LockZoom;percent.IsChecked=d.ShowZoom;close.IsChecked=d.ShowClose;confirm.IsChecked=d.ConfirmClose;all.IsChecked=d.ConfirmAll;
            top.IsChecked=d.AutoHide;arrange.IsChecked=d.AutoArrange;draw.IsChecked=d.AutoDraw;edge.IsChecked=d.WhiteEdge;
            dash.IsChecked=d.Dashed;tip.IsChecked=d.FlatTip;shadow.IsChecked=d.Shadow;
            dbl.SelectedIndex=d.DoubleClick;enter.SelectedIndex=d.Enter;escape.SelectedIndex=d.Escape;space.SelectedIndex=d.Space;
            family.Text=d.Family;size.Text=d.Size.ToString(CultureInfo.InvariantCulture);bold.IsChecked=d.Bold;italic.IsChecked=d.Italic;heading.Text=d.Title;
        }
        var buttons=Row(Btn("恢复默认",Reset),Btn("取消",dialog.Close),Btn("应用",()=>{
            if(!Range(size,6,360,out int value))return;
            p.LockZoom=IsOn(zoom);p.ShowZoom=IsOn(percent);p.ShowClose=IsOn(close);p.AutoDraw=IsOn(draw);p.AutoArrange=IsOn(arrange);p.AutoHide=IsOn(top);
            p.ConfirmClose=IsOn(confirm);p.ConfirmAll=IsOn(all);p.WhiteEdge=IsOn(edge);p.DoubleClick=dbl.SelectedIndex;p.Enter=enter.SelectedIndex;p.Escape=escape.SelectedIndex;p.Space=space.SelectedIndex;
            p.Dashed=IsOn(dash);p.FlatTip=IsOn(tip);p.Shadow=IsOn(shadow);p.Title=heading.Text;p.Size=value;p.Family=family.Text;p.Bold=IsOn(bold);p.Italic=IsOn(italic);
            P.Save();foreach(var pin in Windows.OfType<Pinned>().ToArray())pin.UpdateOptions();dialog.Close();
        },"primary"));
        buttons.HorizontalAlignment=HorizontalAlignment.Right;root.Children.Add(buttons.Space(0,12));
        dialog.ShowDialog();
    }
}
