using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Threading;
using System.Windows.Threading;
namespace PrismSnap;
public partial class RecorderWindow
{
    string? SaveRecording(CaptureEngine current,string? file)
    {
        string? result=null;Exception? error=null;bool done=false,alternate=false;
        var dlg=PanelFor("保存录制文件","正在合并保留的片段。中断保存后仍可使用恢复片段。",out var body,out var buttons,out var status,566);
        var label=Words("",14,true,"#0E7264");
        var progress=new ProgressBar{Minimum=0,Maximum=1,Height=8,Foreground=Ink("#107B6A"),Margin=new Thickness(0,11,0,5)};
        body.Children.Add(label);body.Children.Add(progress);
        var elapsed=Stopwatch.StartNew();double at=0;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
        timer.Tick+=(_,_)=>{label.Text=MovieTools.ProgressText(at,current.Length,elapsed.Elapsed);};
        CancellationTokenSource? runningJob=null;
        bool closeRequested=false;
        void Stop(bool swap)
        {
            if(done||runningJob==null||closeRequested)return;
            closeRequested=true;
            string text=swap?"停止当前 MP4 保存，使用同一组录制片段另存 WMV 吗？":"停止保存并保留临时片段吗？";
            if(MessageBox.Show(dlg,text,"保存录制文件",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes){closeRequested=false;return;}
            if(done||runningJob==null)return;
            alternate=swap;runningJob.Cancel();status.Text="正在停止…";buttons.IsEnabled=false;
        }
        var change=Cmd("另存为 WMV",()=>Stop(true));
        if(current.Suffix==".mp4")buttons.Children.Add(change);
        buttons.Children.Add(Cmd("停止保存",()=>Stop(false)));
        dlg.Closing+=(_,e)=>{if(!done){e.Cancel=true;Stop(false);}};
        dlg.Loaded+=async(_,_)=>{
            timer.Start();
            try{
                bool wmv=false;
                while(true){
                    using var task=new CancellationTokenSource();runningJob=task;
                    closeRequested=false;buttons.IsEnabled=true;at=0;progress.Value=0;elapsed.Restart();
                    label.Text=wmv?"重新保存为 WMV…":"正在合并片段…";
                    try{
                        result=await current.Finish(wmv&&file!=null?Path.ChangeExtension(file,".wmv"):file,task.Token,t=>{
                            at=t;progress.Value=Math.Clamp(t/Math.Max(.001,current.Length),0,1);
                        },wmv);
                        break;
                    }catch(OperationCanceledException) when(task.IsCancellationRequested){
                        if(!alternate)break;
                        wmv=true;alternate=false;change.Visibility=Visibility.Collapsed;status.Text="";
                    }
                }
            }catch(Exception ex){error=ex;}
            finally{runningJob=null;timer.Stop();done=true;dlg.Close();}
        };
        dlg.ShowDialog();
        if(error!=null)throw new IOException(error.GetBaseException().Message,error);
        return result;
    }
}