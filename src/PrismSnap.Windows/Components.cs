using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.Media.Ocr;
using ImageMagick;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;

internal sealed record ComponentResult(string Title,bool Ready,string Detail);
internal sealed class ComponentCheck
{
    internal readonly List<ComponentResult> Results=new();
    internal bool ToolsFound {get;private set;}
    static string Head(string response,string name)
    {
        var head=response.Split('\r','\n')[0].Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(head.Length<3||head[0]!=name||head[1]!="version")throw new InvalidDataException("工具返回了未知的版本信息。");
        string value=head[2];
        return value.Length>45?value[..42]+"…":value;
    }
    internal static string[] Missing(string tables,params string[] required)
    {
        var keys=tables.Split('\n').Select(s=>s.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
            .Where(parts=>parts.Length>=2).Select(parts=>parts[1]).ToHashSet(StringComparer.Ordinal);
        return required.Where(w=>!keys.Contains(w)).ToArray();
    }
    internal async Task Inspect(string folder,CancellationToken token)
    {
        Results.Clear();ToolsFound=false;
        void Add(string label,bool status,string note)=>Results.Add(new(label,status,note));
        Add("桌面运行环境",true,RuntimeInformation.FrameworkDescription+"   ·   "+RuntimeInformation.ProcessArchitecture);
        try{
            using var swatch=new MagickImage(MagickColors.SeaGreen,12,8);
            using var back=new MagickImage(swatch.ToByteArray(MagickFormat.Png));
            var imageOk=back.Width==12&&back.Height==8;
            Add("图像编解码",imageOk,imageOk?"Magick.NET   ·   PNG":"请重新解压完整程序包。");
        }catch(Exception){Add("图像编解码",false,"请重新解压完整程序包。");}
        try{
            var list=OcrEngine.AvailableRecognizerLanguages.Where(x=>OcrEngine.TryCreateFromLanguage(x)!=null).Select(x=>x.LanguageTag).ToArray();
            Add("文字识别",list.Length>0,list.Length>0?string.Join("   ·   ",list):"请在 Windows 语言设置中添加文字识别。");
        }catch(Exception){Add("文字识别",false,"请在 Windows 语言设置中添加文字识别。");}
        try{
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(24));
            Task<string> InspectTool(string name,string option)=>MovieTools.Run(name,new[]{"-hide_banner",option},limit.Token,toolDirectory:folder);
            ToolPaths.Resolve("ffmpeg",folder);ToolPaths.Resolve("ffprobe",folder);
            var ff=Head(await InspectTool("ffmpeg","-version"),"ffmpeg");
            var fp=Head(await InspectTool("ffprobe","-version"),"ffprobe");
            ToolsFound=true;
            Add("媒体工具",true,ff==fp?"FFmpeg / ffprobe   ·   "+ff:"FFmpeg   "+ff+"     ffprobe   "+fp);
            void Verify(string title,string list,params string[] names){
                var absent=Missing(list,names);
                Add(title,absent.Length==0,string.Join("  ·  ",absent.Length==0?names:absent));
            }
            Verify("视频与声音编码",await InspectTool("ffmpeg","-encoders"),"libx264","aac","libmp3lame","wmv2","wmav2","gif");
            Verify("录屏与摄像头接口",await InspectTool("ffmpeg","-devices"),"gdigrab","dshow");
            Verify("视频剪辑滤镜",await InspectTool("ffmpeg","-filters"),"zoompan","fps","overlay","gblur","amix","palettegen","paletteuse");
        }catch(OperationCanceledException) when(!token.IsCancellationRequested){
            Add("媒体工具",false,"检查超时，请核对组件目录。");
        }catch(Exception e)when(e is not OperationCanceledException){
            Add("媒体工具",false,e is FileNotFoundException?"需要 ffmpeg.exe 和 ffprobe.exe。":"请检查 FFmpeg 版本及配套文件。");
        }
        token.ThrowIfCancellationRequested();
    }
}

