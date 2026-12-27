using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Preferences
{
    public bool AltPeek {get;set;}=true;
    public RecordingPrefs Recording {get;set;}=new();
}
internal sealed partial class App
{
    internal void ApplyProfile()
    {
        ToolPaths.Selected=P.MediaToolsDirectory??"";
        Images.AlternateLoad=ImageCodec.Load;
        SheetPrint.PrintPreset=P.PrintStyle;SheetPrint.PdfPreset=P.PdfStyle;
        SheetPrint.Remember=(pdf,profile)=>{if(pdf)P.PdfStyle=profile;else P.PrintStyle=profile;P.Save();};
        Send.PrepareOffice=Images.PrepareClipboard=b=>P.IndexedClipboard?Artboard.Reduce(b,256,true):b;
        Studio.Draft=(owner,file)=>MessageDraft.DialogFor(owner,P,null,file).ShowDialog();
        Send.Custom=(owner,kind,image)=>{
            switch(kind){
                case "ftp":NetworkExport.Create(owner,P,image).ShowDialog();return true;
                case "email":MessageDraft.DialogFor(owner,P,image).ShowDialog();return true;
                case "external":ExternalApps.Open(owner,P,image);return true;
                default:return false;
            }
        };
        Snip.ChooseFixed=FixedChoice;Snip.PasteForPin=Images.Paste;
        Snip.Loupe=P.ZoomLoupe;
        Snip.ThinLines=P.ThinLines;Snip.UseTiny=P.UseTiny;
        Snip.ScrollDelay=Math.Clamp(P.ScrollDelay,25,5000);
        Snip.Instruments=P.Instruments;Snip.OnColor=ShowColor;
        BindPins();
        Studio.Preferences=P.Recording??new();
        Studio.EditDrawing=Artboard.DrawingDialog;
        Studio.Save=options=>{P.Recording=options;Studio.Preferences=options;if(!Testing)P.Save();};
        CaptureEngine.FileName=(fmt,now,n,w,h)=>FilePattern.RenderFor(fmt,now,n,w,h,P.Space);
        Studio.ChooseCanvas=Testing?null:MovieDimensions.Choose;
        Studio.ExportFrame=(owner,image,suggested)=>{
            var preview=new ExportStudio(owner,P,image,"png",System.IO.Path.Combine(P.Folder,suggested));
            if(preview.ShowDialog()!=true||preview.Saved==null)return null;
            Remember(preview.Saved);return preview.Saved;
        };
        Studio.ScreenColor=()=>Snip.SampleScreenColor() is {} color?$"#{color.R:X2}{color.G:X2}{color.B:X2}":null;
        Studio.SelectArea=async (mode,w,h)=>{
            bool vis=DockBar.IsVisible;DockBar.Hide();
            try{await System.Threading.Tasks.Task.Delay(180);return await Snip.Region(mode,w,h);}finally{if(vis)DockBar.Reveal();}
        };
    }
    internal BitmapSource PrepareFile(BitmapSource b)
    {
        var dpi=b.DpiX;
        if(P.GrayOutput)b=new FormatConvertedBitmap(b,PixelFormats.Gray8,null,0);
        if(P.OutputColors>0)b=Artboard.Reduce(b,P.OutputColors,true);
        return Images.WithResolution(b,dpi);
    }
    internal string? OpenedFolderInTest,SelectedFileInTest;
    internal void RevealFile(string path)
    {
        ShellTarget.Reveal(path,Testing?selected=>SelectedFileInTest=selected:null);
    }
    internal void Explore(string path)
    {
        var target=ShellTarget.Folder(path);
        if(Testing){OpenedFolderInTest=target.FileName;return;}
        using var launched=System.Diagnostics.Process.Start(target);
    }
    internal string? DeliverExtras(BitmapSource b,string target)
    {
        if(P.Copy||target=="copy")Images.Copy(b);
        if(!P.AutoSave&&target!="save")return null;
        var path=P.NewFile(width:b.PixelWidth,height:b.PixelHeight);
        if(P.ShowSaveProgress)Notify("正在保存文件…");
        SaveOutput(path,PrepareFile(b),P.Quality,P);
        Remember(path);
        if(P.AnnounceSave)Notify("已保存到 "+path);
        if(P.OpenExternal)ExternalApps.Open(null,P,b,prompt:false,saved:P.OpenSavedFile?path:null);
        if(P.OpenSavedFolder)Explore(Path.GetDirectoryName(path)!);
        return path;
    }
    internal bool Review(BitmapSource image,string destination)
    {
        var preview=new Image{Source=image,Height=Math.Min(380,SystemParameters.WorkArea.Height*.45),Stretch=Stretch.Uniform};
        var panel=Col(T("确认截图",19,Ink,true),T($"{image.PixelWidth:N0} × {image.PixelHeight:N0} px    ·    {Dest[destination]}",13,Muted).Space(0,6,0,14),
            Box(preview,"#E9EEF3")).Space(20,18,20,18);
        var win=Dialog(Desk,"输出预览",Math.Min(716,SystemParameters.WorkArea.Width-32),panel);
        var edit=Btn("打开到编辑器",()=>{win.Close();Editor().Add(image);});
        var accept=Btn("确认输出",()=>win.DialogResult=true,"primary");accept.IsDefault=true;
        var back=Btn("取消",win.Close);back.IsCancel=true;
        var buttons=Row(back,edit.Space(7,0,8),accept);buttons.HorizontalAlignment=HorizontalAlignment.Right;panel.Children.Add(buttons.Space(0,14));
        return win.ShowDialog()==true;
    }
}

