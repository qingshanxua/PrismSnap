using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class PageStudio
{
    internal bool HasInputs(int mode,int count)=>output.SelectedIndex==mode&&pages.Count==count;
}

internal sealed partial class App
{
    internal void DesktopKeys(string root)
    {
        if(!Testing)throw new InvalidOperationException();
        var folder=Directory.CreateDirectory(Path.Combine(root,"editor-keys")).FullName;
        using var log=new StreamWriter(Path.Combine(folder,"workspace.tsv")){AutoFlush=true};
        void Check(string id,bool success,string text){
            log.WriteLine($"input.{id}\t{(success?"PASS":"FAIL")}\t{text}");
            if(!success)throw new InvalidDataException(id+" "+text);
        }
        var old=P;var previous=Desk;var clip=Images.LocalClipboard;var send=Send.Custom;var origin=OpenedFolderInTest;
        Images.LocalClipboard=new DataObject();
        P=new(){Folder=folder,ConfirmOverwrite=false,ConfirmClose=false,AdvancedSave=false,AutoProject=false,ClassicKeys=true,
            EscapeAction=1,UseSpaces=true,FollowSpace=true,WorkspaceCount=10,RememberFiles=true,Format="png",Naming="批次_####"};
        var editor=new Desk(this){Opacity=0,ShowInTaskbar=false,ShowActivated=false,Width=1100,Height=720};
        const ModifierKeys ctrl=ModifierKeys.Control,alt=ModifierKeys.Alt,shift=ModifierKeys.Shift,none=ModifierKeys.None;
        bool Keyed(Key key,ModifierKeys m=none)=>editor.DispatchShortcut(key,m,editor);
        try{
            editor.Show();editor.UpdateLayout();
            var places=P.Spaces.Keys.ToArray();P.Spaces[places[0]]=folder;
            for(int n=0;n<10;n++){
                int i=(n+1)%10;
                Check("space"+i,Keyed(Key.D0+i,ctrl)&&P.Space==places[n]&&editor.Current==null,$"Ctrl+{i} 进入第 {n+1} 个工作区");
            }
            Check("rotate",Keyed(Key.Tab,ctrl)&&P.Space==places[0]&&Keyed(Key.Tab,ctrl|shift)&&P.Space==places[9]
                &&Keyed(Key.Right,ctrl)&&P.Space==places[0]&&Keyed(Key.Left,ctrl)&&P.Space==places[9]&&Keyed(Key.Tab,ctrl)&&P.Space==places[0],
                "Ctrl+Tab、Ctrl+Shift+Tab 与 Ctrl+左右方向键均可跨越首尾工作区");
            var card=Images.Draw(352,210,d=>{
                d.DrawRectangle(Brushes.MidnightBlue,null,new Rect(11,22,158,109));
                d.DrawEllipse(Brushes.Orange,null,new Point(115,88),42,42);
            },Brushes.White);
            editor.Add(card);var src=editor.Current!;
            Check("copy3",Keyed(Key.D3,ctrl|shift)&&editor.Current!=src&&src.Space==places[0]&&editor.Current?.Space==places[2]
                &&editor.Docs.Count==2&&Same(editor.Current.Editor.Render(),card),"Ctrl+Shift+3 复制到第 3 区，原件和副本同时存在");
            var duplicate=editor.Current!;
            Check("move0",Keyed(Key.NumPad0,shift)&&P.Space==places[9]&&duplicate==editor.Current&&duplicate.Space==places[9]&&editor.Docs.Count==2,
                "Shift 加小键盘 0 把副本移动到第 10 区，没有增加副本数量");
            P.FollowSpace=false;
            Check("stay",Keyed(Key.D2,shift)&&P.Space==places[9]&&duplicate.Space==places[1]&&editor.Current==null&&Keyed(Key.D1,ctrl)&&editor.Current==src,
                "取消跟随，移动后留在原工作区，返回第 1 区仍是原稿");
            OpenedFolderInTest=null;
            Check("folder",Keyed(Key.W,shift)&&OpenedFolderInTest==folder,"Shift+W 使用当前工作区的上次目录，拦截在系统启动前");
            void Open(string id,Key key,ModifierKeys modifiers,string title,Func<Window,bool>? inspect=null){
                Modal(()=>Keyed(key,modifiers),w=>Check("dialog."+id,w.IsVisible&&w.Owner==editor&&w.Title.StartsWith(title)&&(inspect?.Invoke(w)??true),
                    id+" 进入实际的"+title+"窗口，检查完毕后关闭"));
            }
            Open("CtrlF12",Key.F12,ctrl,"工作区选项");
            Artboard.VerifyDrawingKeys(editor,card,P,Check);
            var first=Path.Combine(folder,"画面.png");
            var area=Path.Combine(folder,"片段.png");
            var copy=Path.Combine(folder,"副本.png");
            int visits=0;editor.TestSaveTarget=dlg=>{visits++;return false;};
            Check("cancel",Keyed(Key.S,ctrl)&&src.Dirty&&src.Path==null&&visits==1&&!File.Exists(first),"Ctrl+S 取消保存，保留未命名标签及更改");
            editor.TestSaveTarget=dlg=>{dlg.FileName=first;return true;};
            Check("save",Keyed(Key.S,ctrl)&&!src.Dirty&&src.Path==first&&Same(Images.Load(first),card),"Ctrl+S 第一次保存，回读文件与画布一致");
            src.Editor.SetProofArea(new Rect(30,40,96,72));
            var region=src.Editor.SelectionOrAll();
            editor.TestSaveTarget=dlg=>{if(dlg.Title!="保存选区")return false;dlg.FileName=area;return true;};
            Check("selection",Keyed(Key.S,shift)&&src.Path==first&&Same(Images.Load(area),region)&&region.PixelWidth==96&&region.PixelHeight==72
                &&Same(Images.Load(first),card),"Shift+S 另存 96 × 72 选区，不改变标签路径与原图");
            int slot=0;
            foreach(var (key,kind) in new[]{(Key.W,"word"),(Key.E,"excel"),(Key.P,"powerpoint"),(Key.O,"onenote")}){
                string id="";BitmapSource? received=null;
                Send.Custom=(w,k,b)=>{slot++;if(w==editor){id=k;received=b;}return true;};
                int before=slot;
                Check("send."+kind,Keyed(key,alt)&&id==kind&&received!=null&&Same(region,received)&&slot==before+1,
                    $"Alt+{key} 把选区交给 {kind} 路径，测试拦截在 Office 调用之前");
            }
            Send.Custom=send;
            Open("CtrlM",Key.M,ctrl,"创建邮件草稿",w=>Same((BitmapSource)w.Field<Image>("AttachmentPreview").Source,region));
            Open("CtrlP",Key.P,ctrl,"打印预览");
            Check("cut",Keyed(Key.X,ctrl)&&Images.Paste() is {} cut&&Same(cut,region)&&!Same(src.Editor.Render(),card)
                &&Keyed(Key.Z,ctrl)&&Same(src.Editor.Render(),card),"Ctrl+X 剪切指定区域并保留剪贴板，撤销后原图全部像素一致");
            Check("paste",Keyed(Key.V,ctrl)&&editor.Docs.Count==3&&Same(editor.Current!.Editor.Render(),region),"Ctrl+V 将剪切结果粘贴为独立标签");
            var pasted=editor.Current!;
            Check("wheel",!editor.SwitchByWheel(120,none)&&!editor.SwitchByWheel(0,alt)&&editor.SwitchByWheel(120,alt)&&editor.Current==src
                &&editor.SwitchByWheel(-120,alt)&&editor.Current==pasted,"Alt 加滚轮切换前后标签，普通滚轮和零增量不切换");
            editor.TestSaveTarget=dlg=>{dlg.FileName=copy;return true;};
            Check("as",Keyed(Key.S,alt)&&pasted.Path==copy&&!pasted.Dirty&&Same(Images.Load(copy),region),"Alt+S 另存当前标签，像素匹配");
            src.Editor.Run("invert");var changed=src.Editor.Render();
            editor.Add(Images.Draw(220,90,_=>{},Brushes.Teal));var next=editor.Current!;
            int requested=0;
            editor.TestSaveMany=n=>{requested=n;return false;};
            Check("stopAll",Keyed(Key.S,ctrl|shift)&&requested==2&&src.Dirty&&next.Dirty&&next.Path==null
                &&Same(Images.Load(first),card)&&duplicate.Dirty,"Ctrl+Shift+S 仅提示当前工作区的两张改动，取消后没有落盘");
            editor.TestSaveMany=n=>n==2;
            Check("saveAll",Keyed(Key.S,ctrl|shift)&&!src.Dirty&&!next.Dirty&&next.Path!=null&&Same(Images.Load(next.Path),next.Editor.Render())
                &&Same(Images.Load(first),changed)&&!Same(changed,card)&&Same(Images.Load(copy),region)&&duplicate.Dirty&&duplicate.Path==null,
                "Ctrl+Shift+S 保存当前区的修改与新标签，另一工作区的未命名副本保持未保存");
            Open("CtrlG",Key.G,ctrl,"批量处理",w=>w is PageStudio p&&p.HasInputs(2,3));
            Open("CtrlH",Key.H,ctrl,"批量处理",w=>w is PageStudio p&&p.HasInputs(0,3));
            Open("CtrlR",Key.R,ctrl,"调整图像尺寸");
            Open("D",Key.D,none,"绘图",w=>w is DrawingSession);
            Open("E",Key.E,none,"外部编辑器");
            Open("G",Key.G,none,"边缘与图片水印");
            Open("T",Key.T,none,"图外标题");
            int beforeOpen=editor.Docs.Count;
            editor.TestOpenImages=picker=>null;
            Check("cancelOpen",Keyed(Key.O,ctrl)&&editor.Docs.Count==beforeOpen&&editor.Current==next,"Ctrl+O 取消选择，当前标签和数量不变");
            editor.TestOpenImages=picker=>picker.Multiselect?new[]{area,first}:Array.Empty<string>();
            Check("open",Keyed(Key.O,ctrl)&&editor.Docs.Count==beforeOpen+2&&editor.Docs[^2].Path==area&&editor.Current?.Path==first
                &&Same(editor.Docs[^2].Editor.Render(),region)&&Same(editor.Current.Editor.Render(),changed),"Ctrl+O 一次选取两幅图片，按顺序打开新标签并回读全部像素");
            Artboard.PointerProof(folder,Check);
            Pinned.VerifyPinInput(card,folder,Check);
            editor.CheckRightTransfer(Check);
            Check("close",Keyed(Key.Escape)&&!editor.IsVisible,"没有活动选区时按 Esc 关闭编辑器");
        }finally{
            Send.Custom=send;
            if(editor.IsVisible)editor.Close();
            P=old;Desk=previous;Images.LocalClipboard=clip;OpenedFolderInTest=origin;
        }
    }
}
