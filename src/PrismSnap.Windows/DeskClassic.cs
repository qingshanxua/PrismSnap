using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Desk
{
    MenuItem GroupMenu(string title,params MenuItem[] entries)
    {
        var menu=new MenuItem{Header=title};foreach(var m in entries)menu.Items.Add(m);return menu;
    }
    MenuItem SelectionMenu()=>GroupMenu("选区与形状",Cmd("平移与滚动","pan"),Cmd("矩形选区","selectrect"),Cmd("椭圆选区","selectoval"),Cmd("圆角矩形选区","selectround"),Cmd("自由手绘","lasso"),Cmd("逐点多边形","selectpoly"),
        Cmd("精确位置与大小…","numbers"),Cmd("全部选择","select","Ctrl+A"),Cmd("反向选择","inverse","Ctrl+Shift+I"),Cmd("取消选择","move","Ctrl+D"),Cmd("使用画笔色填充","eraseink"),Item("单独保存选区…",SaveArea));
    MenuItem StripMenu()=>GroupMenu("插入或移除长条",Cmd("移除水平长条…","removerow"),Cmd("移除垂直长条…","removecol"),Cmd("插入水平长条…","insertrow"),Cmd("插入垂直长条…","insertcol"));
    MenuItem ZoomMenu()=>GroupMenu("缩放与视图",new[]{Cmd("适合窗口","fit","0"),Cmd("适合宽度","fitwidth"),Cmd("放大选区","zoomarea"),Cmd("实际像素","100","1"),Cmd("放大","+","+"),Cmd("缩小","-","−")}
        .Concat(new[]{25,50,75,125,150,200,300,400,500,600,700,800,900}.Select(n=>Cmd(n+"%","zoom."+n))).ToArray());
    void SaveArea()
    {
        if(Current==null)return;
        if(!Current.Editor.HasArea){Warn("请先在图中框选要保存的范围。");return;}
        var dialog=new SaveFileDialog{Filter=ImageCodec.Filter,Title="保存选区",FileName=Path.GetFileNameWithoutExtension(Current.Title)+"_选区",InitialDirectory=Folder,AddExtension=true};
        if(ChooseDocumentTarget(dialog)){SaveAreaTo(dialog.FileName);}
    }
    internal void SaveAreaTo(string path)
    {
        if(Current?.Editor.HasArea!=true)throw new InvalidOperationException("请先在图中框选要保存的范围。");
        ImageCodec.Save(path,Current.Editor.SelectionOrAll(),P);
        app.Remember(path);
    }
    void LocateFile()
    {
        if(Current?.Path is {} path&&File.Exists(path))
        {
            app.RevealFile(path);
        }
        else if(Directory.Exists(Folder))app.Explore(Folder);
        else app.OpenFolder();
    }
    void CloneTab(Document? doc)
    {
        if(doc==null)return;
        var clone=doc.Editor.Duplicate();
        AddBoard(clone,null);
        Current!.Title=Path.GetFileNameWithoutExtension(doc.Title)+" · 副本";Redraw();
    }
    internal void SelectWorkspace(int index)
    {
        while(P.Spaces.Count<=index)
        {
            int k=P.Spaces.Count+1;while(P.Spaces.ContainsKey("工作区 "+k))k++;
            P.Spaces.Add("工作区 "+k,"");
        }
        Shift(P.Spaces.Keys.ElementAt(index));
    }
    void RenameWorkspace()
    {
        var n=Input(this,"重命名工作区","新的工作区名称",P.Space)?.Trim();
        if(string.IsNullOrEmpty(n)||n==P.Space)return;
        if(P.Spaces.ContainsKey(n)){Warn("工作区名称已存在。");return;}
        foreach(var d in Group.ToArray())d.Space=n;
        if(P.SpaceFolders.Remove(P.Space,out var folder))P.SpaceFolders[n]=folder;
        P.Spaces=P.Spaces.ToDictionary(p=>p.Key==P.Space?n:p.Key,p=>p.Value);P.Space=n;P.Save();Redraw();
    }
    void WorkspaceFolder()
    {
        var dialog=new OpenFolderDialog{Title="选择此工作区的文件夹",InitialDirectory=Folder};
        if(dialog.ShowDialog(this)==true){P.SpaceFolders[P.Space]=dialog.FolderName;P.Save();Redraw();}
    }
    internal MenuItem SpaceMenu(string label,bool all,bool copy,Document? selected=null)
    {
        var menu=new MenuItem {Header=label,IsEnabled=Current!=null};
        foreach(string name in P.Spaces.Keys)
        {
            var item=Item(name,()=>Transfer(name,all,copy,selected));item.IsEnabled=copy||name!=P.Space;menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("新的工作区…",()=>{
            string? name=Input(this,"新的工作区","名称","工作区 "+(P.Spaces.Count+1))?.Trim();if(string.IsNullOrEmpty(name))return;
            P.Spaces.TryAdd(name,"");Transfer(name,all,copy,selected);
        }));
        return menu;
    }
    internal void Transfer(string name,bool all,bool copy,Document? selected=null)
    {
        var d=selected??Current;if(d==null)return;
        var list=all?Group.ToArray():new[]{d};
        P.Spaces.TryAdd(name,"");Document? target=null;
        foreach(var item in list)
        {
            if(!copy){item.Space=name;target=item;continue;}
            target=CopyDocument(item,name);Docs.Add(target);
        }
        if(P.FollowSpace)Pick(target);else Pick(Group.Contains(Current!)?Current:Group.LastOrDefault());P.Save();
    }
    void CycleSpaces(int count)
    {
        if(!P.UseSpaces){Navigate(count);return;}
        var spaces=P.VisibleSpaces.ToList();Shift(spaces[(spaces.IndexOf(P.Space)+count+spaces.Count)%spaces.Count]);
    }
    internal void RefreshSpaces()
    {
        workStrip.Children.Clear();workStrip.Visibility=P.UseSpaces?Visibility.Visible:Visibility.Collapsed;
        if(!P.UseSpaces)return;
        int i=0;
        foreach(string key in P.VisibleSpaces)
        {
            int index=++i;bool active=P.Space==key;int count=Docs.Count(d=>d.Space==key);
            var text=T(key+(count>0?"  ·  "+count:""),12,active?Teal:Muted,active);text.TextTrimming=TextTrimming.CharacterEllipsis;text.MaxWidth=115;UiLanguage.SpaceLabel(text);
            var item=Btn(text,()=>Shift(key),"flat",index<=10?$"Ctrl+{index%10} 切换，Shift+{index%10} 移入，Ctrl 拖放复制":key);
            item.MinHeight=26;item.Height=26;item.Padding=new Thickness(11,2,11,2);item.Margin=new Thickness(1,0,2,3);
            item.Background=active?B("#DDF3ED"):Brushes.Transparent;item.AllowDrop=true;
            BindTabTarget(item,key);
            item.MouseRightButtonUp+=(_,e)=>{e.Handled=true;Popup(item,WorkspaceContext(key));};
            WorkspaceGesture(item,key);workStrip.Children.Add(item);
            if(active)item.Loaded+=(_,_)=>item.BringIntoView();
        }
        SpaceBadges();
    }
    internal void Navigate(int delta)
    {
        var items=Group.ToArray();if(items.Length==0||Current==null)return;
        var i=Array.IndexOf(items,Current);
        Pick(items[delta switch{-2=>0,2=>items.Length-1,_=>(i+items.Length+delta)%items.Length}]);
    }
    void CloseSide(Document? d,bool left)
    {
        if(d==null)return;
        int i=Docs.IndexOf(d);
        CloseWhere(x=>x.Space==d.Space&&(left?Docs.IndexOf(x)<i:Docs.IndexOf(x)>i));
    }
    internal void Reorder(Document from,Document to)
    {
        if(from==to||from.Space!=to.Space)return;int i=Docs.IndexOf(to);
        if(i<0||!Docs.Remove(from))return;
        Docs.Insert(i,from);Pick(from);
    }
    void ConfigureTab(Border tab,Document doc)
    {
        bool dragged=false;
        tab.MouseRightButtonUp+=(_,e)=>{
            if(dragged){dragged=false;e.Handled=true;return;}
            e.Handled=true;
            Popup(tab,Item("复制到新标签",()=>CloneTab(doc)),SpaceMenu("移动到工作区",false,false,doc),SpaceMenu("复制到工作区",false,true,doc),"",
                Item("关闭左侧标签",()=>CloseSide(doc,true)),Item("关闭右侧标签",()=>CloseSide(doc,false)),Item("关闭其他标签",()=>CloseWhere(x=>x!=doc&&x.Space==doc.Space)),Item("关闭标签",()=>CloseDoc(doc)));
        };
        Point? initial=null;
        tab.AllowDrop=true;
        tab.PreviewMouseLeftButtonDown+=(_,e)=>initial=e.GetPosition(this);
        tab.PreviewMouseRightButtonDown+=(_,e)=>{dragged=false;if(P.RightDrag)initial=e.GetPosition(this);};
        tab.PreviewMouseLeftButtonUp+=(_,_)=>initial=null;
        tab.PreviewMouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed&&(!P.RightDrag||e.RightButton!=MouseButtonState.Pressed)){initial=null;return;}
            if(initial is not {} p||(e.GetPosition(this)-p).Length<SystemParameters.MinimumHorizontalDragDistance)return;
            dragged=e.RightButton==MouseButtonState.Pressed;initial=null;TabDrag(tab,new(doc.Space,doc));
        };
        BindTabTarget(tab,doc.Space,doc);
    }
    void FullPreview(Action<Window,Action<int>,Action<double>,Action,Image,Border>? inspect=null)
    {
        var items=Group.ToArray();if(Current==null||items.Length==0)return;
        int i=Array.IndexOf(items,Current);double zoom=0;
        var page=new Image {Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        RenderOptions.SetBitmapScalingMode(page,BitmapScalingMode.HighQuality);
        var scroll=new ScrollViewer {Content=page,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var info=T("",13,"White",true);
        var root=new Grid {Background=B("#0B1019")};root.Children.Add(scroll);
        var win=new Window {Owner=IsVisible?this:null,WindowStyle=WindowStyle.None,WindowState=WindowState.Maximized,Background=Brushes.Black,Content=root,Title="全屏预览"};
        var meta=new Border{Background=Brushes.White,MaxWidth=424,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(16),Visibility=Visibility.Collapsed,CornerRadius=new CornerRadius(10)};root.Children.Add(meta);
        void Details(){meta.Visibility=meta.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;if(meta.Visibility==Visibility.Visible)meta.Child=Facts(items[i]);}
        var controls=Box(Row(Btn("‹  上一张",()=>Step(-1)),info.Space(14,0,14),Btn("下一张  ›",()=>Step(1)),Btn("1 : 1",()=>Scale(1)),Btn("适应",()=>Scale(0)),Btn("属性  I",Details),Btn("退出",win.Close)), "#D9223040",10,7,false);
        foreach(var b in ((StackPanel)controls.Child).Children.OfType<Button>())b.Foreground=Brushes.White;
        controls.VerticalAlignment=VerticalAlignment.Bottom;controls.HorizontalAlignment=HorizontalAlignment.Center;controls.Margin=new Thickness(16);
        root.Children.Add(controls);
        double Dpi()=>VisualTreeHelper.GetDpi(page).DpiScaleX;
        double CurrentRatio()=>page.Source is BitmapSource b?page.Width*Dpi()/b.PixelWidth:1;
        void Scale(double n){
            zoom=n==0?0:Math.Clamp(n,.025,16);
            if(page.Source is not BitmapSource b)return;
            double factor=zoom>0?zoom/Dpi():Math.Min(Math.Max(1,root.ActualWidth-1)/b.PixelWidth,Math.Max(1,root.ActualHeight-1)/b.PixelHeight);
            page.Width=b.PixelWidth*factor;page.Height=b.PixelHeight*factor;
            info.Text=$"{i+1} / {items.Length}     {items[i].Title}     {factor*Dpi():P0}";
            info.MaxWidth=Math.Max(100,root.ActualWidth*.38);
        }
        void Step(int delta){i=(i+items.Length+delta)%items.Length;page.Source=items[i].Editor.Render();if(meta.Visibility==Visibility.Visible)meta.Child=Facts(items[i]);Scale(0);}
        root.SizeChanged+=(_,_)=>Scale(zoom);win.Loaded+=(_,_)=>Step(0);
        win.DpiChanged+=(_,_)=>win.Dispatcher.BeginInvoke(()=>Scale(zoom));
        void Shift(Point origin,Vector change,double pinch)=>DisplayGestures.Shift(scroll,page,origin,change,pinch,r=>Scale(CurrentRatio()*r));
        void Swipe(Vector movement,int count){
            int delta=DisplayGestures.Swipe(movement,count,zoom==0);
            if(delta!=0)Step(delta);
        }
        void Tap()=>controls.Visibility=controls.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        _=new ContactNavigation(scroll,page,()=>true,()=>zoom!=0,CurrentRatio,Scale,Tap,Swipe);
        if(App.Testing)root.Tag=(new Action<Vector,int>(Swipe),new Action(Tap),controls);
        win.PreviewKeyDown+=(_,e)=>{
            e.Handled=true;
            switch(e.Key){
                case Key.Escape:case Key.Enter:case Key.F11:win.Close();break;
                case Key.Left:case Key.PageUp:Step(-1);break;
                case Key.Right:case Key.Space:case Key.PageDown:Step(1);break;
                case Key.Home:i=0;Step(0);break;
                case Key.End:i=items.Length-1;Step(0);break;
                case Key.D1:Scale(1);break;case Key.D0:Scale(0);break;
                case Key.I:Details();break;
                case Key.H:controls.Visibility=controls.IsVisible?Visibility.Hidden:Visibility.Visible;break;
                case Key.C:Images.Copy(items[i].Editor.Render());break;
                case Key.Add:case Key.OemPlus:Scale(CurrentRatio()*1.2);break;
                case Key.Subtract:case Key.OemMinus:Scale(CurrentRatio()/1.2);break;
                default:e.Handled=false;break;
            }
        };
        scroll.PreviewMouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){
                Shift(e.GetPosition(scroll),new Vector(),e.Delta>0?1.2:1/1.2);e.Handled=true;
            }else if(zoom==0){Step(e.Delta>0?-1:1);e.Handled=true;}
        };
        Point? drag=null;double sx=0,sy=0;
        page.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==2){Scale(zoom==0?1:0);return;}drag=e.GetPosition(root);sx=scroll.HorizontalOffset;sy=scroll.VerticalOffset;page.CaptureMouse();};
        page.MouseMove+=(_,e)=>{if(drag is not {} p)return;var v=e.GetPosition(root)-p;scroll.ScrollToHorizontalOffset(sx-v.X);scroll.ScrollToVerticalOffset(sy-v.Y);};
        page.MouseLeftButtonUp+=(_,_)=>{drag=null;page.ReleaseMouseCapture();};
        win.MouseRightButtonDown+=(_,_)=>win.Close();
        if(inspect!=null&&App.Testing){
            win.WindowState=WindowState.Normal;win.Width=1000;win.Height=620;
            root.Measure(new Size(1000,620));root.Arrange(new Rect(0,0,1000,620));root.UpdateLayout();
            Step(0);inspect(win,Step,Scale,Details,page,meta);win.Close();
        }else{
            if(App.Testing){win.WindowState=WindowState.Normal;win.Width=1000;win.Height=620;win.ShowActivated=false;win.ShowInTaskbar=false;win.Opacity=0;}
            win.ShowDialog();
        }
        Pick(items[i]);
    }
}
