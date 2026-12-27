using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace PrismSnap;

internal sealed class SeriesPlan
{
    public string Capture {get; set;}="full";
    public int IntervalMs {get;set;}=5000;
    public int Limit {get;set;}=10;
    public bool Scheduled {get;set;}
    public bool Repeat {get;set;}
    public DateTime Start {get;set;}=DateTime.Today.AddHours(9);
    public DateTime End {get;set;}=DateTime.Today.AddHours(18);
    public int Week {get;set;}=62;
    public int Duration {get;set;}
    public string Folder{get;set;}="";
    internal string Workspace {get;set;}="";
    public string Template {get;set;}="拍摄_$Y$M$D_$H$N$S_####";
    public int Counter {get;set;}=1;
    public bool ResetDaily {get;set;}=true;
    public bool DateFolder {get;set;}
    public bool Cursor {get;set;}
    public bool DateStamp {get;set;}
    public string StampFormat{get;set;}="yyyy-MM-dd HH:mm:ss";
    public string StampColor{get;set;}="#FFFFFF";
    public int StampSize{get;set;}=18;
    public int StampPosition{get;set;}=5;
    public bool StampShadow{get;set;}=true;
    public bool Gray {get;set;}
    public int Colors {get;set;}
    public int Quality {get;set;}=94;
    public int Sampling {get;set;}
    public bool SharpYuv {get;set;}=true;
    public bool WebpLossless {get;set;}
    public bool ProfilePdf {get;set;}=true;
    public bool SkipOwnWindows {get;set;}=true;
    public string Format {get;set;}="png";
    public bool Open {get;set;}
    public bool PreventSleep {get;set;}
    public bool Border {get;set;}
    public bool Controls {get;set;}=true;
    public bool Taskbar {get;set;}=true;
    public bool Exit {get;set;}
    public string CounterDay{get;set;}="";
    public int Width{get;set;}=800;
    public int Height{get;set;}=600;
    internal SeriesPlan Clone()=>(SeriesPlan)MemberwiseClone();

    // In weekly mode the start day owns the entire window, including a midnight crossing.
    internal (DateTime begin,DateTime end)? WindowAt(DateTime now)
    {
        if(!Scheduled)return (now,DateTime.MaxValue);
        if(!Repeat)return End>Start&&End>now?(Start,End):null;
        if(Week==0||Start.TimeOfDay==End.TimeOfDay)return null;
        for(int i=-1;i<=7;i++)
        {
            var date=now.Date.AddDays(i);
            if((Week&(1<<(int)date.DayOfWeek))==0)continue;
            var a=date.Add(Start.TimeOfDay);var b=date.Add(End.TimeOfDay);
            if(b<a)b=b.AddDays(1);
            if(b>now)return (a,b);
        }
        return null;
    }
    internal string Allocate(DateTime now)
    {
        var day=now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        string dir=FilePattern.DirectoryName(Folder,now,Workspace);if(DateFolder)dir=Path.Combine(dir,day);
        Directory.CreateDirectory(dir);
        if(ResetDaily&&CounterDay.Length>0&&CounterDay!=day)Counter=1;
        CounterDay=day;
        int start=Math.Max(1,Counter);
        var name=FilePattern.RenderFor(Template,now,start,Width,Height,Workspace);
        bool series=FilePattern.Numbered(Template);
        for(int i=0;i<100000;i++)
        {
            int n=checked(start+i);
            var stem=series?FilePattern.RenderFor(Template,now,n,Width,Height,Workspace):name+(i==0?"":"_"+(i+1));
            var path=Path.Combine(dir,stem+"."+FilePattern.Extension(Format));
            if(!File.Exists(path)){Counter=checked(n+1);return path;}
        }
        throw new IOException("文件名重复次数过多，请更改编号或输出目录。");
    }
}
internal static class FilePattern
{
    static string CleanSegment(string segment)
    {
        foreach(char c in Path.GetInvalidFileNameChars())segment=segment.Replace(c,'_');
        segment=segment.Trim(' ','.');if(segment.Length==0)segment="_";
        return Reserved.IsMatch(segment)?"_"+segment:segment;
    }
    internal static string DirectoryName(string path,DateTime time,string space="")
    {
        string value=Environment.ExpandEnvironmentVariables(path
            .Replace("%MYDOCUMENTS%",Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),StringComparison.OrdinalIgnoreCase)
            .Replace("%MYDESKTOP%",Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),StringComparison.OrdinalIgnoreCase));
        if(!string.IsNullOrEmpty(space))value=value.Replace("%WORKSPACE%",CleanSegment(space),StringComparison.OrdinalIgnoreCase)
            .Replace("%NAME%",CleanSegment(space),StringComparison.OrdinalIgnoreCase);
        string F(string f)=>time.ToString(f,CultureInfo.InvariantCulture);
        return value.Replace("{date}",F("yyyy-MM-dd")).Replace("{year}",F("yyyy")).Replace("{month}",F("MM")).Replace("{day}",F("dd"))
            .Replace("$Y",F("yyyy")).Replace("$M",F("MM")).Replace("$D",F("dd"));
    }
    private static readonly Regex Digits=new("#+|\\{n(?::(\\d{1,2}))?\\}",RegexOptions.Compiled|RegexOptions.IgnoreCase);
    private static readonly Regex Reserved=new(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase);
    internal static bool Numbered(string template)=>Digits.IsMatch(template);
    internal static string Extension(string ext)
    {
        ext=ext.TrimStart('.').ToLowerInvariant();
        if(!ImageCodec.ExportTypes.Contains(ext))throw new InvalidDataException("输出格式不受支持");
        return ext;
    }
    internal static string Render(string template,DateTime now,int n,int width=0,int height=0)=>RenderFor(template,now,n,width,height,"");
    internal static string RenderFor(string template,DateTime now,int n,int width,int height,string workspace)
    {
        string F(string f)=>now.ToString(f,CultureInfo.InvariantCulture);
        string name=template.Replace("{date}",F("yyyyMMdd")).Replace("{time}",F("HHmmss")).Replace("{ms}",F("fff"))
            .Replace("{width}",width.ToString()).Replace("{height}",height.ToString())
            .Replace("$Y",F("yyyy")).Replace("$y",F("yy")).Replace("$M",F("MM")).Replace("$D",F("dd"))
            .Replace("$H",F("HH")).Replace("$N",F("mm")).Replace("$S",F("ss")).Replace("$Z",F("fff"))
            .Replace("$W",width.ToString()).Replace("$h",height.ToString());
        name=Digits.Replace(name,m=>n.ToString("D"+(m.Value.StartsWith('#')?Math.Min(10,m.Length):m.Groups[1].Success?Math.Clamp(int.Parse(m.Groups[1].Value),1,10):1),CultureInfo.InvariantCulture));
        const string alphabet="0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        name=Regex.Replace(name,"@",_=>alphabet[Random.Shared.Next(alphabet.Length)].ToString());
        name=Regex.Replace(name,"%(COMPUTERNAME|USERNAME|WORKSPACE)%",m=>m.Groups[1].Value.ToUpperInvariant() switch{
            "COMPUTERNAME"=>Environment.MachineName,"USERNAME"=>Environment.UserName,_=>workspace},RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
        name=name.Trim(' ','.');
        if(name.Length==0)name="截图";
        if(Reserved.IsMatch(name))name="_"+name;
        if(name.Length>200)throw new InvalidDataException("文件名超过 200 个字符，请缩短模板。");
        return name;
    }
}
internal sealed partial class Preferences
{
    public Dictionary<string,string> SpaceFolders{get;set;}=new();
    public bool UseSpaces{get;set;}=true;
    public bool FollowSpace{get;set;}=true;
    public bool FullTitle{get;set;}
    public bool DoubleClose{get;set;}
    public bool ConfirmOverwrite{get;set;}
    public string ActiveColor{get;set;}="#136F63";
    public string PageBackground{get;set;}="#E8EDF2";
    public bool GridBackground{get;set;}=true;
    public bool DimOutside{get;set;}=true;
    public bool WheelZoom{get;set;}
    public bool RememberFiles{get;set;}=true;
    public string FirstTool{get;set;}="move";
    public bool ActiveScreen{get;set;}
    public bool ThinLines{get;set;}
    public bool ZoomLoupe{get;set;}=true;
    public bool CountdownVisible{get;set;}=true;
    public int ScrollDelay{get;set;}=450;
    public int Dpi{get;set;}=96;
    public bool NaturalDpi{get;set;}
    public int BarScale{get;set;}=100;
    public string BarColor{get;set;}="#FFFFFF";
    public string BarAction{get;set;}="tray";
    public int DropAction{get;set;}
    public string Theme{get;set;}="默认";
    public bool OpenExternal{get;set;}
    public bool OpenSavedFile{get;set;}
    public int OutputColors{get;set;}
    public bool GrayOutput{get;set;}
    public bool AnnounceSave{get;set;}=true;
    
