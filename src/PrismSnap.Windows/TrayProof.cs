using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace PrismSnap;
internal sealed partial class App
{
    // Invoke the same menu instance and dispatcher as the real notification icon.
    // Only the actual screenshot / OS action beyond Start() is intercepted here.
    async Task TrayProof(List<string> seen,Action<string,bool,string> check)
    {
        if(!Testing||ObserveStart==null||series!=null||busy)throw new InvalidOperationException();
        var saved=P;
        try{
            P=new(){Folder=saved.Folder,AutoFold=false,Language="zh-CN"};
            using var shell=TrayMenu();
            Forms.ToolStripMenuItem Get(string key,Forms.ToolStripItemCollection? from=null)=>
                (Forms.ToolStripMenuItem)(from??shell.Items)[key]!;
            Task Drain()=>Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle).Task;
            async Task Fire(string id,Forms.ToolStripItemCollection? from=null){
                seen.Clear();Get(id,from).PerformClick();await Drain();
            }
            check("tray.default",!Get("cmd.desktop-all").Available&&!Get("series-pause").Enabled&&!Get("series-stop").Enabled,
                "无正在运行的计划时暂停与停止项不可点击，全屏默认捕捉全部显示器");
            P.ActiveScreen=true;P.Keys["rect"]="Ctrl+Alt+F23";RefreshTray(shell);
            check("tray.mode",Get("cmd.desktop-all").Available&&Get("cmd.full").Text==CaptureTitle("full")&&
                Get("cmd.rect").ShortcutKeyDisplayString=="Ctrl+Alt+F23","托盘显示本次全屏例外、当前范围和生效的按键");
            foreach(string command in Captures.Concat(new[]{"ocr","pin","rec","video","editor","desktop-all","reload-plan"}).Concat(Tools)){
                await Fire("cmd."+command,Tools.Contains(command)?Get("tools").DropDownItems:null);
                check("tray.command."+command,seen.SequenceEqual(new[]{command}),"单击托盘菜单，只到达一次命令 "+command);
            }
            var outItems=Get("out").DropDownItems;
            foreach(var (id,name) in Dest){
                await Fire("dest."+id,outItems);
                RefreshTray(shell);
                check("tray.dest."+id,P.Destination==id&&Get("out").Text!.Contains(name)&&seen.Count==0&&Get("dest."+id,outItems).Checked&&
                    outItems.OfType<Forms.ToolStripMenuItem>().Count(a=>a.Checked)==1,"更改托盘输出为"+name+"，唯一选中且此时尚未启动捕捉");
            }
            P.Language="en";RefreshTray(shell);
            check("tray.english",Get("cmd.rect").Text!=Names["rect"]&&Get("out").Text!.Contains("External",StringComparison.OrdinalIgnoreCase),"刷新托盘命令与输出标签");
            P.Language="zh-CN";
            DockBar.Hide();await Fire("show");
            check("tray.reveal",DockBar.IsVisible&&!DockBar.IsRetracted,"从托盘菜单唤回已经隐藏的悬浮栏");
            using var job=series=new CancellationTokenSource();RefreshTray(shell);
            await Fire("series-pause");RefreshTray(shell);
            check("tray.pause",paused&&Get("series-pause").Text=="继续自动截图"&&Get("series-pause").Checked,"运行中的计划被暂停，状态改为继续");
            await Fire("series-pause");RefreshTray(shell);
            check("tray.resume",!paused&&Get("series-pause").Text=="暂停自动截图"&&!Get("series-pause").Checked,"托盘继续计划并更新文字");
            await Fire("series-stop");RefreshTray(shell);
            check("tray.stop",job.IsCancellationRequested&&!Get("series-pause").Enabled&&!Get("series-stop").Enabled,"停止发送取消信号并立即禁用两个控制项");
        }finally{
            P=saved;paused=false;series=null;DockBar.Build();seen.Clear();
        }
    }
}
