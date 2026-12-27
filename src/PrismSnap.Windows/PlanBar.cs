using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed class PlanBar : Window
{
    readonly TextBlock count=T("",13,Ink,true);
    readonly TextBlock status=T("",11.5,Muted);
    readonly Border meter=new(){Width=122,Height=3,Background=B("#E6EEF0"),CornerRadius=new CornerRadius(2)};
    readonly Border fill=new(){HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(2)};
    readonly Border badge;
    readonly int limit;
    internal Button Pause {get;}
    internal Button Reset {get;}
    internal Button Stop {get;}
    internal string Detail=>status.Text;
    internal string Summary=>count.Text;
    internal double Fraction=>fill.Width/meter.Width;
    internal PlanBar(SeriesPlan plan,Action pause,Action reload,Action stop)
    {
        limit=plan.Limit;
        Title=UiLanguage.Text("自动截图  ·  棱镜截图");
        WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
        SizeToContent=SizeToContent.WidthAndHeight;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        ShowInTaskbar=plan.Taskbar;Topmost=true;ShowActivated=false;
        if(plan.Taskbar)TaskbarItemInfo=new TaskbarItemInfo();
        meter.Child=fill;
        badge=Box(Glyph("timer",19,Teal),"#E3F5F1",9,9,false);
        badge.VerticalAlignment=VerticalAlignment.Center;
        count.MaxWidth=status.MaxWidth=300;
        count.TextTrimming=status.TextTrimming=TextTrimming.CharacterEllipsis;
        meter.HorizontalAlignment=HorizontalAlignment.Left;
        var details=Col(count,status.Space(0,2),meter.Space(0,6));
        details.MinWidth=132;details.VerticalAlignment=VerticalAlignment.Center;
        var title=Row(badge,details.Space(11,0,6));title.Background=Brushes.Transparent;
        title.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)DragMove();};
        Pause=Btn("暂停",pause,"outline","暂停或恢复自动截图");
        Reset=Btn("重设",reload,"flat","重新设置自动截图…");
        Stop=Btn("停止",stop,"primary","停止自动截图");
        var group=Row(title,Rule(30),Pause.Space(4),Reset.Space(3,0,3),Stop);
        if(plan.Taskbar){
            var min=Btn(Glyph("min",16,Muted),()=>WindowState=WindowState.Minimized,"flat","最小化");
            group.Children.Add(min.Space(5));
        }
        foreach(var b in group.Children)if(b is Button button)button.VerticalAlignment=VerticalAlignment.Center;
        Content=Box(group,"White",13,12,true);
        RenderState(0,false,UiLanguage.Text("准备中"));
    }
    internal void RenderState(int total,bool suspended,string state)
    {
        string suffix=limit<=0?"":" / "+limit.ToString("N0",CultureInfo.CurrentCulture);
        count.Text=UiLanguage.Text("已保存")+"   "+total.ToString("N0",CultureInfo.CurrentCulture)+suffix;
        status.Text=state;status.ToolTip=state;
        Pause.Content=UiLanguage.Text(suspended?"继续":"暂停");
        badge.Background=B(suspended?"#FFF1D0":"#E3F5F1");
        fill.Background=B(suspended?"#D38B24":Teal);
        fill.Width=meter.Width*(limit>0?Math.Clamp(total/(double)limit,0,1):1);
        if(TaskbarItemInfo is {} bar){
            bar.ProgressValue=Fraction;
            bar.ProgressState=suspended?TaskbarItemProgressState.Paused:
                limit>0?TaskbarItemProgressState.Normal:TaskbarItemProgressState.Indeterminate;
        }
    }
    internal void Waiting(int total,bool suspended,DateTime now,DateTime begin,DateTime next)
    {
        string state=suspended?UiLanguage.Text("已暂停"):
            begin>now?UiLanguage.Text("等待开始")+"  "+begin.ToString("MM-dd HH:mm:ss"):
            UiLanguage.Text("下一张")+"  "+Math.Max(.001,(next-now).TotalSeconds).ToString("0.###")+" s";
        RenderState(total,suspended,state);
    }
}
