using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;

namespace PrismSnap;
public partial class TimelineWindow
{
    static void PromptImage(Window dlg,string key)
    {
        var panel=(FrameworkElement)dlg.Content;panel.UpdateLayout();
        int w=(int)Math.Ceiling(panel.ActualWidth+panel.Margin.Left+panel.Margin.Right);
        int h=(int)Math.Ceiling(panel.ActualHeight+panel.Margin.Top+panel.Margin.Bottom);
        var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,h));
            dc.DrawRectangle(new VisualBrush(panel),null,new Rect(panel.Margin.Left,panel.Margin.Top,panel.ActualWidth,panel.ActualHeight));
        }
        bmp.Render(drawing);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using var file=File.Create(key+".png");png.Save(file);
    }
    internal static async Task VerifyLeaving(string dir)
    {
        void Check(string key,bool valid,string text){
            File.AppendAllText("tracks.tsv",$"track.leave.{key}\t{(valid?"PASS":"FAIL")}\t{text}\n");
            if(!valid)throw new Exception(key+" "+text);
        }
        string project=Path.Combine(dir,"测试工程.psvideo"),video=Path.Combine(dir,"src.mp4"),saved=Path.Combine(dir,"关闭后.psvideo");
        var source=File.ReadAllBytes(video);
        var w=new TimelineWindow(dir){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        int prompts=0,savePickers=0;
        string button="Cancel";string? selected=null;Exception? error=null;
        try{
            w.Show();await w.LoadFile(project);
            Check("clean",!w.HasChanges&&w.IsLoaded&&w.layers.Count>0,"新打开的剪辑工程不要求再次保存");
            w.Heading.Text="试验 · 第 2 版";
            string snapshot=w.SnapshotText();
            Check("dirty",w.HasChanges,"修改片头文字就有未保存状态");
            w.ProjectPicker=d=>{savePickers++;return selected;};
            w.LeavePromptOpened=dialog=>{
                prompts++;
                dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    try{
                        var row=((StackPanel)dialog.Content).Children.OfType<WrapPanel>().Single();
                        if(prompts==1)PromptImage(dialog,"movie-discard");
                        if(button=="Cancel"&&row.Children.Count==2)PromptImage(dialog,"movie-stop-close");
                        var answer=row.Children.OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="leave-"+button);
                        answer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }catch(Exception ex){error=ex;if(dialog.IsVisible)dialog.Close();}
                }));
            };
            w.Close();
            if(error!=null)throw error;
            Check("stay",prompts==1&&w.IsLoaded&&w.IsVisible&&w.HasChanges&&w.SnapshotText()==snapshot,"点击取消，关闭事件被中止，轨道和编辑保持一致");
            await w.LoadFile(video);
            Check("open",prompts==2&&w.SnapshotText()==snapshot&&w.HasChanges,"打开另一部影片前取消，继续保留当前项目");
            button="Yes";w.Close();
            Check("cancelPicker",savePickers==1&&w.IsVisible&&w.HasChanges&&!File.Exists(saved),"选择保存工程，再取消文件选择器，保留编辑窗口");
            selected=video;w.Close();
            Check("source",w.IsVisible&&w.HasChanges&&source.SequenceEqual(File.ReadAllBytes(video))&&w.Info.Text.Contains("源文件"),"保存位置指向原电影时拒绝覆盖，原片所有字节不变");
            selected=Path.Combine(dir,"wrong.mp4");w.Close();
            Check("suffix",w.IsVisible&&!File.Exists(selected)&&w.HasChanges,"拒绝把工程写成视频扩展名");
            using var exporting=new CancellationTokenSource();
            w.rendering=exporting;
            button="Cancel";int before=prompts;w.Close();
            Check("render",w.IsVisible&&prompts==before+1&&!exporting.IsCancellationRequested,"遇到导出状态时先点继续导出，未取消任务令牌");
            button="OK";int index=0;
            var previous=w.LeavePromptOpened!;
            w.LeavePromptOpened=dlg=>{button=index++==0?"OK":"Cancel";previous(dlg);};
            w.Close();
            Check("stopCancel",index==2&&w.IsVisible&&w.HasChanges&&!exporting.IsCancellationRequested,"选择停止，再取消放弃修改，任务令牌仍有效");
            w.LeavePromptOpened=previous;w.rendering=null;
            selected=saved;button="Yes";w.Close();
            if(error!=null)throw error;
            Check("save",!w.IsVisible&&File.Exists(saved)&&!w.HasChanges&&MovieProject.Read(saved).Title=="试验 · 第 2 版","选择另存后关闭，独立回读工程中的新标题");
            w=new TimelineWindow(dir){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
            w.Show();await w.LoadFile(saved);
            w.Heading.Text="临时改动";w.LeavePromptOpened=previous;
            index=0;w.LeavePromptOpened=dlg=>{button=index++==0?"OK":"No";previous(dlg);};w.rendering=exporting;
            w.Close();
            if(error!=null)throw error;
            Check("discard",index==2&&!w.IsVisible&&exporting.IsCancellationRequested&&MovieProject.Read(saved).Title=="试验 · 第 2 版","确认停止与放弃本次更改，窗口关闭时取消任务，已存工程未被覆盖");
            w.rendering=null;
        }finally{
            if(w.IsVisible){w.rendering=null;w.LeavePromptOpened=null;w.RememberState();w.Close();}
        }
    }
}
