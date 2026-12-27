using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Win32;

namespace PrismSnap;

/// <summary>All published outputs here require a user action. Office automation creates fresh, unsaved documents.</summary>
public static class Send
{
    static dynamic StartOffice(string id)
    {
        var cls = Type.GetTypeFromProgID(id);
        if (cls == null) throw new InvalidOperationException($"未检测到 {id} 桌面组件，请安装对应的桌面版软件。");
        return Activator.CreateInstance(cls) ?? throw new InvalidOperationException("应用启动失败。");
    }
    internal static byte[] Png(BitmapSource image)
    {
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(PngSource.Exact(image)));
        encoder.Save(stream);
        return stream.ToArray();
    }

    static void FreeCom(object? item)
    {
        if(item!=null&&Marshal.IsComObject(item))Marshal.ReleaseComObject(item);
    }
    internal static List<(string Id,string Name)> Scanners()
    {
        var list=new List<(string,string)>();
        dynamic? manager=null,infos=null;
        try{
            manager=StartOffice("WIA.DeviceManager");infos=manager.DeviceInfos;
            for(int i=1;i<=(int)infos.Count;i++){
                dynamic? info=null,props=null,label=null;
                try{
                    info=infos[i];if((int)info.Type!=1)continue;
                    string id=info.DeviceID;
                    string name="WIA "+(list.Count+1);
                    try{props=info.Properties;label=props["Name"];name=label.Value;}catch(COMException){}
                    list.Add((id,name));
                }finally{FreeCom((object?)label);FreeCom((object?)props);FreeCom((object?)info);}
            }
        }finally{FreeCom((object?)infos);FreeCom((object?)manager);}
        return list;
    }
    public static BitmapSource? Scan(Window? owner,string? deviceId=null)
    {
        const string png="{B96B3CAF-0728-11D3-9D7B-0000F81EF32E}";
        dynamic? manager=null,infos=null,device=null,items=null,selected=null,dialog=null,scan=null;
        try{
            dialog=StartOffice("WIA.CommonDialog");
            if(deviceId==null)scan=dialog.ShowAcquireImage(1,1,131072,png,true,true,false);
            else{
                manager=StartOffice("WIA.DeviceManager");infos=manager.DeviceInfos;
                for(int i=1;i<=(int)infos.Count;i++){
                    dynamic? info=null;
                    try{info=infos[i];if((string)info.DeviceID==deviceId){device=info.Connect();break;}}
                    finally{FreeCom((object?)info);}
                }
                if(device==null)throw new InvalidOperationException("扫描仪已断开，请刷新设备列表。");
                items=dialog.ShowSelectItems(device,1,131072,true,true,false);
                if(items is null||(int)items.Count<1)return null;
                selected=items[1];scan=dialog.ShowTransfer(selected,png,false);
            }
            if(scan==null)return null;
            var temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".png");
            try{
                scan.SaveFile(temp);
                using var stream=File.OpenRead(temp);
                var picture=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                picture.Freeze();return picture;
            }finally{File.Delete(temp);}
        }
        catch(COMException ex) when ((uint)ex.ErrorCode==0x80210064||(uint)ex.ErrorCode==0x800704C7){return null;}
        catch(COMException ex){throw new InvalidOperationException($"扫描失败，请检查 WIA 扫描仪连接和驱动。\n{ex.Message}",ex);}
        finally{
            FreeCom((object?)scan);FreeCom((object?)selected);FreeCom((object?)items);FreeCom((object?)device);FreeCom((object?)infos);
            FreeCom((object?)manager);FreeCom((object?)dialog);
        }
    }

    internal static FixedDocument Layout(IReadOnlyList<BitmapSource> images, double width, double height)
    {
        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(width, height);
        foreach (var image in images)
        {
            var page = new FixedPage { Width = width, Height = height, Background = Brushes.White };
            double inset = Math.Min(24, Math.Min(width, height) * .04);
            var view = new Image { Source = image, Width = width - 2 * inset, Height = height - 2 * inset, Stretch = Stretch.Uniform };
            FixedPage.SetLeft(view, inset);
            FixedPage.SetTop(view, inset);
            page.Children.Add(view);
            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            doc.Pages.Add(content);
        }
        return doc;
    }
    public static void Print(Window? owner, IReadOnlyList<BitmapSource> images)
    {
        if (images.Count == 0) throw new ArgumentException("请先选择需要打印的图片。");
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var doc = Layout(images, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        dialog.PrintDocument(doc.DocumentPaginator, $"棱镜截图 · {images.Count} 页");
    }

    internal static Func<BitmapSource,BitmapSource>? PrepareOffice{get;set;}
    internal static Func<Window?,string,BitmapSource,bool>? Custom{get;set;}
    public static void To(Window? owner, string kind, BitmapSource image)
    {
        if(Custom?.Invoke(owner,kind,image)==true)return;
        if(kind is "word" or "excel" or "powerpoint" && PrepareOffice!=null)image=PrepareOffice(image);
        var bytes = Png(image);

        if (kind == "onenote") { Note(owner, bytes); return; }
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PrismSnap", "Share"));
        string path = Path.Combine(dir.FullName, "PrismSnap_" + Guid.NewGuid().ToString("N") + ".png");

        try
        {
            File.WriteAllBytes(path, bytes);
            switch (kind)
            {
                case "word":case "excel":case "powerpoint":
                    Office(kind,path);break;
                default: throw new ArgumentException("未知输出目标。");
            }
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }
    // Tests invoke the same insertion code on a new, hidden document and save only that document.
    internal static void Office(string kind,string imagePath,string? testFile=null)
    {
        bool probing=testFile!=null;
        var (program,process)=kind switch{
            "word"=>("Word.Application","WINWORD"),
            "excel"=>("Excel.Application","EXCEL"),
            "powerpoint"=>("PowerPoint.Application","POWERPNT"),
            _=>throw new ArgumentException("未知 Office 类型。")
        };
        if(probing&&Process.GetProcessesByName(process).Length>0)throw new InvalidOperationException("当前已有活动的 Office 实例，跳过后台文档测试。");
        dynamic app=StartOffice(program);
        dynamic? document=null;
        try{
            if(kind=="word"){
                if(!probing)app.Visible=true;
                document=app.Documents.Add(Visible:!probing);
                dynamic item=document.InlineShapes.AddPicture(imagePath,false,true);
                dynamic page=document.PageSetup;
                Fit(item,(float)(page.PageWidth-page.LeftMargin-page.RightMargin),(float)(page.PageHeight-page.TopMargin-page.BottomMargin-12));
                if(probing)document.SaveAs2(testFile,16,AddToRecentFiles:false);else document.Activate();
            }else if(kind=="excel"){
                if(!probing)app.Visible=true;
                document=app.Workbooks.Add();
                document.Worksheets[1].Shapes.AddPicture(imagePath,0,-1,12f,12f,-1f,-1f);
                if(probing)document.SaveAs(testFile,51,AddToMru:false);else document.Activate();
            }else{
                if(!probing)app.Visible=-1;
                document=app.Presentations.Add(probing?0:-1);
                dynamic slide=document.Slides.Add(1,12);
                float width=document.PageSetup.SlideWidth,height=document.PageSetup.SlideHeight;
                dynamic item=slide.Shapes.AddPicture(imagePath,0,-1,0f,0f,-1f,-1f);
                Fit(item,width-36,height-36);
                item.Left=(width-item.Width)/2;item.Top=(height-item.Height)/2;
                if(probing)document.SaveAs(testFile,24,0);
            }
        }finally{
            if(probing){
                try{
                    if(document!=null){
                        if(kind=="powerpoint"){document.Saved=-1;document.Close();}
                        else if(kind=="excel")document.Close(false);
                        else document.Close(0);
                    }
                }finally{
                    try{
                        int left=kind=="word"?app.Documents.Count:kind=="excel"?app.Workbooks.Count:app.Presentations.Count;
                        if(left==0){if(kind=="word")app.Quit(0);else app.Quit();}
                    }finally{
                        if(document!=null&&Marshal.IsComObject(document))Marshal.FinalReleaseComObject(document);
                        if(Marshal.IsComObject(app))Marshal.FinalReleaseComObject(app);
                    }
                }
            }
        }
    }
    static void Fit(dynamic item, float width, float height)
    {
        float originalWidth=(float)item.Width,originalHeight=(float)item.Height;
        if(originalWidth<=0||originalHeight<=0)return;
        float factor=Math.Min(width/originalWidth,height/originalHeight);
        if(factor<1&&factor>0){item.Width=originalWidth*factor;item.Height=originalHeight*factor;}
    }
    static void Note(Window? owner, byte[] bytes)
    {
        dynamic app = StartOffice("OneNote.Application");
        string section = (string)app.Windows.CurrentWindow.CurrentSectionId;
        if (string.IsNullOrWhiteSpace(section)) throw new InvalidOperationException("请先在 OneNote 桌面版中打开目标分区。");
        const string question = "在 OneNote 当前分区中新建页面并插入图片？如果笔记本已开启同步，图片也会同步。";
        if (!Ask(owner, question)) return;
        string page;
        app.CreateNewPage(section, out page, 0);
        app.UpdatePageContent(NotePage(page,bytes));
        app.NavigateTo(page);
    }
    internal static string NotePage(string page,byte[] bytes)
    {
        XNamespace ns = "http://schemas.microsoft.com/office/onenote/2013/onenote";
        var xml = new XElement(ns + "Page", new XAttribute(XNamespace.Xmlns + "one", ns.NamespaceName), new XAttribute("ID", page),
            new XElement(ns + "Image", new XAttribute("format", "png"),
                new XElement(ns + "Position", new XAttribute("x", 36), new XAttribute("y", 90), new XAttribute("z", 0)),
                new XElement(ns + "Data", Convert.ToBase64String(bytes))));
        return xml.ToString(SaveOptions.DisableFormatting);
    }
    static bool Ask(Window? owner, string prompt)
    {
        return (owner?.IsVisible == true
            ? MessageBox.Show(owner, prompt, "棱镜截图", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(prompt, "棱镜截图", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)) == MessageBoxResult.Yes;
    }

    internal static void OutlookDraft(string subject,string body,string name,string? source,byte[]? bytes)
    {
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"prism-draft-"+Guid.NewGuid().ToString("N"))).FullName;
        if(Path.GetFileName(name)!=name||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new InvalidDataException("无效的附件名。");
        var path=Path.Combine(dir,name);
        try{
            if(source==null)File.WriteAllBytes(path,bytes!);else File.Copy(source,path);
            dynamic mail=StartOffice("Outlook.Application").CreateItem(0);
            mail.Subject=subject;mail.Body=body;
            mail.Attachments.Add(path,1,1,name);
            mail.Display(false);
        }finally{
            if(File.Exists(path))File.Delete(path);
            if(Directory.Exists(dir))Directory.Delete(dir,false);
        }
    }
}