internal sealed class ComponentPanel
{
    internal readonly Window View;
    internal readonly TextBox DirectoryBox;
    internal readonly Button Apply,Browse,Refresh,Automatic;
    internal readonly StackPanel List=Col();
    internal readonly TextBlock State=T("正在检查本机组件…",13,Muted);
    readonly CancellationTokenSource lifetime=new();
    readonly App app;
    internal Task Work=Task.CompletedTask;
    internal ComponentCheck? Last;
    internal Func<Window,string?> Choose=owner=>{var f=new OpenFolderDialog{Title="选择包含 FFmpeg 的 bin 目录"};return f.ShowDialog(owner)==true?f.FolderName:null;};
    static TextBlock Para(string text,int size=13,string color=Muted,bool bold=false)
    {
        var b=T(text,size,color,bold);b.TextWrapping=TextWrapping.Wrap;return b;
    }
    internal ComponentPanel(App application,Window? owner)
    {
        app=application;
        var canvas=Col().Space(22,20,22,18);
        var frame=new ScrollViewer{Content=canvas,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(180,SystemParameters.WorkArea.Height-76)};
        View=Dialog(owner,"组件检查",Math.Min(642,SystemParameters.WorkArea.Width-32),frame);
        DirectoryBox=UserContent.Keep(new TextBox{Text=app.P.MediaToolsDirectory??"",IsReadOnly=true,MinWidth=40,
            Padding=new Thickness(7,4,7,4),VerticalContentAlignment=VerticalAlignment.Center});
        var automatic=Para("自动查找程序目录、tools 文件夹和系统路径",13,Muted);
        automatic.IsHitTestVisible=false;
        automatic.Margin=new Thickness(10,0,5,0);
        void Hint(){automatic.Visibility=DirectoryBox.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            DirectoryBox.ToolTip=DirectoryBox.Text.Length==0?null:DirectoryBox.Text;}
        DirectoryBox.TextChanged+=(_,_)=>Hint();Hint();
        var path=new Grid();path.Children.Add(DirectoryBox);path.Children.Add(automatic);
        var heading=Para("组件检查",21,Ink,true);
        var description=Para("只检查本机组件和识别语言，不读取摄像头或麦克风。");
        var note=Para("请选择可信的 FFmpeg 目录，再点“检查”。检查时会运行其中的 ffmpeg.exe 和 ffprobe.exe。",12);
        Browse=Btn("选择目录…",()=>{if(Choose(View) is {} choice)Select(choice);});
        Automatic=Btn("自动查找",()=>Select(""));
        Refresh=Btn("检查",()=>Work=Run(),"primary");
        var actions=new WrapPanel();
        actions.Children.Add(Browse);actions.Children.Add(Automatic.Space(4));actions.Children.Add(Refresh.Space(8));
        var bottom=new DockPanel{LastChildFill=true};
        Apply=Btn("应用",Save,"primary");Apply.IsEnabled=false;
        var close=Btn("关闭",View.Close);
        DockPanel.SetDock(Apply,Dock.Right);DockPanel.SetDock(close,Dock.Right);
        bottom.Children.Add(Apply.Space(7));bottom.Children.Add(close);bottom.Children.Add(State.Space(0,0,8));
        State.TextWrapping=TextWrapping.Wrap;
        canvas.Children.Add(heading);
        canvas.Children.Add(description.Space(0,6,0,16));
        List.MinHeight=217;
        canvas.Children.Add(Box(List,"White",10,12));
        canvas.Children.Add(Para("FFmpeg 位置",14,Ink,true).Space(0,16,0,6));
        canvas.Children.Add(path);
        canvas.Children.Add(note.Space(0,6,0,7));
        canvas.Children.Add(actions);
        canvas.Children.Add(bottom.Space(0,17));
        View.Loaded+=OnReady;
        View.Closed+=(_,_)=>lifetime.Cancel();
    }
    void OnReady(object? sender,EventArgs e)
    {
        View.Loaded-=OnReady;
        Work=Run();
    }
    void Select(string choice)
    {
        if(DirectoryBox.Text==choice)return;
        DirectoryBox.Text=choice;Last=null;Apply.IsEnabled=false;
        State.Text="目录已改变，请重新检查。";List.Opacity=.5;
    }
    internal async Task Run()
    {
        if(!Refresh.IsEnabled||lifetime.IsCancellationRequested)return;
        Apply.IsEnabled=Browse.IsEnabled=Automatic.IsEnabled=Refresh.IsEnabled=false;
        Last=null;State.Text="正在检查本机组件…";List.Opacity=.5;
        try{
            var check=new ComponentCheck();
            string folder=DirectoryBox.Text;
            await Task.Run(()=>check.Inspect(folder,lifetime.Token),lifetime.Token);
            if(lifetime.IsCancellationRequested)return;
            Last=check;
            List.Children.Clear();List.Opacity=1;
            foreach(var row in check.Results){
                var grid=new Grid();
                grid.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
                grid.ColumnDefinitions.Add(new(){Width=new GridLength(3.5,GridUnitType.Star)});
                var wrap=new DockPanel();
                var icon=Box(T(row.Ready?"✓":"!",13,row.Ready?Teal:"#9B5006",true),row.Ready?"#E0F8F0":"#FFF1D4",9,3,false);
                icon.Width=icon.Height=23;icon.HorizontalAlignment=HorizontalAlignment.Left;
                ((TextBlock)icon.Child).TextAlignment=System.Windows.TextAlignment.Center;
                wrap.Children.Add(icon);wrap.Children.Add(Para(row.Title,13,Ink,true).Space(10,0,6));
                var detail=Para(row.Detail,12,row.Ready?Muted:"#9B5006");
                Grid.SetColumn(detail,1);grid.Children.Add(wrap);grid.Children.Add(detail);
                List.Children.Add(grid.Space(1,4,1,4));
            }
            bool ok=check.Results.All(r=>r.Ready);
            State.Text=ok?"所需组件均已就绪。":"黄色标记列出缺少或异常的组件。";
            State.Foreground=B(ok?Teal:"#9B5006");
            Apply.IsEnabled=folder!=app.P.MediaToolsDirectory&&(folder.Length==0||check.ToolsFound);
        }catch(OperationCanceledException){}
        catch(Exception ex){State.Text=ex.GetBaseException().Message;}
        finally{Browse.IsEnabled=Automatic.IsEnabled=Refresh.IsEnabled=true;}
    }
    void Save()
    {
        if(!Apply.IsEnabled||Last==null)return;
        var before=app.P.MediaToolsDirectory;
        try{
            app.P.MediaToolsDirectory=DirectoryBox.Text;
            app.P.Save();
            ToolPaths.Selected=DirectoryBox.Text;
            State.Text="组件位置已保存。";
            Apply.IsEnabled=false;
        }catch(Exception e){
            app.P.MediaToolsDirectory=before;
            State.Text=e.Message;
        }
    }
}

