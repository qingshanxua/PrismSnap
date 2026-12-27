using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PrismSnap;

// The default installation uses the current Windows profile. A package marked
// PrismSnap.portable keeps its settings and default capture folder beside the app.
internal sealed class ProfileStore
{
    internal static ProfileStore Current {get;}=new(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));

    internal const string Marker="PrismSnap.portable";
    const string Token=@"{App}\";
    internal readonly string Root,Config,InitialFolder,Instance;
    internal readonly bool Portable;
    internal string Status {get;private set;}="";
    bool readonlyMode,invalid;
    internal ProfileStore(string beside,string local,string pictures)
    {
        Root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(beside));
        Portable=File.Exists(Path.Combine(Root,Marker));
        Config=Portable?Path.Combine(Root,"Data","settings.json"):Path.Combine(local,"PrismSnap2","settings.json");
        InitialFolder=Portable?Path.Combine(Root,"Data","Pictures"):Path.Combine(pictures,"棱镜截图");
        Instance=Portable?"."+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(Root.ToUpperInvariant())))[..24]:"";
    }

    static bool Inside(string relative)=>!Path.IsPathRooted(relative)&&relative!=".."&&
        !relative.StartsWith(@"..\",StringComparison.Ordinal)&&!relative.StartsWith("../",StringComparison.Ordinal);
    internal string Remap(string value,bool writing)
    {
        if(!Portable||string.IsNullOrWhiteSpace(value))return value;
        if(writing){
            if(!Path.IsPathFullyQualified(value))return value;
            try{
                var relative=Path.GetRelativePath(Root,value);
                return Inside(relative)?Token+relative:value;
            }catch(Exception e)when(e is ArgumentException or IOException or NotSupportedException){return value;}
        }
        if(!value.StartsWith(Token,StringComparison.Ordinal))return value;
        var part=value[Token.Length..];
        if(!Inside(part))throw new InvalidDataException();
        string file=Path.GetFullPath(part,Root);
        if(!Inside(Path.GetRelativePath(Root,file)))throw new InvalidDataException();
        return file;
    }
    // Only path properties are relocatable. Names, captions and watermark text
    // must never change, even if they happen to look like paths.
    void RemapPaths(JsonObject data,bool writing)
    {
        void Field(JsonObject parent,string name){
            if(parent[name] is JsonValue v&&v.TryGetValue<string>(out var text))parent[name]=Remap(text,writing);
        }
        foreach(var key in new[]{"Folder","LastDirectory","MediaToolsDirectory"})Field(data,key);
        foreach(var name in new[]{"Spaces","SpaceFolders"})
            if(data[name] is JsonObject spaces)
                foreach(var key in spaces.Select(x=>x.Key).ToArray())Field(spaces,key);
        if(data["Recent"] is JsonArray recent)
            for(int i=0;i<recent.Count;i++)if(recent[i] is JsonValue v&&v.TryGetValue<string>(out var text))recent[i]=Remap(text,writing);
        if(data["Editors"] is JsonArray editors)foreach(var editor in editors.OfType<JsonObject>())Field(editor,"Path");
        if(data["Recording"] is JsonObject recording){Field(recording,"Folder");Field(recording,"LastFile");}
        if(data["Plan"] is JsonObject plan)Field(plan,"Folder");
        if(data["Trim"] is JsonObject trim)Field(trim,"File");
    }
    internal Preferences Load()
    {
        var fallback=new Preferences{Folder=InitialFolder};
        if(Portable){
            try{
                var dir=Directory.CreateDirectory(Path.GetDirectoryName(Config)!).FullName;
                using var test=new FileStream(Path.Combine(dir,"."+Guid.NewGuid().ToString("N")+".test"),
                    FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
                Status="便携目录只读，本次不会保存设置。请将整个程序包解压到可写目录。";readonlyMode=true;
            }
        }
        if(!File.Exists(Config))return fallback;
        try{
            var data=JsonNode.Parse(File.ReadAllText(Config))?.AsObject()??throw new InvalidDataException();
            if(Portable)RemapPaths(data,false);
            var settings=data.Deserialize<Preferences>()??throw new InvalidDataException();
            if(settings.Space==null||settings.Spaces==null||settings.Spaces.Count==0||settings.Keys==null||
                settings.Actions==null||settings.Recent==null||settings.Folder==null)throw new InvalidDataException();
            if(Portable&&data["Folder"]==null)settings.Folder=InitialFolder;
            return settings;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException or ArgumentException){
            invalid=true;
            if(!readonlyMode)Status="设置文件读取失败。已加载默认设置，下次写入前会保留原文件副本。";
            return fallback;
        }
    }
    internal void Save(Preferences values)
    {
        if(readonlyMode)return;
        Directory.CreateDirectory(Path.GetDirectoryName(Config)!);
        if(invalid&&File.Exists(Config)){
            File.Copy(Config,Config+"."+Guid.NewGuid().ToString("N")+".bak",false);
            invalid=false;
        }
        var opt=new JsonSerializerOptions{WriteIndented=true,IgnoreReadOnlyProperties=true};
        var data=JsonSerializer.SerializeToNode(values,opt)!.AsObject();
        if(Portable)RemapPaths(data,true);
        Images.Write(Config,t=>File.WriteAllText(t,data.ToJsonString(opt),new UTF8Encoding(false)));
    }
}

internal sealed partial class App
{
    static void PortableProof(string root)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"profiles")).FullName;
        string local=Path.Combine(dir,"Local"),pictures=Path.Combine(dir,"Pictures");
        using var log=new StreamWriter(Path.Combine(dir,"relocation.tsv")){AutoFlush=true};
        void Check(string code,bool ok,string detail){
            log.WriteLine($"portable.{code}\t{(ok?"PASS":"FAIL")}\t{detail}");
            if(!ok)throw new InvalidDataException(code);
        }
        ProfileStore Store(string name,bool mark=true){
            var place=Directory.CreateDirectory(Path.Combine(dir,name)).FullName;
            if(mark)File.WriteAllText(Path.Combine(place,ProfileStore.Marker),"portable");
            return new ProfileStore(place,local,pictures);
        }
        var plain=Store("普通程序",false);
        var original=plain.Load();original.Width=452;plain.Save(original);
        Check("normal",!plain.Portable&&plain.Instance==""&&plain.Config==Path.Combine(local,"PrismSnap2","settings.json")&&
            original.Folder==Path.Combine(pictures,"棱镜截图")&&plain.Load().Width==452,"标准模式继续读取用户目录，保留原设置结构");
        var a=Store("随身磁盘 一");var b=Store("随身磁盘 二");
        Check("instance",a.Instance.Length>10&&a.Instance!=b.Instance&&a.Instance==Store("随身磁盘 一").Instance,
            "便携版按路径分开实例，同一包重复打开复用实例");
        var first=a.Load();
        Check("folder",first.Folder==Path.Combine(a.Root,"Data","Pictures")&&a.Config==Path.Combine(a.Root,"Data","settings.json"),
            "便携版新配置和截图目录位于应用旁的 Data 文件夹");
        string A(string name)=>Path.Combine(a.Root,name);
        string B(string name)=>Path.Combine(b.Root,name);
        first.Watermark=A("这是正文");
        first.Spaces[first.Space]=A("Desk");
        first.SpaceFolders[first.Space]=A("Dated\\{year}");
        first.Trim.File=A("Logo.png");
        first.Editors.Add(new("例图工具",A("Tools\\Sketch.exe")));
        first.Recent.Add(A("Desk\\测试.fsc"));first.Recent.Add(Path.Combine(a.Root+"X","外部.png"));
        first.Recording.Folder=A("Studio");first.Recording.LastFile=A("Studio\\Video 01.mp4");
        first.Plan.Folder=A("Plan");
        first.MediaToolsDirectory=A("Codes");
        first.LastDirectory=A("Desk");first.Height=878;
        a.Save(first);
        Check("clean",first.MediaToolsDirectory==A("Codes")&&first.Trim.File==A("Logo.png")&&
            File.ReadAllText(a.Config).Contains(@"{App}\\Logo.png"),"写入随包路径时保留内存中的完整路径");
        Directory.CreateDirectory(Path.GetDirectoryName(b.Config)!);
        File.Copy(a.Config,b.Config);
        var next=b.Load();
        Check("moved",next.Spaces[next.Space]==B("Desk")&&next.SpaceFolders[next.Space]==B("Dated\\{year}")&&
            next.LastDirectory==B("Desk")&&next.Trim.File==B("Logo.png")&&next.Height==878&&next.Watermark==first.Watermark,
            "换目录后工作区、变量目录和水印文件重定位，外观和水印正文原样保留");
        Check("recent",next.Recent.Count==2&&next.Recent[0]==B("Desk\\测试.fsc")&&next.Recent[1]==first.Recent[1],
            "同名前缀的外部目录及包外文件保持绝对路径");
        Check("recording",next.Recording.Folder==B("Studio")&&next.Recording.LastFile==B("Studio\\Video 01.mp4")&&
            next.Plan.Folder==B("Plan")&&next.MediaToolsDirectory==B("Codes")&&next.Editors.Last().Path==B("Tools\\Sketch.exe"),
            "重定位录制、自动截图、媒体工具及外部编辑器");
        next.Width=370;b.Save(next);
        Check("independent",plain.Load().Width==452&&a.Load().Width==first.Width&&b.Load().Width==370,
            "两份便携目录和一份普通配置相互独立");
        var problem=Store("异常包");var def=problem.Load();
        var broken=new[]{"{oops", "{\"Folder\":\"{App}\\\\..\\\\Outside\"}", "{\"Actions\":null}"};
        for(int i=0;i<broken.Length;i++){
            var target=new ProfileStore(problem.Root,local,pictures);
            File.WriteAllText(target.Config,broken[i]);
            var read=target.Load();target.Save(read);
            var copies=Directory.EnumerateFiles(Path.GetDirectoryName(target.Config)!,"*.bak");
            Check("repair"+i,target.Status!=""&&read.Folder==def.Folder&&copies.Any(f=>File.ReadAllText(f)==broken[i]),
                "非完整 JSON、越界相对路径或关键列表缺失时重置并逐字保留异常副本");
        }
        var blocked=Store("目录只读");
        File.WriteAllText(Path.Combine(blocked.Root,"Data"),"taken");
        var temp=blocked.Load();blocked.Save(temp);
        Check("readonly",blocked.Status.Length>0&&!File.Exists(blocked.Config)&&plain.Load().Width==452,
            "目录不可写时仅使用当前会话，未改写另一套设置");
    }
}
