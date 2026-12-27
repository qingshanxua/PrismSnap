using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using BoxRect=System.Drawing.Rectangle;

namespace PrismSnap;
internal sealed partial class App
{
    async Task PlanBarProof(string dir,Action<Window,string,int,int> view,Action<string,bool,string> check)
    {
        var source=CodecChecks.Fixture();
        var start=new DateTime(2026,3,6,12,15,0,DateTimeKind.Local);
        var now=start;
        var box=new BoxRect(-260,148,232,124);
        void Test(string id,bool ok,string message)=>check("controls."+id,ok,message);
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        SeriesPlan Plan(string name)=>new(){
            Folder=Path.Combine(dir,"keys",name),Width=232,Height=124,Controls=true,Taskbar=false,
            Limit=6,IntervalMs=375,PreventSleep=true,Open=true,Exit=true,Template="shot_##"};
        var prior=TestNotice;
        string notice="";
        TestNotice=x=>notice=x;
        PlanBar ui=null!;
        var flags=new List<uint>();
        var actions=new List<string>();
        uint State(uint request){flags.Add(request);return 0x80000001;}
        void Open(PlanBar created){
            ui=created;ui.ShowActivated=false;ui.Topmost=false;ui.Opacity=0;
            if(ui.ShowInTaskbar)throw new Exception("Taskbar icon in synthetic test");
            ui.Show();ui.UpdateLayout();
        }
        int count=Windows.Count;
        try{
            var task=Plan("actions");task.DateFolder=true;
            int calls=0,delays=0;bool sawPause=false,sawResume=false;
            Task Wait(int ms,CancellationToken token){
                token.ThrowIfCancellationRequested();delays++;
                if(delays==1){
                    Test("count",calls==1&&ui.Summary.Contains("1 / 6")&&Math.Abs(ui.Fraction-1/6.0)<.001&&ui.Detail.Contains("375"),
                        "保存第一张后进度 1 / 6，控制栏显示 375 ms 的剩余间隔");
                    Press(ui.Reset);Press(ui.Pause);
                }else if(delays==2){
                    sawPause=paused&&calls==1&&ui.Detail=="已暂停"&&(string)ui.Pause.Content=="继续";
                    now=now.AddSeconds(10);
                }else if(delays==3){
                    sawPause&=calls==1;Press(ui.Pause);
                }else{
                    sawResume=!paused&&calls==2&&ui.Summary.Contains("2 / 6")&&(string)ui.Pause.Content=="暂停";
                    Press(ui.Stop);
                }
                now=now.AddMilliseconds(ms);
                return Task.CompletedTask;
            }
            await RunPlan(task,box,series=new(),new((_,_)=>{calls++;return source;},()=>now,Wait,actions.Add,Inspect:Open,RequestState:State));
            string outFolder=Path.Combine(task.Folder,"2026-03-06");
            Test("buttons",sawPause&&sawResume&&delays==4&&actions.Contains("reload")&&calls==2&&Directory.GetFiles(outFolder).Length==2,
                "重设按钮发出请求。点暂停后模拟经过 10 秒未抓图，点继续再保存一帧，点停止只留下两张图");
            Test("notice",notice.Contains("2")&&notice.EndsWith(outFolder,StringComparison.Ordinal)&&!actions.Contains("exit")&&!actions.Any(x=>x.StartsWith("open:")),
                "停止通知使用实际日期目录与保存数量，中途停止不触发退出或打开目录");
            Test("prior",flags.SequenceEqual(new uint[]{0x80000003,0x80000001})&&series==null&&!ui.IsVisible&&Windows.Count==count,
                "模拟线程已有唤醒请求，任务结束恢复原标志，窗口和计时器已释放");
            var outer=Plan("progress");outer.Taskbar=true;
            var progress=new PlanBar(outer,()=>{},()=>{},()=>{});
            try{
                progress.Waiting(3,false,start,start,start.AddMilliseconds(375));
                Test("taskbar",progress.ShowInTaskbar&&progress.TaskbarItemInfo is {ProgressState:TaskbarItemProgressState.Normal,ProgressValue:.5},
                    "任务栏对象和内置进度条均为 50%，启用任务栏图标");
                view(progress,"capture-running",0,0);
                progress.Waiting(3,true,start,start,start);
                Test("paused",progress.TaskbarItemInfo?.ProgressState==TaskbarItemProgressState.Paused&&progress.Fraction==.5&&progress.Detail=="已暂停",
                    "暂停时进度位置不变，任务栏进入暂停态");
                view(progress,"capture-paused",0,0);
            }finally{progress.Close();}
            var edge=Plan("handoff");edge.Repeat=edge.Scheduled=true;edge.Week=127;
            edge.Start=start;edge.End=start.AddMilliseconds(50);now=start;
            int waits=0,reads=0;bool visible=false;
            await RunPlan(edge,box,series=new(),new((_,_)=>{reads++;return source;},()=>now,(ms,t)=>{
                if(waits++==0){
                    if(ui.IsVisible||ms!=75)throw new InvalidOperationException("expected hidden controls");
                    now=now.AddMilliseconds(ms);
                }else{
                    visible=ui.IsVisible&&ui.Detail.Contains("03-07")&&ui.Detail.Contains("12:15:00");
                    ui.Close();
                    if(waits>3)throw new InvalidOperationException("control close did not cancel");
                }
                return Task.CompletedTask;
            },actions.Add,Inspect:Open,RequestState:State,HideOnShot:true));
            Test("restore",reads==0&&visible&&waits==2&&!Directory.Exists(edge.Folder)&&Windows.Count==count,
                "隐藏控制栏的 75 ms 内越过重复计划终点，恢复窗口并显示下一次开始时间。关闭后没有文件或遗留窗口");
            var interrupt=Plan("pauseDuringFrame");
            reads=waits=0;
            await RunPlan(interrupt,box,series=new(),new((_,_)=>{reads++;Press(ui.Pause);return source;},()=>now,(ms,t)=>{
                if(waits++==0&&paused&&ui.Detail=="已暂停")Press(ui.Stop);else throw new InvalidOperationException("pause");
                return Task.CompletedTask;
            },actions.Add,Inspect:Open,RequestState:State));
            Test("pauseDuringFrame",reads==1&&waits==1&&!Directory.Exists(interrupt.Folder)&&!paused&&Windows.Count==count,
                "读取帧时暂停，放弃尚未进入保存的这一帧。点停止后清理状态");
            foreach(bool denied in new[]{false,true}){
                var failed=Plan(denied?"denied":"readError");
                bool caught=false;flags.Clear();actions.Clear();reads=0;
                try{
                    await RunPlan(failed,box,series=new(),new((_,_)=>{reads++;throw new IOException("synthetic");},
                        Effect:actions.Add,Inspect:Open,RequestState:x=>{flags.Add(x);return denied?0u:0x80000001u;}));
                }catch(InvalidOperationException)when(denied){caught=true;}
                 catch(IOException)when(!denied){caught=true;}
                Test(denied?"noRequest":"failure",caught&&reads==(denied?0:1)&&
                    flags.SequenceEqual(denied?new uint[]{0x80000003}:new uint[]{0x80000003,0x80000001})&&
                    Windows.Count==count&&!actions.Any(x=>x.StartsWith("open:")||x=="exit")&&!Directory.Exists(failed.Folder),
                    denied?"模拟系统拒绝保持唤醒，启动前报告错误且不覆盖线程旧状态":"模拟取图异常，仍恢复线程旧状态，释放窗口并阻止完成动作");
            }
            int pixels=0,incorrect=0;
            foreach(var r in new[]{box,new BoxRect(0,0,6,8),new BoxRect(2,5,1,1),new BoxRect(25,-26,51,71)}){
                using var flash=new FlashFrame(r);
                for(int y=0;y<r.Height;y++)for(int x=0;x<r.Width;x++){
                    bool frame=x<3||y<3||x>=r.Width-3||y>=r.Height-3;pixels++;
                    if(flash.Region?.IsVisible(x,y)!=frame)incorrect++;
                }
                if(flash.BackColor!=System.Drawing.Color.Red||flash.ShowInTaskbar||flash.IsHandleCreated)incorrect++;
            }
            Test("frame",incorrect==0,$"核对红色边框 {pixels:N0} 个位置，含 1 × 1 与负坐标，不显示窗口也不切换前台焦点");
        }finally{TestNotice=prior;}
    }
}
