using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using static PrismSnap.Kit;

namespace PrismSnap;
internal static class NetworkExport
{
    internal static string? AfterTransfer(ServerProfile site,string folder,string file,byte[] payload,Action<string> copy,Action<string> view)
    {
        string? saved=null;
        if(Path.GetFileName(file)!=file||file.IndexOfAny(Path.GetInvalidFileNameChars())>=0||file is "" or "." or "..")
            throw new ArgumentException("无效的副本文件名。");
        var link=FtpTransfer.Link(site,file);
        if(site.Keep){
            Directory.CreateDirectory(folder);
            string prefix=Path.GetFileNameWithoutExtension(file),suffix=Path.GetExtension(file);
            var temp=Path.Combine(folder,"."+Guid.NewGuid().ToString("N")+".tmp");
            try{
                using(var s=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))s.Write(payload);
                for(int n=0;;n++){
                    string candidate=Path.Combine(folder,n==0?file:prefix+"_"+n+suffix);
                    try{File.Move(temp,candidate,false);saved=candidate;break;}
                    catch(IOException)when((File.Exists(candidate)||Directory.Exists(candidate))&&n<10000){}
                }
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        if(site.CopyUrl)copy(link!.AbsoluteUri);
        if(site.ViewUrl)view(link!.AbsoluteUri);
        return saved;
    }
    internal static Window Create(Window? owner,Preferences prefs,BitmapSource? image)
    {
        var initial=prefs.Server??new();
        var body=Col(T(image==null?"FTP 连接设置":"上传图片",20,Ink,true),T("本次输入的用户名和密码仅用于当前连接。",12,Muted).Space(0,5,0,13)).Space(21,17,21,16);
        var wrapper=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Max(360,SystemParameters.WorkArea.Height-65)};
        var dialog=Dialog(owner,"FTP 与 FTPS",570,wrapper);
        var panel=Col();
        body.Children.Add(panel);
        TextBox Field(string s,int width=378)=>new(){Text=s,Width=width,MinHeight=31};
        CheckBox Flag(string s,bool state)=>new(){Content=s,IsChecked=state,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,4,16,3)};
        void Line(string label,params UIElement[] items){
            var caption=T(label,13,Muted);caption.Width=103;var row=Row(caption);
            foreach(var item in items)row.Children.Add(item);panel.Children.Add(row.Space(0,5,0,5));
        }
        var host=Field(initial.Host,252);var port=Field(initial.Port.ToString(),68);var folder=Field(initial.Folder);
        var user=Field("");var password=new PasswordBox{Width=378,MinHeight=31,Padding=new Thickness(7,4,7,4)};
        var secure=Flag("显式 FTPS",initial.Tls);var passive=Flag("被动模式",initial.Passive);var create=Flag("创建缺失目录",initial.CreateFolders);
        var web=Field(initial.PublicUrl);var copy=Flag("复制网址",initial.CopyUrl);var browser=Flag("打开网页",initial.ViewUrl);var backup=Flag("保存本地副本",initial.Keep);
        Line("服务器",host,T("端口",12,Muted).Space(13,0,9),port);Line("远程文件夹",folder);Line("用户名",user);Line("密码",password);
        Line("连接",secure,passive,create);
        var type="png";var selected=Images.Bytes(image??CodecChecks.Fixture());
        var suffix=T(".png",13,Ink,true);
        var name=Field("截图_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),226);
        void Format(){
            var studio=new ExportStudio(dialog,prefs,image!,type,name.Text,true);
            if(studio.ShowDialog()==true&&studio.Result is {} result){type=result.Type;selected=result.Bytes;suffix.Text="."+type;}
        }
        if(image!=null)Line("图片名称",name,suffix.Space(8,0,8),Btn("格式…",Format));
        Line("网址前缀",web);Line("完成后",copy,browser,backup);
        var progress=new ProgressBar{Height=5,Minimum=0,Maximum=1,Visibility=Visibility.Collapsed};
        var state=T("测试连接只读取目标文件夹。",13,Muted);state.TextWrapping=TextWrapping.Wrap;
        var cancel=Btn("取消",()=>{});var buttons=Row();buttons.HorizontalAlignment=HorizontalAlignment.Right;
        CancellationTokenSource? operation=null;
        ServerProfile Read(){
            var site=new ServerProfile(host.Text.Trim(),int.TryParse(port.Text,out var n)?n:0,folder.Text.Trim(),secure.IsChecked==true,
                passive.IsChecked==true,web.Text.Trim(),copy.IsChecked==true,browser.IsChecked==true,backup.IsChecked==true,create.IsChecked==true);
            FtpTransfer.Parts(site);FtpTransfer.Link(site,"test.png");return site;
        }
        void Remember(ServerProfile site){prefs.Server=site;prefs.Save();}
        async void Go(bool upload)
        {
            if(operation!=null)return;
            try{
                var site=Read();
                var file=upload?MessageDraft.ValidName(name.Text,type):null;
                var address=FtpTransfer.Address(site,int.MaxValue,file);
                if(upload||!site.Tls){
                    var question=(site.Tls?"":"当前为明文 FTP，登录信息及图片会以明文传输。\n")+
                        (upload?"确认发送到以下地址？已有同名文件可能被替换。\n":"确认测试此地址？\n")+address.AbsoluteUri;
                    if(MessageBox.Show(dialog,question,"确认连接",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                }
                operation=new CancellationTokenSource(TimeSpan.FromMinutes(3));
                var cred=new NetworkCredential(user.Text,password.Password);
                panel.IsEnabled=buttons.IsEnabled=false;cancel.Content="中止";
                progress.Value=0;progress.Visibility=Visibility.Visible;state.Text=upload?"正在发送…":"正在检查目标文件夹…";
                await FtpTransfer.Run(site,cred,upload?selected:null,file,operation.Token,new Progress<double>(p=>progress.Value=p));
                if(!dialog.IsVisible)return;
                if(!upload){state.Text="连接成功，目标文件夹可读。";return;}
                state.Text="上传完成";password.Clear();Remember(site);
                try{
                    AfterTransfer(site,prefs.OutputFolder,file!,selected,Images.DeliverText,
                        url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true}));
                    dialog.DialogResult=true;
                }catch(Exception ex){state.Text="上传成功，后续操作未完成。"+ex.GetBaseException().Message;}
            }catch(OperationCanceledException){state.Text="已中止或超时。远程目录可能存在未完整传输的文件。";}
            catch(Exception ex){state.Text=ex.GetBaseException().Message;}
            finally{
                if(operation!=null){operation.Dispose();operation=null;panel.IsEnabled=buttons.IsEnabled=true;cancel.Content="取消";progress.Visibility=Visibility.Collapsed;}
            }
        }
        cancel.Click+=(_,_)=>{if(operation!=null)operation.Cancel();else dialog.Close();};
        buttons.Children.Add(Btn("测试连接",()=>Go(false)));
        buttons.Children.Add(Btn(image==null?"保存设置":"确认上传",()=>{
            if(image!=null){Go(true);return;}
            try{Remember(Read());dialog.DialogResult=true;}catch(Exception ex){state.Text=ex.GetBaseException().Message;}
        },"primary").Space(9));
        var bottom=Row(cancel,buttons.Space(12));bottom.HorizontalAlignment=HorizontalAlignment.Right;
        body.Children.Add(progress.Space(0,8));body.Children.Add(state.Space(0,9));body.Children.Add(bottom.Space(0,13));
        dialog.Closed+=(_,_)=>{operation?.Cancel();password.Clear();};return dialog;
    }
}