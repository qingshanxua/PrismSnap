using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Threading.Tasks;

namespace PrismSnap;
internal sealed partial class CaptureEngine
{
    internal void CameraMode(int corner,int width)
    {
        if(cameraName=="")throw new InvalidOperationException("录制前未选择摄像头。");
        if(video!=null||clock.IsRunning||tracks.Count>0)throw new InvalidOperationException("请先切分正在录制的片段。");
        if(corner is < -1 or >4||width is <5 or >80)throw new ArgumentOutOfRangeException(nameof(corner));
        if(CameraOnly&&corner!=4)throw new InvalidOperationException("纯摄像头录制不会切换到采集桌面。");
        var opts=Prefs with{CameraPct=width,CameraCorner=corner==-1?Math.Min(Prefs.CameraCorner,3):corner};
        plan=plan with{Camera=corner<0?"":cameraName,Settings=opts};
    }
    internal int Corner=>CameraOn?Prefs.CameraCorner:-1;
    internal int CameraSize=>Prefs.CameraPct;
    internal string[] ActiveArgs()=>GrabArgs(plan,"dry-run.mkv").ToArray();
    internal int Counter=>Prefs.Count;
}
public partial class RecorderWindow
{
    void CameraMenu(object sender,RoutedEventArgs e)
    {
        if(engine==null||paused||busy)return;
        var menu=CameraChoices(engine);
        menu.PlacementTarget=CameraSwitch;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
    }
    ContextMenu CameraChoices(CaptureEngine current)
    {
        var menu=new ContextMenu{MinWidth=189};
        int selected=current.Corner;
        void Item(string title,int pos,int width,bool show=true){
            var option=new MenuItem{Header=title,Padding=new Thickness(10,6,16,6),IsEnabled=show,IsChecked=pos==selected&&current.CameraSize==width};
            option.Click+=async(_,_)=>await ChangeCamera(pos,width);
            menu.Items.Add(option);
        }
        var labels=new[]{"左上角","右上角","左下角","右下角"};
        for(int i=0;i<4;i++)Item(labels[i],i,current.CameraSize,!current.CameraOnly);
        menu.Items.Add(new Separator());
        Item("最小画中画",selected is >=0 and <4?selected:3,8,!current.CameraOnly);
        Item("恢复原尺寸",prefs.CameraCorner,prefs.CameraPct,!current.CameraOnly);
        Item("摄像头全屏",4,current.CameraSize);
        Item("暂时关闭摄像头",-1,current.CameraSize,!current.CameraOnly);
        return menu;
    }
    async Task ChangeCamera(int corner,int size)
    {
        if(engine==null||busy||paused||!running)return;
        var current=engine;var old=current.Corner;var oldSize=current.CameraSize;
        if(old==corner&&oldSize==size)return;
        timer.Stop();pulse.Stop();SetBusy("切换镜头…");
        try{
            EndSketch();ZoomToggle.Content="放大";if(ring!=null)ring.Opacity=0;
            await current.EndSegment();
            if(!CheckRecordingArea(true)){
                paused=true;busy=false;await Toggle(false);return;
            }
            if(stopAt.HasValue&&DateTime.Now>=stopAt.Value){
                scheduledFinish=paused=true;busy=false;await Toggle(false);return;
            }
            current.CameraMode(corner,size);
            await current.Start();SetLive();
            CameraSwitch.Content=current.CameraOn?"镜头 ▾":"已关 ▾";
        }catch(Exception ex){
            if(current.Segments==0){Reset(ex.GetBaseException().Message+"\n临时片段目录  "+current.Folder);return;}
            try{current.CameraMode(old,oldSize);}catch{}
            paused=true;busy=false;Pause.IsEnabled=Stop.IsEnabled=true;Pause.Content="继续";Stop.Content="保存";
            Elapsed.Text="镜头切换失败";Elapsed.ToolTip=ex.GetBaseException().Message;
            if(stopAt.HasValue)pulse.Start();
        }
    }
}