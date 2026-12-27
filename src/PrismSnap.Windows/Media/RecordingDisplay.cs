using System;
using System.Threading.Tasks;
using System.Windows;
using Box=System.Drawing.Rectangle;

namespace PrismSnap;

public partial class RecorderWindow
{
    internal const string DisplayLost="显示器已变更，录制已停止。请重新选择录制范围。";
    ScreenFootprint? recordingArea;
    long nextCheck;
    bool displayLost,refreshAfterRecording;
    internal static ScreenFootprint? DisplayPlan(CapturePlan plan,ScreenLayout layout,int selected,bool customBox)
    {
        if(plan.Extension==".mp3"||plan.Camera!=""&&plan.Settings?.CameraCorner==4)return null;
        int count=layout.Displays.Length;
        bool all=!customBox&&count>1&&selected==count;
        bool work=!customBox&&selected>=count+(count>1?1:0);
        var area=new Box(plan.X,plan.Y,plan.W,plan.H);
        if(!customBox&&!all){
            int index=work?selected-count-(count>1?1:0):selected;
            if(index<0||index>=count)throw new InvalidOperationException(DisplayLost);
            var d=layout.Displays[index];var target=work?d.Work:d.Bounds;
            if(area.X!=target.X||area.Y!=target.Y||area.Width!=(target.Width&~1)||area.Height!=(target.Height&~1))
                throw new InvalidOperationException(DisplayLost);
        }
        if(all&&(area.X!=layout.All.X||area.Y!=layout.All.Y||area.Width!=(layout.All.Width&~1)||area.Height!=(layout.All.Height&~1)))
            throw new InvalidOperationException(DisplayLost);
        return new ScreenFootprint(layout,area,all||CaptureEngine.Moves(plan)&&plan.Settings?.AcrossScreens==true,work);
    }
    bool CheckRecordingArea(bool force=false,ScreenLayout? observed=null)
    {
        if(displayLost)return false;
        if(recordingArea==null)return true;
        long now=Environment.TickCount64;
        if(!force&&now<nextCheck)return true;
        nextCheck=now+400;
        if(recordingArea.Matches(observed??ScreenLayout.Current()))return true;
        displayLost=interrupted=refreshAfterRecording=true;
        scheduledFinish=powerOnce=false;
        return false;
    }
    void MonitorUpdate(ScreenLayout layout)
    {
        if(!running){ReloadScreens(layout);return;}
        refreshAfterRecording=true;
        if(CheckRecordingArea(true,layout))return;
        if(waiting){delay?.Cancel();return;}
        if(!busy&&engine!=null)_=Toggle(false);
    }
    void RequireRecordingArea()
    {
        if(!CheckRecordingArea(true))throw new InvalidOperationException(DisplayLost);
    }
}