internal sealed partial class App
{
    async Task ComponentProof(string root,Action<Window,string,int,int> snapshot)
    {
        string dir=Directory.CreateDirectory(Path.Combine(root,"components")).FullName;
        using var output=new StreamWriter(Path.Combine(dir,"components.tsv")){AutoFlush=true};
        int failures=0;
        void Check(string code,bool pass,string detail)
        {
            output.WriteLine($"component.{code}\t{(pass?"PASS":"FAIL")}\t{detail}");
            if(!pass)failures++;
        }
        static void Hit(Button btn)=>btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var choice=Directory.CreateDirectory(Path.Combine(dir,"素材 库","program")).FullName;
        var local=Directory.CreateDirectory(Path.Combine(choice,"tools")).FullName;
        var other=Directory.CreateDirectory(Path.Combine(dir,"other")).FullName;
        foreach(var n in new[]{Path.Combine(choice,"ffmpeg.exe"),Path.Combine(local,"ffmpeg.exe"),
            Path.Combine(local,"ffprobe.exe"),Path.Combine(other,"ffmpeg.exe"),Path.Combine(other,"ffprobe.exe")})File.WriteAllText(n,"fixture only");
        // These zero-content stand-ins exercise path resolution only and are never launched.
        string env=".;relative;\""+other+"\"";
        Check("paired",ToolPaths.Find("ffmpeg","",choice,env)==Path.Combine(local,"ffmpeg.exe")&&
            ToolPaths.Find("ffprobe","",choice,env)==Path.Combine(local,"ffprobe.exe"),"跳过不全的目录，优先选择程序旁有整套工具的 tools 目录");
        Check("chosen",ToolPaths.Find("ffmpeg",other,choice,env)==Path.Combine(other,"ffmpeg.exe"),"手动指定的完整目录优先于程序目录");
        Check("quoted",ToolPaths.Find("ffprobe","",dir,env)==Path.Combine(other,"ffprobe.exe"),"带引号的路径和无效相对路径");
        bool invalid=false;try{ToolPaths.Find("ffprobe",choice,dir,env);}catch(FileNotFoundException){invalid=true;}
        Check("exclusive",invalid,"指定目录缺少探测器时给出错误，避免混用其他版本");
        var absent=ComponentCheck.Missing(" V... libx264rgb alternate\n A... aac primary\n","libx264","aac","wmv2");
        Check("exact",absent.SequenceEqual(new[]{"libx264","wmv2"}),"仅精确匹配编码器名称，避开相似名称");
        string before=P.MediaToolsDirectory,was=ToolPaths.Selected;
        P.MediaToolsDirectory=ToolPaths.Selected="";
        var dialog=new ComponentPanel(this,null);
        try{
            dialog.View.Show();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await dialog.Work;
            Check("detect",dialog.Last is {ToolsFound:true}&&dialog.Last.Results.Count==7,"工具返回有效的文件版本，完成七组检查");
            if(dialog.Last is {} done)
            {
                for(int j=0;j<done.Results.Count;j++){
                    var state=done.Results[j];
                    Check("builtin"+j,state.Ready,state.Title+"  "+state.Detail);
                }
            }
            dialog.View.UpdateLayout();
            snapshot(dialog.View,"components",624,548);
            string missing=Path.Combine(dir,"missing");
            dialog.Choose=_=>missing;
            Hit(dialog.Browse);
            Check("dirty",!dialog.Apply.IsEnabled&&dialog.Last==null,"选择目录后需要重新检查");
            Hit(dialog.Refresh);await dialog.Work;
            Check("missing",dialog.Last is {ToolsFound:false}&&!dialog.Apply.IsEnabled&&ToolPaths.Selected=="","不存在的目录不应用，原配置保留");
            var folder=Path.GetDirectoryName(ToolPaths.Resolve("ffmpeg",""))!;
            dialog.Choose=_=>folder;Hit(dialog.Browse);Hit(dialog.Refresh);await dialog.Work;
            bool ready=dialog.Apply.IsEnabled&&dialog.Last?.ToolsFound==true;
            Hit(dialog.Apply);
            Check("activate",ready&&ToolPaths.Selected==folder&&P.MediaToolsDirectory==folder&&!dialog.Apply.IsEnabled,
                "切换到本机完整工具目录并应用，检查读取到的设置");
            Hit(dialog.Automatic);Hit(dialog.Refresh);await dialog.Work;Hit(dialog.Apply);
            Check("auto",dialog.Last?.ToolsFound==true&&ToolPaths.Selected==""&&P.MediaToolsDirectory=="","恢复自动查找并应用");
            Hit(dialog.Refresh);
            var check=dialog.Work;
            dialog.View.Close();
            await check;
            Check("cancel",!dialog.View.IsLoaded&&check.IsCompletedSuccessfully,"检查过程中关闭窗口会取消查询");
        }finally{
            if(dialog.View.IsLoaded)dialog.View.Close();
            P.MediaToolsDirectory=before;ToolPaths.Selected=was;
            foreach(var file in Directory.EnumerateFiles(dir,"*.exe",SearchOption.AllDirectories))
                if(File.ReadAllText(file)=="fixture only")File.Delete(file);
        }
        if(failures!=0)throw new InvalidDataException($"Component checks failed: {failures}");
    }
}
