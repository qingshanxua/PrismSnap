using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;
using System.Threading.Tasks;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class App
{
    async Task PreferenceRoutes(string root,Action<Window,string,int,int> view)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"preference-routes")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"routes.tsv")){AutoFlush=true};
        void Check(string id,bool success,string note){
            log.WriteLine($"profileui.{id}\t{(success?"PASS":"FAIL")}\t{note}");
            if(!success)throw new InvalidDataException(id+" "+note);
        }
        var old=P;var oldNotice=TestNotice;var oldChooser=ImagePath;var wasHidden=HiddenForEditor;
        if(Desk!=null)throw new InvalidOperationException("需要独立的编辑器会话");
        P=new(){Folder=dir,Cursor=false,Naming="色卡_###",Chime=false,AskBeforeOutput=false,EditFirst=false,AutoSave=false,AdvancedSave=false,RememberFiles=true,AnnounceSave=false,ShowSaveProgress=false};
        ApplyProfile();
        try{
            Modal(()=>Settings(null),w=>{
                var width=w.Field<TextBox>("FixedWidth");var height=w.Field<TextBox>("FixedHeight");
                var seconds=w.Field<TextBox>("WaitSeconds");var cursor=w.Field<CheckBox>("IncludeCursor");
                width.Text="946";height.Text="454";seconds.Text="61";cursor.IsChecked=true;
                try{w.Press("应用");throw new InvalidDataException("未拦截 61 秒");}
                catch(InvalidOperationException ex){Check("range",ex.GetBaseException().Message.Contains("60")&&w.IsVisible&&P.Width==800&&!P.Cursor,"先校验再应用，超出 60 秒时保留先前宽度和光标选项");}
                seconds.Text="2";w.Press("应用");
                Check("apply",w.IsVisible&&P.Cursor&&P.Delay==2&&P.Width==946&&P.Height==454,"应用后窗口保留，四个参数同步更新");
                width.Text="80";seconds.Text="5";cursor.IsChecked=false;w.Press("取消");
            });
            Check("cancel",P.Width==946&&P.Delay==2&&P.Cursor,"应用后修改再取消，仅保留已应用设置");
            Modal(()=>Settings(null),w=>{
                var width=w.Field<TextBox>("FixedWidth");Check("reopen",width.Text=="946"&&w.Field<CheckBox>("IncludeCursor").IsChecked==true,"新窗口复用已应用参数");
                width.Text="1319";w.Field<TextBox>("WaitSeconds").Text="0";
                w.Press("确定");Check("accept",!w.IsVisible&&P.Width==1319&&P.Delay==0,"确定提交并退出设置");
            });
            void Page(Window w,string tab){
                var t=UiTree(w).OfType<TabControl>().First();
                t.SelectedItem=t.Items.OfType<TabItem>().Single(x=>Equals(x.Header,tab));w.UpdateLayout();
            }
            Modal(()=>Settings(null),w=>{
                Page(w,"快捷键");
                var slot=UiTree(w).OfType<TextBox>().First(t=>Equals(t.Tag,"gesture"));
                bool KeyEvent(Key key,bool up=false){
                    var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(slot)!,0,key)
                    {RoutedEvent=up?Keyboard.PreviewKeyUpEvent:Keyboard.PreviewKeyDownEvent};
                    slot.RaiseEvent(e);return e.Handled;
                }
                string initial=slot.Text;
                slot.Text="Ctrl+F7";Check("del",KeyEvent(Key.Delete)&&slot.Text.Length==0,"热键框内按 Del 清空快捷键");
                slot.Text="Ctrl+F7";Check("backspace",KeyEvent(Key.Back)&&slot.Text.Length==0,"Backspace 清空热键");
                slot.Text="Ctrl+F7";KeyEvent(Key.LeftShift);KeyEvent(Key.LeftCtrl);KeyEvent(Key.LeftAlt);
                Check("bare",slot.Text=="Ctrl+F7","单按调整键保留原热键");
                bool received=KeyEvent(Key.Snapshot,true);
                Check("print",received&&slot.Text.Contains("PrintScreen",StringComparison.OrdinalIgnoreCase)&&KeyInterop.VirtualKeyFromKey(ParseShortcut(slot.Text).Key)==0x2c,
                    "按键抬起事件接收 PrintScreen，读回 "+slot.Text+"，已处理 "+received+"，检查 VK_SNAPSHOT");
                foreach(var pair in ClassicCaptureKeys){
                    string encoded=FormatShortcut(ParseShortcut(pair.Value));
                    Check("decode."+pair.Key,encoded.Contains("PrintScreen")&&BindingId(pair.Value)==BindingId(encoded),
                        pair.Key+" 组合显示为 "+encoded+"，复核修饰键和键码");
                }
                slot.Text=initial;
                w.Press("经典 PrtSc 组合");
                Check("classic",UiTree(w).OfType<TextBox>().Count(t=>Equals(t.Tag,"gesture")&&t.Text.Contains("PrintScreen",StringComparison.OrdinalIgnoreCase))>=4,"经典组合预填捕捉按键");
                w.Press("全部清空");
                Check("clear",UiTree(w).OfType<TextBox>().Where(t=>Equals(t.Tag,"gesture")).All(t=>t.Text.Length==0),"一键清空全部热键输入框");
                w.Press("恢复默认");
                Check("default",UiTree(w).OfType<TextBox>().Any(t=>Equals(t.Tag,"gesture")&&t.Text.Length>0),"恢复默认热键");
                w.Press("取消");
            });
            var instrumentDefaults=System.Text.Json.JsonSerializer.Serialize(P.Instruments);
            Modal(()=>Settings(null),w=>{
                Page(w,"屏幕工具");
                var zoom=w.Field<ComboBox>("GlassZoom");var scope=w.Field<ComboBox>("ScopeZoom");
                TextBox Edit(ComboBox cb)=>(TextBox)cb.Template.FindName("PART_EditableTextBox",cb);
                Edit(zoom).Text=2.75.ToString();Edit(scope).Text="0";
                Check("edit",zoom.Text==2.75.ToString()&&scope.Text=="0","可编辑的倍率输入框同步到设置值");
                try{w.Press("应用");throw new InvalidDataException("未验证十字线倍率");}
                catch(InvalidOperationException ex){Check("zero",ex.GetBaseException().Message.Contains("24")&&System.Text.Json.JsonSerializer.Serialize(P.Instruments)==instrumentDefaults,"阻止无效倍率，放大镜与十字线均保留旧值");}
                scope.SelectedIndex=8;
                w.Field<CheckBox>("ScopePointer").IsChecked=true;
                w.Field<ComboBox>("GlassSize").SelectedItem="全屏";
                w.Press("应用");
                Check("typed",P.Instruments.Magnification==2.75&&P.Instruments.ScopeZoom==10&&P.Instruments.ScopeCursor&&P.Instruments.Diameter==0,"输入 2.75 倍并从下拉框选 10 倍，各自正确保存");
                w.Record("scope-settings",view);
                Edit(scope).Text="6";w.Press("取消");
            });
            Modal(()=>Settings(null),w=>{
                Page(w,"屏幕工具");
                Check("optics",w.Field<ComboBox>("GlassZoom").Text==2.75.ToString()&&w.Field<ComboBox>("ScopeZoom").Text=="10"&&w.Field<CheckBox>("ScopePointer").IsChecked==true,
                    "取消保留已应用的倍率和指针，不带入未应用的 6 倍");
                w.Press("取消");
            });
            P.Instruments=System.Text.Json.JsonSerializer.Deserialize<Instruments>(instrumentDefaults)!;ApplyProfile();
            void EditorTab(Window w){
                var tabs=UiTree(w).OfType<TabControl>().First();
                tabs.SelectedItem=tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"编辑器"));
                w.UpdateLayout();
            }
            Modal(()=>Settings(null),w=>{
                EditorTab(w);
                var space=w.Field<CheckBox>("SpaceFits");Check("spaceDefault",space.IsEnabled&&space.IsChecked==false,"默认静态图空格为原始尺寸");space.IsChecked=true;
                var editFirst=w.Field<CheckBox>("EditFirst");
                var panels=UiTree(w).OfType<TabControl>().First();
                panels.SelectedItem=panels.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"保存与输出"));w.UpdateLayout();
                var selected=w.Field<ComboBox>("OutputChoice");var prior=P.Destination;var oldFirst=P.EditFirst;
                editFirst.IsChecked=true;P.EditFirst=true;
                foreach(var pair in Dest){
                    P.Destination=pair.Key;selected.SelectedIndex=Dest.Keys.ToList().IndexOf(pair.Key);
                    bool enabled=pair.Key is "save" or "copy" or "as" or "print" or "email" or "word" or "excel" or "powerpoint" or "onenote" or "ftp" or "external";
                    var item=Extras().OfType<MenuItem>().Single(m=>Equals(m.Header,"先编辑后输出"));
                    Check("first."+pair.Key,editFirst.IsEnabled==enabled&&item.IsEnabled==enabled&&item.IsChecked==enabled&&editFirst.IsChecked==true,
                        pair.Value+" 目标的设置和悬浮菜单同步"+(enabled?"启用":"停用")+"预编辑，保留原选择");
                }
                P.EditFirst=oldFirst;editFirst.IsChecked=oldFirst;P.Destination=prior;selected.SelectedItem=Dest[prior];EditorTab(w);
                var action=w.Field<CheckBox>("OpenExternal");var original=w.Field<CheckBox>("OpenSavedFile");
                Check("externalOff",action.IsChecked==false&&!original.IsEnabled,"默认不开外部程序，原件选项禁用");
                action.IsChecked=true;original.IsChecked=true;w.Press("确定");
                Check("spaceFit",P.SpaceFits,"设置窗口保存静态图空格适合窗口选项");Check("externalOn",P.OpenExternal&&P.OpenSavedFile,"勾选保存后直接打开原件并确认");
            });
            Modal(()=>Settings(null),w=>{
                EditorTab(w);
                var action=w.Field<CheckBox>("OpenExternal");var original=w.Field<CheckBox>("OpenSavedFile");
                Check("externalRemember",action.IsChecked==true&&original.IsEnabled&&original.IsChecked==true,"重开偏好设置时保留打开原件的选项");
                original.IsChecked=false;action.IsChecked=false;w.Press("确定");
            });
            var swatch=Images.Draw(492,270,dc=>dc.DrawRectangle(Brushes.Coral,null,new Rect(19,26,287,131)),Brushes.CornflowerBlue);
            var seen=new List<string>();TestNotice=seen.Add;
            P.ShowSaveProgress=true;P.AnnounceSave=true;
            await OutputTo(swatch,"save");
            var path=P.Recent.First();
            Check("notices",seen.SequenceEqual(new[]{"正在保存文件…","已保存到 "+path})&&File.Exists(path),"开始与结束请求按序送至通知接口，落盘路径匹配");
            P.ShowSaveProgress=false;P.AnnounceSave=false;seen.Clear();
            await OutputTo(swatch,"save");
            Check("silent",seen.Count==0&&P.Recent.First()!=path,"关闭两处提醒后仍保存第二个文件");
            foreach(bool before in new[]{true,false}){
                P.ShowSaveProgress=before;P.AnnounceSave=!before;seen.Clear();
                await OutputTo(swatch,"save");
                Check(before?"before":"after",seen.Count==1&&seen[0]==(before?"正在保存文件…":"已保存到 "+P.Recent.First()),"分别启用保存前和完成后提醒，不重复请求");
            }
            int prompts=0;
            ImagePath=dialog=>{prompts++;return false;};
            int recent=P.Recent.Count;
            await OutputTo(swatch,"as");
            Check("fallback",prompts==1&&P.Recent.Count==recent&&Desk?.Current is {} recovered&&Same(recovered.Editor.Render(),swatch),"取消另存后截图保留在编辑器，最近文件无新增");
            var file=Path.Combine(dir,"explicit.png");
            ImagePath=d=>{prompts++;d.FileName=file;return true;};
            await OutputTo(swatch,"as");
            Check("as",prompts==2&&P.Recent[0]==file&&Same(Images.Load(file),swatch)&&Desk!.Docs.Count==1,"第二次另存独立选择目标，回读 PNG，无冗余标签");
            Desk!.Close();
            var advanced=Path.Combine(dir,"compare.webp");
            P.AdvancedSave=true;
            await ModalAsync(()=>OutputTo(swatch,"as").GetAwaiter().GetResult(),async w=>{
                var preview=(ExportStudio)w;
                await preview.Inspect("webp");
                preview.ChoosePath=d=>false;w.Press("保存文件…");
                Check("retry",preview.Saved==null&&w.IsVisible&&P.Recent[0]==file,"取消路径时保留高级对比预览，可再次保存");
                preview.ChoosePath=d=>{d.FileName=advanced;return true;};
                w.Press("保存文件…");
            });
            Check("advanced",P.Recent[0]==advanced&&Images.Load(advanced).PixelWidth==492&&Desk==null,"高级对比窗口保存 WebP 并更新访问记录");
            P.AltPeek=true;
            var viewer=new ExportStudio(null,P,swatch,"png","preview.png");
            try{
                viewer.Opacity=.83;
                var source=PresentationSource.FromVisual(DockBar)!;
                void KeyEvent(Key key,bool down)=>viewer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent});
                KeyEvent(Key.LeftAlt,true);KeyEvent(Key.LeftAlt,true);KeyEvent(Key.A,false);
                Check("peek",viewer.Opacity==.09,"按住 Alt，重复按键和松开其他键不打断透视");
                KeyEvent(Key.LeftAlt,false);
                Check("restore",viewer.Opacity==.83,"松开 Alt 恢复原透明度");
                P.AltPeek=false;KeyEvent(Key.RightAlt,true);Check("off",viewer.Opacity==.83,"关闭选项后右 Alt 无透视");
                P.AltPeek=true;KeyEvent(Key.RightAlt,true);Check("right",viewer.Opacity==.09,"右 Alt 和左 Alt 均可触发");
                KeyEvent(Key.RightAlt,false);
            }finally{viewer.Close();}
        }finally{
            Desk?.Close();HiddenForEditor=wasHidden;
            TestNotice=oldNotice;ImagePath=oldChooser;P=old;ApplyProfile();DockBar.Build();
        }
    }
}
