using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace PrismSnap;
internal sealed partial class App
{
    internal string CaptureTitle(string command)=>command switch{
        "full" when P.ActiveScreen=>"全屏（仅当前屏幕）",
        "desktop-all"=>"全部屏幕（仅本次）",
        _=>Names[command]
    };

    void UseDestination(string key)
    {
        if(!Dest.ContainsKey(key))return;
        P.Destination=key;P.Save();DockBar.Build();
    }

    // Keep the native notification area menu usable even when the palette is
    // hidden. Refresh on opening so the hints reflect the effective hotkeys.
    Forms.ContextMenuStrip TrayMenu()
    {
        var menu=new Forms.ContextMenuStrip{ShowCheckMargin=true,ShowImageMargin=false};
        Forms.ToolStripMenuItem Item(Forms.ToolStripItemCollection group,string id,string title,Action? action=null){
            var line=new Forms.ToolStripMenuItem(P.Caption(title)){Name=id,Tag=title};
            if(action!=null)line.Click+=(_,_)=>Dispatcher.BeginInvoke(action);
            group.Add(line);return line;
        }
        var list=menu.Items;
        Item(list,"show","显示悬浮栏",DockBar.Reveal);
        var targets=Item(list,"out","输出到");
        foreach(var (code,name) in Dest)Item(targets.DropDownItems,"dest."+code,name,()=>UseDestination(code));
        list.Add(new Forms.ToolStripSeparator());
        foreach(string cmd in Captures.Append("desktop-all"))
            Item(list,"cmd."+cmd,CaptureTitle(cmd),()=>Start(cmd));
        list.Add(new Forms.ToolStripSeparator());
        foreach(string cmd in new[]{"ocr","pin","rec","video","editor"})Item(list,"cmd."+cmd,Names[cmd],()=>Start(cmd));
        var tools=Item(list,"tools","屏幕工具");
        foreach(string key in Tools)Item(tools.DropDownItems,"cmd."+key,Names[key],()=>Start(key));
        Item(list,"restore","恢复所有贴图",Pinned.RestorePins);
        list.Add(new Forms.ToolStripSeparator());
        Item(list,"cmd.reload-plan","重新设置自动截图…",()=>Start("reload-plan"));
        Item(list,"series-pause","暂停 / 恢复自动截图",()=>{if(series!=null&&!changingPlan)paused=!paused;});
        Item(list,"series-stop","停止连续截图",()=>series?.Cancel());
        list.Add(new Forms.ToolStripSeparator());
        Item(list,"settings","设置",()=>Settings(null));Item(list,"quit","退出棱镜截图",Quit);
        menu.Opening+=(_,_)=>RefreshTray(menu);
        RefreshTray(menu);
        return menu;
    }
    void RefreshTray(Forms.ContextMenuStrip menu)
    {
        var list=menu.Items;
        void Hint(Forms.ToolStripMenuItem line,string cmd){
            string gesture=KeyOf(cmd);
            line.ShortcutKeyDisplayString=Failed.Contains(gesture)?"":gesture;
        }
        void Local(Forms.ToolStripItemCollection items){
            foreach(var item in items.OfType<Forms.ToolStripMenuItem>()){
                if(item.Name is not {} id)continue;
                if(item.Tag is string key)item.Text=P.Caption(key);
                if(id.StartsWith("dest.",StringComparison.Ordinal)){
                    item.Checked=P.Destination==id[5..];item.Enabled=!busy;
                }else if(id.StartsWith("cmd.",StringComparison.Ordinal)){
                    string code=id[4..];Hint(item,code);
                    if(code is "full" or "desktop-all")item.Text=P.Caption(CaptureTitle(code));
                    if(code=="desktop-all")item.Available=P.ActiveScreen;
                    item.Enabled=!busy||Tools.Contains(code);
                    if(code=="reload-plan")item.Enabled=!changingPlan&&!busy;
                }else if(id is "series-pause" or "series-stop"){
                    Hint(item,id);
                    item.Enabled=series is {IsCancellationRequested:false}&&!changingPlan;
                    if(id=="series-pause"){
                        item.Checked=item.Enabled&&paused;
                        if(item.Enabled)item.Text=P.Caption(paused?"继续自动截图":"暂停自动截图");
                    }
                }
                if(item.HasDropDownItems)Local(item.DropDownItems);
            }
        }
        Local(list);
        if(list["out"] is {} output&&Dest.TryGetValue(P.Destination,out string? selected))
            output.Text=P.Caption("输出到")+"   ·   "+P.Caption(selected);
    }
}
