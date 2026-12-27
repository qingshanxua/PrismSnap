using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using Microsoft.Win32;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Preferences
{
    public bool ScanStraighten {get;set;}
    public bool ScanDuplex {get;set;}
    public bool ScanReverse {get;set;}
    public bool ScanContrastEnabled {get;set;}
    public int ScanStrength {get;set;}=10;
    public bool ScanGammaEnabled {get;set;}
    public double ScanGamma {get;set;}=1.2;
    public bool ScanSkip {get;set;}=true;
    public bool ScanOpen {get;set;}
    public string ScanFormat {get;set;}="";
    public int ScanQuality {get;set;}=95;
    public bool ScanLossless {get;set;}=true;
    public bool ScanSharpYuv {get;set;}=true;
    public int ScanTiff {get;set;}
}
public partial class Artboard
{
    internal void ScanContrast(int strength)=>Replace(Correct(Render(),0,strength,0,1));
}
internal sealed partial class PageStudio
{
    readonly CheckBox lossless=Flag("WebP 无损",true),sharpYuv=Flag("增强 YUV 转换",true),openDirectory=Flag("打开输出目录");
    readonly TextBox contrastLevel=BoxText("10"),gammaLevel=BoxText("1.2"),mailSubject=BoxText("文档扫描件"),note=BoxText(""),tiffQuality=BoxText("95");
    readonly Button quickSave=Btn("将拼图另存为…",()=>{});
    readonly ComboBox device=new(){MinHeight=30,MaxWidth=193};
    readonly List<string> scannerIds=new();
    readonly CheckBox defaultMail=Flag("使用默认邮件程序");
    FrameworkElement? mailFields;
    const string chooser="使用系统扫描向导";
    string Ext=>ImageCodec.ExportTypes[format.SelectedIndex];
    static double GammaInput(TextBox box)
    {
        if((double.TryParse(box.Text,out double v)||double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v))&&double.IsFinite(v)&&v>=.1&&v<=5)return v;
        throw new ArgumentException("伽马范围 0.1 至 5。");
    }
    FrameworkElement ScanInputs()
    {
        device.Items.Add(chooser);device.SelectedIndex=0;
        contrast.Content="对比度";gamma.Content="伽马";
        contrastLevel.ToolTip="-100 至 100，默认 +10";gammaLevel.ToolTip="0.1 至 5，大于 1 时变亮";
        angle.IsChecked=P.ScanStraighten;duplex.IsChecked=P.ScanDuplex;reverse.IsChecked=P.ScanReverse;
        contrast.IsChecked=P.ScanContrastEnabled;gamma.IsChecked=P.ScanGammaEnabled;
        contrastLevel.Text=P.ScanStrength.ToString();gammaLevel.Text=P.ScanGamma.ToString("0.###");
        lossless.IsChecked=P.ScanLossless;sharpYuv.IsChecked=P.ScanSharpYuv;
        openDirectory.IsChecked=P.ScanOpen;skip.IsChecked=P.ScanSkip;quality.Text=P.ScanQuality.ToString();
        compression.SelectedIndex=Math.Clamp(P.ScanTiff,0,5);
        contrastLevel.Width=67;gammaLevel.Width=67;
        if(Array.IndexOf(ImageCodec.ExportTypes,P.ScanFormat) is int ix&&ix>=0)format.SelectedIndex=ix;
        note.AcceptsReturn=true;note.MinHeight=48;note.TextWrapping=TextWrapping.Wrap;
        mailFields=Col(Field("邮件主题",mailSubject),Field("正文",note),defaultMail,T("未勾选时保存 EML 草稿",12,Muted));
        body.Children.Add(mailFields);
        return Col(T("扫描与校正",14,Ink,true).Space(0,14,0,7),device,
            Row(Btn("刷新设备",RefreshDevices),Btn("扫描…",Scan)),Row(duplex,reverse),angle,
            Row(contrast,contrastLevel),Row(gamma,gammaLevel).Space(0,4),Btn("重排正反面…",Duplex).Space(0,4),Btn("选中页面批量校正",Enhance));
    }
    void RememberScanSettings()
    {
        P.ScanDuplex=duplex.IsChecked==true;P.ScanReverse=reverse.IsChecked==true;P.ScanStraighten=angle.IsChecked==true;
        P.ScanContrastEnabled=contrast.IsChecked==true;P.ScanGammaEnabled=gamma.IsChecked==true;
        if(int.TryParse(contrastLevel.Text,out var c)&&c>=-100&&c<=100)P.ScanStrength=c;
        try{P.ScanGamma=GammaInput(gammaLevel);}catch(ArgumentException){ }
        if(int.TryParse(quality.Text,out int q)&&q>=1&&q<=100)P.ScanQuality=q;
        P.ScanSkip=skip.IsChecked==true;P.ScanOpen=openDirectory.IsChecked==true;P.ScanFormat=Ext;
        P.ScanLossless=lossless.IsChecked==true;P.ScanSharpYuv=sharpYuv.IsChecked==true;P.ScanTiff=Math.Max(0,compression.SelectedIndex);
        P.Save();
    }
    void EncodingFields()
    {
        bool mail=output.SelectedIndex==8;
        if(mailFields!=null)mailFields.Visibility=mail?Visibility.Visible:Visibility.Collapsed;
        lossless.Visibility=sharpYuv.Visibility=Ext=="webp"?Visibility.Visible:Visibility.Collapsed;
        sharpYuv.IsEnabled=lossless.IsChecked!=true;
        quality.IsEnabled=Ext is "jpg" or "pdf" or "avif" or "jp2" or "jxl"||Ext=="webp"&&sharpYuv.IsEnabled||Ext=="tif"&&P.SettingsFor(Ext).Tiff==5;
        skip.Visibility=remember.Visibility=openDirectory.Visibility=mail?Visibility.Collapsed:Visibility.Visible;
    }
    void ResetCount(){serial.Text="1";step.Text="1";digits.Text="3";skip.IsChecked=true;remember.IsChecked=false;}
    void RefreshDevices()
    {
        try{SetDevices(Send.Scanners());}
        catch(Exception ex){SetDevices(Array.Empty<(string,string)>());status.Text=ex.GetBaseException().Message;}
    }
    void SetDevices(IReadOnlyList<(string Id,string Name)> items)
    {
        string? previous=device.SelectedIndex>0&&device.SelectedIndex<=scannerIds.Count?scannerIds[device.SelectedIndex-1]:null;
        device.Items.Clear();scannerIds.Clear();device.Items.Add(chooser);
        foreach(var d in items){scannerIds.Add(d.Id);device.Items.Add(d.Name);}
        device.SelectedIndex=previous==null?(items.Count>0?1:0):scannerIds.IndexOf(previous)+1;
        status.Text=items.Count>0?$"已找到 {items.Count} 台 WIA 扫描仪。":"未找到扫描仪。请连接 WIA 设备，或从文件导入。";
    }
    BitmapSource? Acquire()
    {
        if(App.Testing)throw new InvalidOperationException("测试使用预置样页。");
        return Send.Scan(this,device.SelectedIndex>0?scannerIds[device.SelectedIndex-1]:null);
    }
    void PageDraw()
    {
        if(Active is not {} page)return;
        new DrawingSession(this,page.Board,P).ShowDialog();
        Refresh(list.SelectedIndex);
    }
    void SaveJoined()
    {
        try{
            var items=Target();
            if(app.SaveAs(GrayMaybe(ContactSheet.Compose(items,Layout())),this)&&items.Count==pages.Count)dirty=false;
        }catch(Exception ex){Warn(ex.GetBaseException().Message);}
    }
    BitmapSource DocumentPage(PageSource page,int index)
    {
        if(title.IsChecked!=true&&number.IsChecked!=true&&shadow.IsChecked!=true&&string.IsNullOrWhiteSpace(heading.Text))return Render(page);
        string caption=(number.IsChecked==true?$"{index+1:00}   ":"")+(title.IsChecked==true?page.Title:"");
        return GrayMaybe(ContactSheet.Compose(new[]{page with{Title=caption}},new ContactOptions(0,0,1,100,back.Text,family,fontSize,bold,false,
            caption.Length>0,shadow.IsChecked==true,heading.Text,1,false)));
    }
    CodecOptions ScanEncoding()=>P.SettingsFor(Ext) with{Lossless=lossless.IsChecked==true,SharpYuv=sharpYuv.IsChecked==true,Quality=quality.IsEnabled?Int(quality,1,100):P.Quality};
    List<string> NumberExport(string dir,List<PageSource> items)
    {
        int first=Int(serial,0,999999999),delta=Int(step,1,999999),places=Int(digits,1,9);
        var options=ScanEncoding();
        var result=PageIO.Numbered(dir,prefix.Text,Ext,first,delta,places,skip.IsChecked==true,items.Select(Render).ToArray(),options.Quality,
            next=>{serial.Text=next.ToString();if(remember.IsChecked==true){P.PageCounter=next;P.Save();}},options);
        P.KeepCounter=remember.IsChecked==true;
        if(!P.KeepCounter)P.PageCounter=1;
        P.PagePrefix=prefix.Text;P.PageStep=delta;P.PageDigits=places;P.Save();return result;
    }
    void MailPages(List<PageSource> items)
    {
        if(defaultMail.IsChecked==true){
            if(MailBridge.Show(this,mailSubject.Text,note.Text,DraftParts(items)))RememberScanSettings();
            return;
        }
        var save=new SaveFileDialog{Filter="邮件草稿|*.eml",FileName="扫描件.eml",DefaultExt=".eml"};
        if(save.ShowDialog(this)!=true)return;
        WriteDraft(save.FileName,items);RememberScanSettings();
        status.Text=$"本地草稿已保存，共 {items.Count} 个附件。请在邮件客户端中确认收件人。";
    }
    MessageDraft.Part[] DraftParts(List<PageSource> items)
    {
        string ext=Ext;
        if(string.IsNullOrWhiteSpace(prefix.Text))throw new ArgumentException("请填写附件名。");
        var opts=ScanEncoding();
        int start=Int(serial,0,999999999),delta=Int(step,1,999999),places=Int(digits,1,9);
        var now=DateTime.Now;
        var parts=items.Select((item,i)=>{
            int n=checked(start+i*delta);
            var picture=item.Render();
            string stem=FilePattern.Render(prefix.Text,now,n,picture.PixelWidth,picture.PixelHeight);
            if(!FilePattern.Numbered(prefix.Text))stem+="_"+n.ToString("D"+places);
            return new MessageDraft.Part(MessageDraft.ValidName(stem,ext),()=>{
                if(ext!="prism")return new MemoryStream(ImageCodec.Encode(Render(item),ext,opts),false);
                string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".prism");
                try{App.SaveOutput(file,Render(item),opts.Quality);return new MemoryStream(File.ReadAllBytes(file),false);}
                finally{if(File.Exists(file))File.Delete(file);}
            });
        }).ToArray();
        if(parts.Select(x=>x.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=parts.Length)throw new IOException("附件重名，请缩短文件名或修改模板。");
        return parts;
    }
    void WriteDraft(string path,List<PageSource> items)
    {
        var parts=DraftParts(items);
        Images.Write(path,tmp=>{using var f=File.Create(tmp);MessageDraft.WriteMany(f,mailSubject.Text,note.Text,parts);});
    }
}
