using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PrismSnap;

// Usable by both the WPF shell and the isolated capture library.
internal sealed class PinTextDialog:Window
{
    internal TextBox Input {get;}=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
        FontSize=15,Padding=new Thickness(10),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalContentAlignment=VerticalAlignment.Top};
    internal Button Ok {get;}
    internal Button Cancel {get;}=new(){Content="取消",Tag="flat",IsCancel=true,Margin=new Thickness(0,0,7,0)};
    internal TextBlock Hint {get;}=new(){Text="Enter 换行   Ctrl+Enter 确认",FontSize=12,Foreground=new SolidColorBrush(Color.FromRgb(81,103,118)),
        VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,8,0)};
    internal PinTextDialog(Window? owner,string previous)
    {
        if(owner!=null)Owner=owner;
        Title="贴图文字";Width=475;Height=283;MinWidth=410;MinHeight=244;
        WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
        ShowInTaskbar=false;Topmost=true;ResizeMode=ResizeMode.CanResizeWithGrip;Background=Brushes.White;
        var content=new DockPanel{Margin=new Thickness(16)};
        Input.Text=previous;
        Ok=new Button{Content=previous.Length==0?"添加文字":"确认修改",Tag="primary",IsDefault=true};
        var commands=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        commands.Children.Add(Cancel);commands.Children.Add(Ok);
        var bottom=new DockPanel{Margin=new Thickness(0,13,0,0)};
        DockPanel.SetDock(commands,Dock.Right);bottom.Children.Add(commands);bottom.Children.Add(Hint);
        DockPanel.SetDock(bottom,Dock.Bottom);content.Children.Add(bottom);
        content.Children.Add(Input);Content=content;
        void Refresh()=>Ok.IsEnabled=!string.IsNullOrWhiteSpace(Input.Text);
        Ok.Click+=(_,_)=>DialogResult=true;
        Input.TextChanged+=(_,_)=>Refresh();Refresh();
        Loaded+=(_,_)=>{Input.Focus();Input.CaretIndex=Input.Text.Length;};
        PreviewKeyDown+=(_,e)=>{if(Handle(e.Key,Keyboard.Modifiers))e.Handled=true;};
    }
    internal bool Handle(Key key,ModifierKeys modifiers){
        if(key==Key.Escape){DialogResult=false;return true;}
        if(key!=Key.Enter||modifiers!=ModifierKeys.Control)return false;
        if(Ok.IsEnabled)Ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,Ok));
        return true;
    }
    internal string Read()=>ShowDialog()==true?Input.Text:"";
}
