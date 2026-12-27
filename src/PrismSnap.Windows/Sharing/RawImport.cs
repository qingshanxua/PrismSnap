using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Desk
{
    static string RawName(RawPreview.Kind mode)=>UiLanguage.Text(mode switch{
        RawPreview.Kind.Jpeg=>"内嵌 JPEG 预览",
        RawPreview.Kind.Bayer=>"通用色阵列预览",
        _=>"相机解码器"
    });
    void RawImport()
    {
        var file=new OpenFileDialog{
            Title=UiLanguage.Text("导入相机原片"),Filter=UiLanguage.Text("相机 RAW 原片")+"|"+Images.RawPatterns,InitialDirectory=Folder
        };
        string? path=App.Testing&&TestOpenImages!=null?TestOpenImages(file)?.FirstOrDefault():file.ShowDialog(this)==true?file.FileName:null;
        if(path==null)return;
        try{
            var options=RawPreview.Find(path);
            var frame=SelectRaw(path,options,0,out var mode);
            P.Space=P.SpaceFor(path);
            AddBoard(new Artboard(frame),path,rawSource:mode);
            Folder=Path.GetDirectoryName(path)!;app.Remember(path);
        }
        catch(OperationCanceledException){}
        catch(Exception e){Warn(Path.GetFileName(path)+"\n"+e.GetBaseException().Message);}
    }
    Artboard ReadPhoto(string path,out RawPreview.Kind mode)
    {
        mode=RawPreview.Kind.Camera;
        try{return new Artboard(Images.Load(path));}
        catch(InvalidDataException)when(Images.CameraSource(path)){
            var options=RawPreview.Find(path);
            if(options.Choices.Count<2)throw;
            return new Artboard(SelectRaw(path,options,1,out mode));
        }
    }
    BitmapSource SelectRaw(string path,RawPreview raw,int initial,out RawPreview.Kind mode)
    {
        var root=Col().Space(22,18,22,17);
        var win=Dialog(this,"导入相机原片",Math.Min(Math.Max(SystemParameters.WorkArea.Width-28,448),740),root);
        var source=UiLanguage.Preserve(T(Path.GetFileName(path),15,Ink,true));
        source.TextTrimming=TextTrimming.CharacterEllipsis;
        var head=new DockPanel();
        var lockText=Box(T("RAW 只读",12,Teal,true),"#E0F3EA",6,6,false);DockPanel.SetDock(lockText,Dock.Right);
        head.Children.Add(lockText);head.Children.Add(source);root.Children.Add(head);
        var pick=new ComboBox{Name="RawSource",ItemsSource=raw.Choices.Select(c=>
            RawName(c.Mode)+(c.Width>0?$"      {c.Width} × {c.Height} px":"")).ToArray()};
        var row=new DockPanel();row.Children.Add(T("图像来源",13,Muted).Space(0,0,14));row.Children.Add(pick);
        root.Children.Add(row.Space(0,12,0,10));
        var image=new Image{Name="RawResult",Stretch=Stretch.Uniform,Margin=new Thickness(12)};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        var stage=new Grid{Height=Math.Clamp(SystemParameters.WorkArea.Height-336,105,342)};
        var message=T("正在解码…",14,"#F4FAFA",true);
        message.TextWrapping=TextWrapping.Wrap;message.TextAlignment=TextAlignment.Center;
        message.HorizontalAlignment=HorizontalAlignment.Center;message.VerticalAlignment=VerticalAlignment.Center;
        stage.Children.Add(image);stage.Children.Add(message.Space(15,12,15,12));
        root.Children.Add(Box(stage,"#1F303B",9,0,false));
        var hint=T("",13,Muted);
        hint.TextWrapping=TextWrapping.Wrap;hint.MinHeight=36;
        root.Children.Add(hint.Space(0,10,0,8));
        var summary=T("",13,Ink,true);summary.Name="RawSummary";summary.TextTrimming=TextTrimming.CharacterEllipsis;
        var accept=Btn("导入到编辑器",()=>win.DialogResult=true,"primary");accept.Name="RawAccept";accept.IsDefault=true;accept.IsEnabled=false;
        var controls=Row(Btn("取消",win.Close),accept.Space(8));
        var foot=new DockPanel();DockPanel.SetDock(controls,Dock.Right);foot.Children.Add(controls);foot.Children.Add(summary);root.Children.Add(foot);
        CancellationTokenSource? current=null;
        var limiter=new SemaphoreSlim(1,1);
        bool closed=false;
        async void Load()
        {
            if(closed||!win.IsVisible||pick.SelectedIndex<0)return;
            current?.Cancel();
            var cancel=current=new();
            var entry=raw.Choices[pick.SelectedIndex];
            var stop=cancel.Token;
            accept.IsEnabled=false;image.Source=null;summary.Text="";
            hint.Text=UiLanguage.Text(entry.Mode switch {
                RawPreview.Kind.Camera=>"由相机解码器处理原始数据。图像以 8 位 sRGB 导入，保存时另选文件。",
                RawPreview.Kind.Jpeg=>"使用文件内的 JPEG。尺寸和细节取决于相机生成的预览图。",
                _=>"按标准色阵列生成近似预览。未套用相机色彩配置、镜头或白平衡校正。"
            });
            message.Visibility=Visibility.Visible;
            message.Text=UiLanguage.Text("正在解码…");
            try{
                await limiter.WaitAsync(stop);
                BitmapSource result;
                try{result=await Task.Run(()=>raw.Open(entry,stop),stop);}
                finally{limiter.Release();}
                if(stop.IsCancellationRequested||closed)return;
                image.Source=result;message.Visibility=Visibility.Collapsed;
                summary.Text=$"{result.PixelWidth} × {result.PixelHeight} px    ·    "+RawName(entry.Mode);
                accept.IsEnabled=true;
            }
            catch(OperationCanceledException){}
            catch(Exception){
                if(stop.IsCancellationRequested||closed)return;
                message.Text=UiLanguage.Text(raw.Choices.Count>1?"此来源解码失败，请切换图像来源。":"此文件未能解码，请检查相机型号及文件完整性。");
                summary.Text=UiLanguage.Text("未导入");
            }finally{if(current==cancel)current=null;cancel.Dispose();}
        }
        win.Loaded+=(_,_)=>{if(pick.SelectedIndex==initial)Load();else pick.SelectedIndex=initial;};
        pick.SelectionChanged+=(_,_)=>Load();
        win.Closed+=(_,_)=>{closed=true;current?.Cancel();};
        if(win.ShowDialog()!=true||image.Source is not BitmapSource imported)throw new OperationCanceledException();
        mode=raw.Choices[pick.SelectedIndex].Mode;
        return imported;
    }
}
