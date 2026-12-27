using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Threading;
using Microsoft.Win32;
using static PrismSnap.MovieTools;

namespace PrismSnap;
public partial class RecorderWindow
{
    void ConvertFile(object sender,RoutedEventArgs e)=>Converter(this,"",false).ShowDialog();
    internal static Window Converter(Window owner,string sourcePath,bool audio,Action<ProcessStartInfo>? launch=null)
    {
        launch??=info=>{using var launched=Process.Start(info);};
        var dlg=PanelFor(owner,"转码与提取音频","选择原片和目标文件，可将录制视频单独转换为 MP4、WMV、GIF，也可提取音轨。",out var fields,out var buttons,out var status,710);
        var source=Entry(sourcePath,365);var dest=Entry("",365);
        source.Name="InputPath";dest.Name="OutputPath";status.Name="ConverterStatus";
        string[] types={".mp4",".wmv",".gif",".m4a",".mp3"};
        int[] widths={0,3840,2560,1920,1280,960,640,480,320};int[] rates={96,128,160,192,256,320};
        var mode=SetOf(audio?3:0,159,"MP4 · H.264","WMV","动画 GIF","提取 M4A","提取 MP3");
        var width=SetOf(0,159,"保留原始尺寸","3840 px","2560 px","1920 px","1280 px","960 px","640 px","480 px","320 px");
        var quality=SetOf(2,139,"很高","高","中等","低","很低");
        var bitrate=SetOf(3,139,"96 kbps","128 kbps","160 kbps","192 kbps","256 kbps","320 kbps");
        var sharp=Option("缩小后锐化");sharp.Margin=new Thickness(13,0,0,0);
        var detail=Words("选择视频或音频文件开始",13,true,"#0D7466");
        var meter=new ProgressBar{Minimum=0,Maximum=1,Height=6,Foreground=Ink("#177367"),Margin=new Thickness(0,9,0,4)};
        CancellationTokenSource? job=null;string? final=null;
        string Type()=>types[mode.SelectedIndex];
        void Suggest()
        {
            if(string.IsNullOrWhiteSpace(source.Text))return;
            try{
                string original=Path.GetFullPath(source.Text.Trim().Trim('"'));
                string suffix=mode.SelectedIndex>2?"_音轨":"_转换";
                dest.Text=Path.Combine(Path.GetDirectoryName(original)!,Path.GetFileNameWithoutExtension(original)+suffix+Type());
            }catch(Exception ex){status.Text=ex.Message;}
        }
        void Change()
        {
            bool hasVideo=mode.SelectedIndex<=2;
            bitrate.IsEnabled=mode.SelectedIndex!=2;width.IsEnabled=sharp.IsEnabled=hasVideo;
            quality.IsEnabled=mode.SelectedIndex<2;
            if(!string.IsNullOrWhiteSpace(dest.Text))dest.Text=Path.ChangeExtension(dest.Text,Type());
            else Suggest();
        }
        void Locate(TextBox item){
            try{
                if(string.IsNullOrWhiteSpace(item.Text))throw new DirectoryNotFoundException("请先选择文件。");
                string folder=Path.GetDirectoryName(Path.GetFullPath(item.Text.Trim().Trim('"')))!;
                if(!Directory.Exists(folder))throw new DirectoryNotFoundException("请选择所在目录已存在的文件。");
                launch(ShellTarget.Folder(folder));
            }catch(Exception ex){status.Text=ex.Message;}
        }
        void Source(){
            var f=new OpenFileDialog{Title="选择源文件",Filter="视频或音频|*.mp4;*.wmv;*.mkv;*.mov;*.avi;*.webm;*.gif;*.mp3;*.m4a;*.wav;*.flac|全部文件|*.*"};
            if(f.ShowDialog(dlg)!=true)return;
            source.Text=f.FileName;Suggest();detail.Text="源文件    "+new FileInfo(f.FileName).Length.ToString("N0")+" 字节";
        }
        void Dest(){
            try{
                var f=new SaveFileDialog{Filter=Type().ToUpperInvariant()+"|*"+Type(),DefaultExt=Type(),FileName=Path.GetFileName(dest.Text),
                    InitialDirectory=Path.GetDirectoryName(dest.Text),OverwritePrompt=false};
                if(f.ShowDialog(dlg)==true)dest.Text=f.FileName;
            }catch(Exception ex){status.Text=ex.Message;}
        }
        Pair(fields,"源文件",Across(source,Cmd("浏览…",Source),Cmd("位置",()=>Locate(source))));
        Pair(fields,"输出格式",mode);
        Pair(fields,"目标文件",Across(dest,Cmd("浏览…",Dest),Cmd("位置",()=>Locate(dest))));
        Pair(fields,"最大宽度",Across(width,sharp));quality.Margin=new Thickness(0,0,23,0);
        bitrate.Margin=new Thickness(13,0,0,0);Pair(fields,"画质",Across(quality,Words("音频质量"),bitrate));
        detail.Margin=new Thickness(1,10,1,0);fields.Children.Add(detail);fields.Children.Add(meter);
        var play=Cmd("播放结果",()=>{
            try{
                if(final==null||!File.Exists(final))throw new FileNotFoundException("转换结果已移动或删除。");
                if(Array.IndexOf(types,Path.GetExtension(final).ToLowerInvariant())<0)throw new ArgumentException("请先转换为可播放的录制格式。");
                launch(new ProcessStartInfo(final){UseShellExecute=true});
            }
            catch(Exception ex){status.Text=ex.GetBaseException().Message;}
        });
        play.Visibility=Visibility.Collapsed;play.Name="PlayResult";
        void ClearResult(){if(job==null){final=null;play.Visibility=Visibility.Collapsed;meter.Value=0;}}
        source.TextChanged+=(_,_)=>ClearResult();dest.TextChanged+=(_,_)=>ClearResult();
        var close=Cmd("关闭",dlg.Close);
        var convert=Cmd("转换",()=>{},true);
        mode.SelectionChanged+=(_,_)=>{Change();if(job==null)convert.Content=mode.SelectedIndex>2?"提取音频":"转换";};
        source.LostKeyboardFocus+=(_,_)=>{if(string.IsNullOrWhiteSpace(dest.Text))Suggest();};
        dlg.AllowDrop=true;dlg.Drop+=(_,e)=>{
            if(job==null&&e.Data.GetData(DataFormats.FileDrop) is string[] list&&list.Length>0){source.Text=list[0];Suggest();}
        };
        dlg.Closing+=(_,e)=>{if(job!=null){e.Cancel=true;job.Cancel();}};
        convert.Click+=async(_,_)=>{
            if(job!=null){job.Cancel();convert.IsEnabled=false;return;}
            string? savedPart=null;
            try{
                string input=source.Text.Trim().Trim('"'),output=dest.Text.Trim().Trim('"');
                if(input==""||output=="")throw new IOException("请选择源文件和目标文件。");
                input=Path.GetFullPath(input);output=Path.GetFullPath(output);
                if(!File.Exists(input))throw new FileNotFoundException("未找到源文件。");
                if(SameFile(input,output))throw new IOException("请另选目标，保留原始文件。");
                if(!Type().Equals(Path.GetExtension(output),StringComparison.OrdinalIgnoreCase))throw new IOException("请使用与选项一致的目标扩展名。");
                string folder=Path.GetDirectoryName(output)!;
                if(!Directory.Exists(folder)){
                    if(MessageBox.Show(dlg,"要新建文件夹吗？\n"+folder,"保存位置",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                    Directory.CreateDirectory(folder);
                }
                if(File.Exists(output)&&MessageBox.Show(dlg,"确定替换以下文件吗？\n"+output,"文件已存在",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                var clock=Stopwatch.StartNew();
                job=new CancellationTokenSource();fields.IsEnabled=close.IsEnabled=false;play.Visibility=Visibility.Collapsed;
                convert.Content="停止";status.Text="";meter.Value=0;detail.Text="检查源文件…";
                var info=await Inspect(input,job.Token);
                if(info.Width>0&&await FrameTimes.Read(input,0,info.Fps,job.Token) is {} stamps)info=stamps.Measure(info);
                var edit=Conversion(input,output,info,quality.SelectedIndex,widths[width.SelectedIndex],rates[bitrate.SelectedIndex],sharp.IsChecked==true);
                await Render(edit,info,t=>{detail.Text=ProgressText(t,info.Duration,clock.Elapsed);meter.Value=Math.Clamp(t/info.Duration,0,1);},
                    job.Token,(target,m)=>savedPart=AskPartial(dlg,target,m));
                final=output;play.Visibility=Visibility.Visible;meter.Value=1;
                detail.Text="已完成    "+Summary(new FileInfo(input).Length,new FileInfo(output).Length)+"    ·    耗时 "+Clock(clock.Elapsed.TotalSeconds);
            }catch(OperationCanceledException){
                final=savedPart;
                if(final!=null)play.Visibility=Visibility.Visible;
                detail.Text=final==null?"已停止，保留原有文件。":"已另存片段    "+final;
            }catch(Exception ex){status.Text=ex.GetBaseException().Message;detail.Text="请检查选项后重试。";}
            finally{
                fields.IsEnabled=close.IsEnabled=convert.IsEnabled=true;
                job?.Dispose();job=null;convert.Content=mode.SelectedIndex>2?"提取音频":"转换";
            }
        };
        buttons.Children.Add(play);buttons.Children.Add(close);buttons.Children.Add(convert);Change();return dlg;
    }
}