public partial class Artboard
{
    private bool wheelToZoom,gridBackground=true,dimOutside=true;
    internal void Configure(Preferences p,bool initial)
    {
        scroll.Background=Brush(p.PageBackground);
        wheelToZoom=p.WheelZoom;gridBackground=p.GridBackground;dimOutside=p.DimOutside;
        moveWithAlt=p.MoveRequiresAlt;gripCount=p.GripCount;showCanvasGrips=p.ShowCanvasHandles;GripLayout();
        KeyHints(p.ClassicKeys);if(initial)PickTool(p.FirstTool);view.InvalidateVisual();
    }
}
internal sealed partial class Desk
{
    private Button? done;
    internal void ApplyProfile()
    {
        foreach(var item in Docs){
            if(item.Frames!=null){foreach(var art in item.Frames.Edited)art?.Configure(P,false);}
            else item.Editor.Configure(P,false);
        }
        Redraw();
    }
    internal void AddForOutput(BitmapSource source,string destination)
    {
        Add(source);Current!.FinishTo=destination;ShowFinish();if(P.DrawImmediately)Draw();
    }
    private void ShowFinish()
    {
        if(done!=null){tools.Children.Remove(done);done=null;}
        if(Current?.FinishTo is not {} target||!App.Dest.TryGetValue(target,out var name))return;
        done=Btn("完成  ·  "+name,FinalOutput,"primary","完成编辑，输出至"+name);
        tools.Children.Insert(0,done);
    }
    private void FinalOutput()
    {
        try{CompleteDelivery();}catch(Exception ex){Warn("输出失败，已保留图片。\n"+ex.GetBaseException().Message);}
    }
    private void CompleteDelivery()
    {
        var d=Current;
        if(d?.FinishTo is not {} target)return;
        var b=d.Editor.Render();
        if(app.DeliverExtras(b,target) is {} path&&target=="save"){
            if(P.AutoProject&&d.Editor.HasMarks)SaveCompanion(d,path);
            if(!d.Editor.HasMarks){d.Path=path;d.Title=Path.GetFileName(path);d.Editor.Dirty=false;}
        }
        switch(target)
        {
            case "copy":case "save":break;
            case "as": if(!Save(d,true))return;break;
            case "pin":app.Pin(b);break;
            case "ocr":Recognize();break;
            case "print":app.PrintDelivery(this,b);break;
            default:Send.To(this,target,b);break;
        }
        d.FinishTo=null;Redraw();
    }
}