    public int Serial {get;set;}=1;
    public string LastDate {get;set;}="";
    public bool ResetDaily {get;set;}=true;
    public bool DayFolder {get;set;}
    public List<string> Templates{get;set;}=new(){"截图_{date}_{time}_{ms}","$Y-$M-$D_$H$N$S","ScreenShot#####","{date}_###_{width}x{height}"};
    public SeriesPlan Plan{get;set;}=new();
    public bool ResetDelay{get;set;}
    public bool Chime{get;set;}
    public bool AskBeforeOutput{get;set;}
    public bool OpenSavedFolder{get;set;}
    public bool EditFirst{get;set;}
    public bool DrawFirst{get;set;}
    public string CaptionText{get;set;}="";
    public int CaptionPosition{get;set;}=4;
    public string CaptionColor{get;set;}="#FFFFFF";
    public int CaptionSize{get;set;}=20;
    public bool CaptionShadow{get;set;}=true;
    public string StampTemplate{get;set;}="yyyy-MM-dd HH:mm:ss";
    public int StampPosition{get;set;}=5;
    public string StampColor{get;set;}="#FFFFFF";
    public int StampSize{get;set;}=18;
    public bool StampShadow{get;set;}=true;
    internal string Allocate(string? folder,string? ext,int width,int height,DateTime now)
    {
        string dir=folder??FilePattern.DirectoryName(Folder,now,Space);
        string day=now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(DayFolder&&folder==null)dir=Path.Combine(dir,day);
        Directory.CreateDirectory(dir);
        if(ResetDaily&&LastDate.Length>0&&LastDate!=day)Serial=1;
        LastDate=day;
        bool numbered=FilePattern.Numbered(Naming);
        for(int i=0;i<100000;i++)
        {
            int seq=checked(Math.Max(Serial,1)+i);
            string stem=FilePattern.RenderFor(Naming,now,seq,width,height,Space);
            string file=Path.Combine(dir,stem+(!numbered&&i>0?"_"+(i+1):"")+"."+FilePattern.Extension(ext??Format));
            if(!File.Exists(file)){if(numbered)Serial=checked(seq+1);return file;}
        }
        throw new IOException("请更换文件名模板或输出目录。");
    }
}
