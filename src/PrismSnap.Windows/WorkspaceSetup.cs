using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Preferences
{
    public bool LocateWorkspace{get;set;}
    internal string SpaceFor(string file)
    {
        if(!UseSpaces||!LocateWorkspace||string.IsNullOrWhiteSpace(file))return Space;
        string path=Path.GetFullPath(file);string best=Space;int length=0;
        foreach(var key in Spaces.Keys){
            if(!SpaceFolders.TryGetValue(key,out var folder)||string.IsNullOrWhiteSpace(folder))continue;
            try{
                var pathBase=FilePattern.DirectoryName(folder,DateTime.Now,key);
                if(!Path.IsPathFullyQualified(pathBase))continue;
                var root=Path.GetFullPath(pathBase).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
                if(root.Length>length&&path.StartsWith(root,StringComparison.OrdinalIgnoreCase)){best=key;length=root.Length;}
            }catch(Exception e)when(e is NotSupportedException or ArgumentException or IOException){}
        }
        return best;
    }
}
internal sealed partial class Desk
{
    string WorkspaceLocation(string name,bool lastFirst)
    {
        string preset=P.SpaceFolders.GetValueOrDefault(name,"");
        string recent=P.Spaces.GetValueOrDefault(name,"");
        foreach(var entry in lastFirst?new[]{recent,preset}:new[]{preset,recent}){
            if(string.IsNullOrWhiteSpace(entry))continue;
            string path=FilePattern.DirectoryName(entry,DateTime.Now,name);
            if(Path.IsPathFullyQualified(path)&&Directory.Exists(path))return path;
        }
        return FilePattern.DirectoryName(P.Folder,DateTime.Now,name);
    }
    void ExploreWorkspace(string name,bool lastFirst)
    {
        try{
            var dir=WorkspaceLocation(name,lastFirst);
            if(Directory.Exists(dir))app.Explore(dir);
            else app.OpenFolder();
        }catch(Exception ex){Warn(ex.GetBaseException().Message);}
    }
    object[] WorkspaceContext(string name)
    {
        bool has=Docs.Any(d=>d.Space==name);
        MenuItem SendGroup(bool copy){
            var menu=new MenuItem{Header=copy?"复制此处所有标签到":"移动此处所有标签到",IsEnabled=has&&P.Spaces.Count>1};
            foreach(var other in P.Spaces.Keys.Where(x=>x!=name)){
                var target=Item(other,()=>GroupMove(name,other,copy));
                target.ToolTip=P.SpaceFolders.GetValueOrDefault(other,"");
                menu.Items.Add(target);
            }
            return menu;
        }
        MenuItem Here(bool all,bool copy){
            string cmd=all?(copy?"复制所有标签到这里":"移动所有标签到这里"):(copy?"复制当前标签到这里":"移动当前标签到这里");
            var item=Item(cmd,()=>Transfer(name,all,copy));
            item.IsEnabled=(copy||P.Space!=name)&&(all?Group.Any():Current!=null);return item;
        }
        return new object[]{Here(false,false),Here(false,true),Here(true,false),Here(true,true),"",
            SendGroup(false),SendGroup(true),"",
            Item("打开默认文件夹",()=>ExploreWorkspace(name,false)),
            Item("打开上次使用的文件夹",()=>ExploreWorkspace(name,true),name==P.Space?"Shift+W":""),
            Item("工作区选项…",()=>WorkspaceOptions().ShowDialog(),"Ctrl+F12")};
    }
    internal string? OverWorkspace(Point mouse)
    {
        if(!P.UseSpaces||!P.RightDrag||!workStrip.IsVisible)return null;
        foreach(Button b in workStrip.Children.OfType<Button>())
            if(new Rect(b.TranslatePoint(new Point(),this),b.RenderSize).Contains(mouse))return b.DataContext as string;
        return null;
    }
    void WorkspaceGesture(Button b,string name)
    {
        b.DataContext=name;
        b.MouseDoubleClick+=(_,e)=>{if(e.ChangedButton!=MouseButton.Left)return;e.Handled=true;WorkspaceOptions().ShowDialog();};
        Point? origin=null;
        b.PreviewMouseLeftButtonDown+=(_,e)=>origin=e.GetPosition(this);
        b.PreviewMouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed){origin=null;return;}
            if(origin is not {} start||(e.GetPosition(this)-start).Length<SystemParameters.MinimumHorizontalDragDistance)return;
            origin=null;b.ReleaseMouseCapture();
            TabDrag(b,new(name,null));
        };
    }
    Document CopyDocument(Document from,string target)
    {
        var copy=new Document(from.Editor.Duplicate(),Path.GetFileNameWithoutExtension(from.Title)+" · 副本",target,null);
        if(from.Frames is {} seq)
        {
            var dest=new FrameSet(seq.Pictures,seq.Delay,seq.Loops,seq.Animated){Index=seq.Index};
            for(int n=0;n<seq.Count;n++)if(n!=dest.Index&&seq.Edited[n]!=null)dest.Edited[n]=seq.Edited[n]!.Duplicate();
            dest.Edited[seq.Index]=copy.Editor;copy.Frames=dest;
            foreach(var a in dest.Edited)if(a!=null){a.Configure(P,false);a.Changed+=RefreshTabs;a.Changed+=SpaceBadges;}
        }
        else{copy.Editor.Configure(P,false);copy.Editor.Changed+=RefreshTabs;copy.Editor.Changed+=SpaceBadges;}
        return copy;
    }
    internal void GroupMove(string origin,string target,bool copy)
    {
        if(origin==target||!P.Spaces.ContainsKey(target))return;
        var rows=Docs.Where(x=>x.Space==origin).ToArray();if(rows.Length==0)return;
        Document? first=null;
        foreach(var old in rows)
        {
            if(copy){var row=CopyDocument(old,target);Docs.Add(row);first??=row;}
            else{old.Space=target;first??=old;}
        }
        if(P.FollowSpace)Pick(first);
        else Pick(Current?.Space==P.Space?Current:Group.LastOrDefault());
        P.Save();
    }
    void SpaceBadges()
    {
        foreach(Button b in workStrip.Children.OfType<Button>()){
            if(b.DataContext is not string id||b.Content is not TextBlock text)continue;
            int count=Docs.Count(d=>d.Space==id);
            bool dirty=Docs.Any(d=>d.Space==id&&d.Dirty);
            text.Text=id+(count==0?"":"  ·  "+count)+(dirty?"  ●":"");
            text.Foreground=B(dirty?"#B94430":P.Space==id?Teal:count>0?Ink:Muted);
        }
    }
    internal void SetSpaces(IReadOnlyList<(string Id,string Name,string Location)> changes,int shown)
    {
        if(changes.Count!=P.Spaces.Count||changes.Any(c=>!P.Spaces.ContainsKey(c.Id)||string.IsNullOrWhiteSpace(c.Name))
            ||changes.Select(c=>c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=changes.Count)
            throw new ArgumentException("名称需要填写且须互不重复。");
        if(changes.Any(c=>c.Location.Length>0&&!Path.IsPathFullyQualified(FilePattern.DirectoryName(c.Location,DateTime.Now,c.Name))))
            throw new ArgumentException("默认文件夹请填写完整路径，留空则记住上次位置。");
        var map=changes.ToDictionary(c=>c.Id,c=>c.Name);
        var used=changes.ToDictionary(c=>c.Name,c=>P.Spaces[c.Id]);
        var folders=changes.Where(c=>c.Location!="").ToDictionary(c=>c.Name,c=>c.Location);
        foreach(var item in Docs)item.Space=map.GetValueOrDefault(item.Space,item.Space);
        P.Space=map.GetValueOrDefault(P.Space,P.Space);P.Spaces=used;P.SpaceFolders=folders;
        P.WorkspaceCount=Math.Clamp(shown,1,changes.Count);P.UseSpaces=true;
        P.Save();Redraw();
    }
    internal Window WorkspaceOptions()
    {
        var panel=new DockPanel{Margin=new Thickness(20)};
        var win=Dialog(this,"工作区选项",Math.Min(838,SystemParameters.WorkArea.Width-16),panel);
        win.SizeToContent=SizeToContent.Manual;win.Height=Math.Min(691,SystemParameters.WorkArea.Height-14);
        var list=Col();
        var show=new ComboBox{ItemsSource=Enumerable.Range(1,P.Spaces.Count).ToArray(),Width=65,SelectedIndex=Math.Min(P.WorkspaceCount,P.Spaces.Count)-1};
        var locate=new CheckBox{Content="按文件位置自动选择工作区",ToolTip="按住 Ctrl 打开或拖入文件，保留当前工作区",IsChecked=P.LocateWorkspace,VerticalAlignment=VerticalAlignment.Center};
        var top=Col(Row(T("工作区",20,Ink,true),T("常用数量",13,Muted).Space(25,0,12),show,locate.Space(20)),
            T("未填写默认文件夹时沿用该工作区最近的位置。调整排序会同时调整数字快捷键。",13,Muted).Space(0,10),
            Row(T("编号",12,Muted),T("名称",12,Muted).Space(28),T("默认文件夹",12,Muted).Space(167)).Space(12,19,0,6));
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        var rows=P.Spaces.Keys.Select(id=>(Id:id,Name:new TextBox{Text=id,Width=164},Location:new TextBox{Text=P.SpaceFolders.GetValueOrDefault(id,""),Width=321})).ToList();
        void Build()
        {
            foreach(var card in list.Children.OfType<Border>())if(card.Child is StackPanel old)old.Children.Clear();
            list.Children.Clear();
            for(int k=0;k<rows.Count;k++)
            {
                int i=k;var row=rows[i];
                void Order(int direction){
                    if(i+direction<0||i+direction>=rows.Count)return;
                    (rows[i],rows[i+direction])=(rows[i+direction],rows[i]);Build();
                }
                var browse=Btn("选择",()=>{
                    var d=new OpenFolderDialog{Title="默认文件夹",InitialDirectory=FilePattern.DirectoryName(row.Location.Text,DateTime.Now,row.Name.Text)};
                    if(d.ShowDialog(win)==true)row.Location.Text=d.FolderName;
                });
                var index=T((i+1).ToString("00"),13,Teal,true);index.Width=39;
                var cells=Row(index,row.Name,row.Location.Space(14),browse.Space(6),Btn("清空",()=>row.Location.Clear()),Btn("↑",()=>Order(-1)),Btn("↓",()=>Order(1)));
                list.Children.Add(Box(cells,i%2==0?"White":"#F0F4F6",5,7,false));
            }
        }
        void Apply(){
            try{SetSpaces(rows.Select(r=>(r.Id,r.Name.Text.Trim(),r.Location.Text.Trim())).ToList(),show.SelectedIndex+1);P.LocateWorkspace=locate.IsChecked==true;P.Save();win.DialogResult=true;}
            catch(Exception ex){Warn(ex.GetBaseException().Message);}
        }
        var actions=Row(Btn("取消",win.Close),Btn("保存设置",Apply,"primary").Space(9));
        actions.HorizontalAlignment=HorizontalAlignment.Right;DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions.Space(0,14));
        panel.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto});
        Build();return win;
    }
    internal void VerifyWorkspaces(string path,Action<Window,string,int,int> snapshot)
    {
        using var report=new StreamWriter(Path.Combine(path,"workspaces.tsv")){AutoFlush=true};
        void Check(string id,bool ok){report.WriteLine(id+"\t"+(ok?"PASS":"FAIL"));if(!ok)throw new InvalidDataException(id);}
        var saved=app.P;app.P=new Preferences{Folder=path};try{
            var source=App.DecorSample();Add(source);Add(source);var original=Current!;
            var a=P.Space;var b=P.Spaces.Keys.ElementAt(1);var c=P.Spaces.Keys.ElementAt(2);
            GroupMove(a,b,true);Check("group.copy",Docs.Count==4&&Current!=original&&Current?.Space==b&&Docs[0].Editor!=Docs[2].Editor);
            GroupMove(a,c,false);Check("group.move",Docs.Count==4&&original.Space==c&&Docs.Count(x=>x.Space==c)==2);
            var changes=P.Spaces.Keys.Select(k=>(k,k==c?"手册":k,k==c?path:"")).Reverse().ToArray();
            SetSpaces(changes,5);Check("group.rename",original.Space=="手册"&&P.Space=="手册"&&Folder==path);
            Check("group.order",P.Spaces.Keys.First()=="工作区 10"&&P.WorkspaceCount==5&&P.VisibleSpaces.Count()==6);
            Check("group.badge",workStrip.Children.OfType<Button>().Any(x=>x.Content is TextBlock t&&t.Text.Contains('●')));
            bool rejected=false;try{SetSpaces(P.Spaces.Keys.Select(k=>(k,"重复","")).ToArray(),3);}catch(ArgumentException){rejected=true;}
            Check("group.conflict",rejected&&P.WorkspaceCount==5&&Docs.Count==4);
            P.SpaceFolders["手册"]=@"C:\Pictures\PrismSnap\Manual";
            var panel=WorkspaceOptions();
            try{snapshot(panel,"workspaces",810,621);}
            finally{panel.Close();P.SpaceFolders["手册"]=path;}
            string sub=Directory.CreateDirectory(Path.Combine(path,b)).FullName;string capture=Path.Combine(sub,"example.png");
            Images.Save(capture,source);
            P.SpaceFolders[b]=Path.Combine(path,"%NAME%");
            Check("group.manual",P.SpaceFor(capture)=="手册");
            P.LocateWorkspace=true;
            Check("group.deepest",P.SpaceFor(capture)==b&&P.SpaceFor(Path.Combine(path,b+"2","image.png"))=="手册");
            string another=Path.Combine(sub,"more.png");Images.Save(another,source);
            Check("group.ctrlMask",KeepWorkspace(ModifierKeys.Control|ModifierKeys.Shift)&&!KeepWorkspace(ModifierKeys.Shift)&&
                KeepWorkspace(DragDropKeyStates.ControlKey|DragDropKeyStates.LeftMouseButton)&&!KeepWorkspace(DragDropKeyStates.LeftMouseButton));
            int startIndex=Docs.Count;
            OpenPaths(new[]{capture,another},KeepWorkspace(DragDropKeyStates.ControlKey|DragDropKeyStates.LeftMouseButton));
            var temporary=Docs.Skip(startIndex).ToArray();
            Check("group.ctrlBatch",P.Space=="手册"&&temporary.Length==2&&temporary.All(x=>x.Space=="手册"&&!x.Dirty)&&
                temporary.Select(x=>x.Path).SequenceEqual(new[]{capture,another})&&P.LocateWorkspace&&P.SpaceFor(capture)==b);
            foreach(var d in temporary)CloseDoc(d);
            OpenPaths(new[]{capture},KeepWorkspace(ModifierKeys.Control));
            Check("group.ctrlOpen",P.Space=="手册"&&Current?.Space=="手册"&&Current.Path==capture);
            CloseDoc(Current!);
            OpenPaths(new[]{capture});
            Check("group.auto",P.Space==b&&Current?.Space==b&&Folder==sub&&Current.Path==capture);
            var active=Current;var originalCount=Docs.Count;
            P.FollowSpace=false;
            void UseContext(string origin,string title,string? dest=null){
                var items=WorkspaceContext(origin);var m=items.OfType<MenuItem>().Single(x=>Equals(x.Header,title));
                if(!m.IsEnabled)throw new InvalidDataException(title);
                if(dest!=null)DialogProof.RunItem(m.Items.Cast<object>().ToArray(),dest);
                else DialogProof.RunItem(items,title);
            }
            UseContext("手册","复制此处所有标签到",a);
            Check("group.menu.copy",P.Space==b&&Current==active&&Docs.Count==originalCount+2&&Docs.Count(x=>x.Space==a)==2&&Docs.Where(x=>x.Space==a).All(d=>d.Path==null&&d.Editor!=original.Editor));
            var other=P.Spaces.Keys.First(k=>!Docs.Any(d=>d.Space==k));
            UseContext("手册","移动此处所有标签到",other);
            Check("group.menu.move",P.Space==b&&Current==active&&Docs.All(t=>t.Space!="手册")&&Docs.Count(t=>t.Space==other)==2&&Docs.Contains(original)&&original.Space==other);
            Check("group.menu.empty",WorkspaceContext("手册").OfType<MenuItem>().Where(x=>x.Items.Count>0).All(x=>!x.IsEnabled));
            P.Spaces[b]=sub;P.SpaceFolders[b]=path;app.OpenedFolderInTest=null;
            UseContext(b,"打开默认文件夹");
            Check("group.menu.default",app.OpenedFolderInTest==path&&Folder==path);
            UseContext(b,"打开上次使用的文件夹");
            Check("group.menu.last",app.OpenedFolderInTest==sub&&P.Space==b);
            app.OpenedFolderInTest=null;
            Check("group.key.last",ExtraKeys(Key.W,ModifierKeys.Shift)&&app.OpenedFolderInTest==sub);
            P.Spaces[b]=Path.Combine(path,"removed-location");
            Check("group.key.fallback",ExtraKeys(Key.W,ModifierKeys.Shift)&&app.OpenedFolderInTest==path);
            app.OpenedFolderInTest=null;
            P.FollowSpace=true;
            UseContext(a,"移动此处所有标签到","手册");
            Check("group.menu.follow",P.Space=="手册"&&Current?.Space=="手册"&&Docs.All(t=>t.Space!=a));
            Check("group.zoom.keys",Enumerable.Range(1,9).All(i=>ClassicZoom((Key)((int)Key.D0+i))=="zoom."+(i*100))&&ClassicZoom(Key.D0)=="fit");
            CheckTabDrops(path,capture,another,Check);
            Check("group.office.keys",new[]{Key.E,Key.W,Key.P,Key.O}.Select(OfficeCode).SequenceEqual(new[]{"excel","word","powerpoint","onenote"}));
        }finally{app.P=saved;}
    }
    static string ClassicZoom(Key key)=>key switch{
        Key.D0=>"fit",>= Key.D1 and <=Key.D9=>"zoom."+(((int)key-(int)Key.D0)*100),Key.Space or Key.OemQuestion or Key.Divide=>"100",Key.Z=>"zoomarea",_=>""};
    static string OfficeCode(Key key)=>key switch{Key.O=>"onenote",Key.W=>"word",Key.P=>"powerpoint",Key.E=>"excel",_=>""};
    internal bool ExtraKeys(Key key,ModifierKeys mods)
    {
        if(mods==ModifierKeys.None&&key==Key.Tab){Navigate(1);return true;}
        if(mods==ModifierKeys.Shift&&key==Key.Tab){Navigate(-1);return true;}
        if(mods==ModifierKeys.Control&&key==Key.F12){WorkspaceOptions().ShowDialog();return true;}
        if(mods==ModifierKeys.Shift&&key==Key.W){ExploreWorkspace(P.Space,true);return true;}
        if(mods==ModifierKeys.Alt)
        {
            switch(key){
                case Key.Left:Navigate(-1);return true;
                case Key.Right:Navigate(1);return true;
                case Key.Home:Navigate(-2);return true;
                case Key.End:Navigate(2);return true;
                case Key.A:OpenPaths(P.Recent.Where(File.Exists).ToArray());return true;
                case >=Key.D1 and <=Key.D9:
                    var file=P.Recent.Where(File.Exists).ElementAtOrDefault((int)key-(int)Key.D1);
                    if(file!=null)OpenPaths(new[]{file});return true;
            }
            var code=OfficeCode(key);
            if(code!=""&&Current!=null){Send.To(this,code,Current.Editor.SelectionOrAll());return true;}
        }
        if(Current==null)return false;
        if(mods==ModifierKeys.Control&&key==Key.D){Run("move");return true;}
        if(mods==ModifierKeys.Shift&&key==Key.S){SaveArea();return true;}
        if(!P.ClassicKeys||mods!=ModifierKeys.None||key==Key.Space&&Current.Frames?.Animated==true)return false;
        var viewCommand=key==Key.Space&&P.SpaceFits?"fit":ClassicZoom(key);
        if(viewCommand!=""){Run(viewCommand);return true;}
        return false;
    }
}
