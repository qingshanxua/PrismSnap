using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using Microsoft.Win32;

namespace PrismSnap;
public partial class TimelineWindow
{
    // Supply a file picker independently from the decision dialog, so an aborted
    // Save As is handled exactly like any other unsuccessful write.
    Func<SaveFileDialog,string?>? ProjectPicker {get;set;}
    Action<Window>? LeavePromptOpened {get;set;}
    MessageBoxResult ConfirmLeaving(bool activeExport)
    {
        var outcome=MessageBoxResult.Cancel;
        var card=new StackPanel{Margin=new Thickness(23,20,23,21)};
        var dialog=new Window{
            Title="视频剪辑   ·   PrismSnap",Owner=IsLoaded?this:null,Content=card,
            Background=Brushes.White,FontFamily=FontFamily,FontSize=13,
            Width=Math.Min(498,SystemParameters.WorkArea.Width),
            MaxHeight=SystemParameters.WorkArea.Height,SizeToContent=SizeToContent.Height,
            ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=IsLoaded?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen,
            Icon=Icon,ShowActivated=ShowActivated,Opacity=Opacity
        };
        var title=new TextBlock{Text=activeExport?"停止当前导出？":"保存剪辑更改？",FontSize=21,FontWeight=FontWeights.SemiBold,
            TextWrapping=TextWrapping.Wrap,Foreground=new SolidColorBrush(Color.FromRgb(20,45,54))};
        var message=new TextBlock{Text=activeExport?"继续导出可返回到剪辑器。确认关闭后，未完成的导出会停止。":
            "将时间范围、剪切、标注、标题和缩放保存为工程。继续编辑时需要保留原始媒体文件。",
            TextWrapping=TextWrapping.Wrap,LineHeight=21,Margin=new Thickness(0,8,0,16),Foreground=new SolidColorBrush(Color.FromRgb(71,93,111))};
        card.Children.Add(title);card.Children.Add(message);
        card.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(242,247,248)),CornerRadius=new CornerRadius(8),
            Padding=new Thickness(14,11,14,11),Child=new TextBlock{Text=Path.GetFileName(file),TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold,ToolTip=file}});
        var line=new WrapPanel{Margin=new Thickness(0,18,0,0),HorizontalAlignment=HorizontalAlignment.Right};
        card.Children.Add(line);
        void Add(string text,MessageBoxResult result,bool primary=false)
        {
            var b=new Button{Content=text,IsCancel=result==MessageBoxResult.Cancel,
                Tag=primary?"primary":"flat",MinHeight=35,MinWidth=80,Margin=new Thickness(6,2,0,0),
                IsDefault=primary,Padding=new Thickness(13,6,13,6)};
            System.Windows.Automation.AutomationProperties.SetAutomationId(b,"leave-"+result);
            b.Click+=(_,_)=>{outcome=result;dialog.DialogResult=result!=MessageBoxResult.Cancel;};
            line.Children.Add(b);
        }
        if(activeExport){
            Add("停止并关闭",MessageBoxResult.OK);
            Add("继续导出",MessageBoxResult.Cancel,true);
        }else{
            Add("放弃更改",MessageBoxResult.No);Add("取消",MessageBoxResult.Cancel);Add("保存工程…",MessageBoxResult.Yes,true);
        }
        dialog.Loaded+=(_,_)=>LeavePromptOpened?.Invoke(dialog);
        dialog.ShowDialog();return outcome;
    }
}
