using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    internal static (TitleBand Template,string Text) CaptionResult(TitleBand style,string text,bool remember)
    {
        string body=text.Trim().Replace("\r\n","\n").Replace('\r','\n');
        return(style with{Body=remember?body:"",Remember=remember},body);
    }

    internal Window CaptureCaption(Window? owner,BitmapSource source,TitleBand initial,Action<TitleBand,BitmapSource> accept)
    {
        var style=initial with{};
        var body=Col().Space(22,19,22,18);
        var window=Dialog(owner,"添加图外标题",Math.Min(552,SystemParameters.WorkArea.Width-12),body);
        var at=DateTime.Now;
        var stage=new Image{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Height=Math.Clamp(SystemParameters.WorkArea.Height-370,92,226)};
        var card=Box(stage,"#DFE7ED",9,10,false);
        var input=new TextBox{Text=style.Body,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=81,Padding=new Thickness(10,8,10,8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,IsEnabled=!style.HeaderOnly,MaxLength=16000};
        var keep=Flag("下次沿用此标题",style.Remember);
        var note=T("",12,Muted);note.TextWrapping=TextWrapping.Wrap;
        double scale=Math.Min(1,Math.Min(840.0/source.PixelWidth,530.0/source.PixelHeight));
        var w=Math.Max(1,(int)Math.Round(scale*source.PixelWidth));
        var h=Math.Max(1,(int)Math.Round(scale*source.PixelHeight));
        var small=scale==1?source:Images.Draw(w,h,c=>c.DrawImage(source,new Rect(0,0,w,h)));
        var clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
        void ShowPreview(){
            clock.Stop();
            try{
                var (_,text)=CaptionResult(style,input.Text,IsOn(keep));
                stage.Source=Artboard.AddTitle(small,style,at,text,scale);
                note.Text=style.HeaderOnly?"仅添加页眉。可从标题选项恢复正文。":"Enter 换行     Ctrl+Enter 确认     Esc 跳过本次标题";
            }catch(Exception ex){note.Text=ex.GetBaseException().Message;}
        }
        void Apply(){
            try{
                var (template,text)=CaptionResult(style,input.Text,IsOn(keep));
                var image=Artboard.AddTitle(source,style,at,text);
                accept(template,image);window.DialogResult=true;
            }catch(Exception ex){note.Text=ex.GetBaseException().Message;}
        }
        var options=Btn("标题选项…",()=>{
            DecorPanel(window,source,true,style with{Body=input.Text},P.Trim,(changed,_,_)=>{
                style=changed with{};input.Text=style.Body;input.IsEnabled=!style.HeaderOnly;ShowPreview();
            },true).ShowDialog();
        });
        var cancel=Btn("跳过",window.Close);cancel.IsCancel=true;
        var ok=Btn(string.IsNullOrWhiteSpace(style.Body)?"添加标题":"更新标题",Apply,"primary");
        var bottom=new DockPanel{LastChildFill=false};
        var actions=Row(cancel,ok.Space(8));DockPanel.SetDock(actions,Dock.Right);
        bottom.Children.Add(actions);bottom.Children.Add(options);
        body.Children.Add(T("图像标题",19,Ink,true));body.Children.Add(card.Space(0,14));
        body.Children.Add(input.Space(0,12));body.Children.Add(keep.Space(0,8));
        body.Children.Add(note.Space(0,5));body.Children.Add(bottom.Space(0,17));
        input.TextChanged+=(_,_)=>{clock.Stop();clock.Start();};
        clock.Tick+=(_,_)=>ShowPreview();
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Apply();}};
        window.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};
        window.Closed+=(_,_)=>clock.Stop();
        ShowPreview();return window;
    }
}
