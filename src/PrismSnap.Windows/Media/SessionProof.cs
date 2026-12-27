using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace PrismSnap;
public partial class RecorderWindow
{
    internal void SessionProof(string root,Action<Window,string,int,int> view)
    {
        using var log=new StreamWriter(Path.Combine(root,"session-plan.tsv")){AutoFlush=true};
        void Check(string id,bool ok,string detail)
        {
            log.WriteLine($"plan.{id}\t{(ok?"PASS":"FAIL")}\t{detail}");
            if(!ok)throw new InvalidDataException(id+" "+detail);
        }
        var start=new DateTime(2026,12,26,23,58,15);
        var a=Session.Parse("23:59:00","00:05:00",start,true);
        Check("midnight",a.Timed&&a.Due==start.AddSeconds(45)&&a.End==start.AddSeconds(405)&&a.Seconds==360,"23:59 至次日 00:05 恰好 360 秒");
        var b=Session.Parse("00:00:10","15",start,true);
        Check("tomorrow",b.ClockStart&&b.Due==start.AddSeconds(115)&&b.Until==b.Due.AddSeconds(15),"已过时刻自动安排在次日");
        var c=Session.Parse("2","0",start);
        Check("manual",!c.Timed&&c.Due==start.AddSeconds(2)&&c.Until==null&&c.Duration=="手动停止","倒计时后手动停止");
        var d=Session.Parse("60","00:00",start);
        Check("relative",d.End==start.AddSeconds(105)&&d.Seconds==45,"倒计时和结束时刻组合");
        Check("day",Session.Parse("0","86400",start).Duration=="1.00:00:00","一天的时长不会显示为零");
        foreach(var t in new[]{"9","-1","0","86401","27:74","1.5"}){
            bool invalid=false;try{Session.Parse("23:59",t,start,true);}catch(ArgumentException){invalid=true;}
            Check("bad"+t.Replace(':','-'),invalid,"拒绝非法或过短定时参数 "+t);
        }
        Check("auto",Session.Expired(null,start,20,20,false)&&!Session.Expired(null,start,20,19.999,false)&&!Session.Expired(null,start,0,999,false),"达到指定录制时长自动结束");
        Check("pause",Session.Expired(start,start,60,40,true)&&!Session.Expired(null,start,18,20,true),"暂停不计入时长，但仍遵守绝对截止时间");
        for(int mask=0;mask<32;mask++){
            bool Flag(int bit)=>(mask&(1<<bit))!=0;
            Check("power"+mask,Session.PowerAllowed(Flag(0),Flag(1),Flag(2),Flag(3),Flag(4))==(mask==19),
                "睡眠条件真值表，依次为用户勾选、到时、放弃、中断、保存成功。位图 "+Convert.ToString(mask,2).PadLeft(5,'0')+"，不调用系统电源接口");
        }
        string stem="录制样例";string ext=".mp4";
        Check("extension",Session.FileTarget(root,stem+".MP4",ext)==Path.Combine(root,stem+ext),"去除重复扩展名");
        int index=0;
        foreach(var name in new[]{"..","NUL","CON.foo",@"..\外层","bad:name"," ","结尾.",new string('a',171)}){
            bool caught=false;try{Session.FileTarget(root,name,ext);}catch(ArgumentException){caught=true;}
            Check("name"+index++,caught,"拒绝带路径、保留符号或不合法长度的输出名");
        }
        var held=Path.Combine(root,stem+ext);using(var file=new StreamWriter(new FileStream(held,FileMode.CreateNew)))file.Write("existing");
        try{Session.FileTarget(root,stem,ext);throw new InvalidDataException("target");}
        catch(IOException){Check("protect",File.ReadAllText(held)=="existing","录制文件重名时不覆盖原件");}
        File.Delete(held);
        Check("formats",Enumerable.Range(0,3).Select(Session.Suffix).SequenceEqual(new[]{".mp4",".wmv",".mp3"}),"MP4、WMV 与纯音频 MP3");
        void View(Window dlg,string key){
            var panel=(FrameworkElement)dlg.Content;
            panel.Measure(new Size(dlg.Width-18,double.PositiveInfinity));
            view(dlg,key,(int)dlg.Width-18,(int)Math.Ceiling(panel.DesiredSize.Height));
            dlg.Close();
        }
        var p=new CapturePlan(40,90,1280,720,30,22,true,"",true,false,".mp4",Output.Text,Settings:prefs);
        View(Converter(this,"",false),"convert");View(SoundDialog(true),"record-levels");View(TimerDialog(),"record-timer");View(ReviewPlan(p,a),"record-confirm");
        View(EndDialog(27.6,2,3839327,p.Extension,p.Folder),"record-save");
        Check("zero",!armed&&manualName==null&&!powerOnce&&decision==FinishAction.Resume,"关闭确认窗口不会触发设备录制、放弃片段或睡眠");
        var prior=Format.SelectedIndex;Format.SelectedIndex=2;
        Check("sound",!Rate.IsEnabled&&!Webcam.IsEnabled&&!Pointer.IsEnabled&&!Screen.IsEnabled&&Mic.IsEnabled,"MP3 仅显示音频相关设置为可用");
        Format.SelectedIndex=0;Check("video",Rate.IsEnabled&&Screen.IsEnabled,"切换回视频恢复画面控制");
        Format.SelectedIndex=prior;
        int old=Screen.SelectedIndex;
        var display=System.Windows.Forms.SystemInformation.VirtualScreen;
        SetArea(new Rect(display.X+8,display.Y+8,120,90));
        Check("custom",screens[Screen.SelectedIndex].Width==120&&screens[custom].Height==90,"设置区域尺寸并切换到此区域");
        bool rejected=false;try{SetArea(new Rect(display.X-12,display.Y,120,90));}catch(ArgumentException){rejected=true;}
        Check("outside",rejected&&screens[custom].Width==120,"屏幕外区域被拒绝且上一次尺寸保留");
        Screen.SelectedIndex=old;
        var templates=new RecordingTemplates(prefs.Templates);
        int a1=templates.Put(-1,"样例###");int b1=templates.Shift(a1,-1);
        Check("template.add",b1==a1-1&&templates.Items[b1]=="样例###"&&!prefs.Templates.Contains("样例###"),"新增并上移，不影响设置草稿以外的数据");
        templates.Put(b1,"改名_@@@");int c1=templates.Shift(b1,1);
        Check("template.update",c1==a1&&templates.Items[a1]=="改名_@@@","更新并下移录屏模板");
        templates.Remove(a1);
        Check("template.remove",templates.Items.SequenceEqual(prefs.Templates),"删除时原有模板顺序不变");
        try{templates.Put(-1,"invalid?");throw new InvalidDataException();}
        catch(ArgumentException){Check("template.invalid",true,"拒绝非法字符");}
        View(PatternDialog(this,templates.Items,prefs.Template,(_,_)=>{}),"record-template");
        var temp=Directory.CreateDirectory(Path.Combine(root,"mock-cameras")).FullName;
        var camera=new CaptureEngine(p with{Camera="in-memory",Folder=temp,Settings=new()});
        Check("controls",CameraChoices(camera).Items.Count==9,"控制条支持四角、缩小、正常尺寸、全屏和临时关闭");
        camera.CameraMode(0,8);
        Check("min",camera.Corner==0&&camera.CameraSize==8&&camera.ActiveArgs().Contains("desktop"),"画中画最小化到左上角");
        camera.CameraMode(4,20);
        Check("max",!camera.ActiveArgs().Contains("desktop")&&camera.ActiveArgs().Contains("video=in-memory"),"临时摄像头全屏，后续片段不读取桌面");
        camera.CameraMode(-1,20);
        Check("off",!camera.CameraOn&&!camera.ActiveArgs().Contains("dshow")&&camera.ActiveArgs().Contains("desktop"),"临时关闭后不再请求视频设备");
        camera.CameraMode(1,32);
        Check("again",camera.CameraOn&&camera.ActiveArgs().Contains("dshow")&&camera.ActiveArgs().Contains("desktop"),"恢复右上角画中画");
        camera.Discard();
        var only=new CaptureEngine(p with{Camera="in-memory",Folder=temp,Settings=new(){CameraCorner=4}});
        try{only.CameraMode(1,22);throw new InvalidDataException("desktop switch");}
        catch(InvalidOperationException){Check("exclusive",!only.ActiveArgs().Contains("desktop"),"纯摄像头录制禁止隐式切为桌面");}
        only.Discard();
        var none=new CaptureEngine(p with{Folder=temp});
        try{none.CameraMode(4,22);throw new InvalidDataException("webcam switch");}
        catch(InvalidOperationException){Check("noCam",!none.ActiveArgs().Contains("dshow"),"未选择摄像头时录制中不激活设备");}
        none.Discard();
        var design=new CardStyle("PRISMSNAP   /   RECORDING",Ink:"#FFF4CF",HeaderFace:new("Segoe UI",21,false,false,false,true,"#85E6C6"),
            DetailFace:new("Microsoft YaHei UI",31,false,true,true,false,"#FFFFFF"));
        var designer=new CardDesigner(null,design,"从开始到交付","03    /    录制与剪辑");
        designer.Prove((id,ok,note)=>Check("card."+id,ok,note));
        view(designer,"record-card",786,696);designer.Close();
        var restored=System.Text.Json.JsonSerializer.Deserialize<CardStyle>(System.Text.Json.JsonSerializer.Serialize(design));
        Check("card.store",restored==design,"三个文字区域和底色分别写入并恢复");
    }
}