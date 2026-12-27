using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.ObjectModel;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    static FrameworkElement ChooseColorField(TextBox input)
    {
        var chip=Box(T(""),"White",6,0);chip.Width=32;chip.Height=27;
        void Show(){try{chip.Background=B(input.Text);}catch{chip.Background=Brushes.Transparent;}}
        Show();input.TextChanged+=(_,_)=>Show();
        var choose=Btn("选色…",()=>{
            using var cd=new System.Windows.Forms.ColorDialog { FullOpen=true };
            try{var c=(Color)ColorConverter.ConvertFromString(input.Text);cd.Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B);}catch{}
            if(cd.ShowDialog()==System.Windows.Forms.DialogResult.OK)input.Text=$"#{cd.Color.R:X2}{cd.Color.G:X2}{cd.Color.B:X2}";
        });
        return Row(input,chip.Space(9),choose.Space(4));
    }
    Func<Action?> MoreOptions(Action<string,UIElement> add,TextBox naming,Dictionary<string,Action> resets,ComboBox destination)
    {
        var resetDelay=Toggle("每次捕捉后清空延迟",P.ResetDelay);var countVisible=Toggle("显示倒计时",P.CountdownVisible);
        var zoomLoupe=Toggle("框选时显示放大镜",P.ZoomLoupe);var one=Toggle("细参考线",P.ThinLines);
        var chime=Toggle("捕捉声音",P.Chime);var active=Toggle("全屏仅截鼠标所在屏幕",P.ActiveScreen);
        var dpi=Field(P.Dpi);var natural=Toggle("跟随显示器 DPI",P.NaturalDpi);
        var step=Field(P.ScrollDelay);var barScale=Field(P.BarScale);
        var schemes=Palette.Surfaces.Select(item=>item.name).Append("自选颜色").ToArray();
        var theme=Choice(schemes,Math.Max(0,Array.IndexOf(schemes,P.Theme)));theme.Name="BarTheme";
        var bar=Field(P.BarColor);var close=Choice(new[]{"隐藏到托盘","退出程序"},P.BarAction=="quit"?1:0);
        var drag=Choice(new[]{"打开到编辑器","全屏浏览","贴到屏幕"},P.DropAction);
        var palette=Choice(new[]{"原色","2","4","8","16","32","64","128","256"},Array.IndexOf(new[]{0,2,4,8,16,32,64,128,256},P.OutputColors));
        bar.Name="BarColor";
        theme.SelectionChanged+=(_,_)=>{if(theme.SelectedIndex>=0&&theme.SelectedIndex<Palette.Surfaces.Length)bar.Text=Palette.Surfaces[theme.SelectedIndex].color;};
        bar.TextChanged+=(_,_)=>{
            if(theme.SelectedIndex>=0&&theme.SelectedIndex<Palette.Surfaces.Length&&
                !bar.Text.Equals(Palette.Surfaces[theme.SelectedIndex].color,StringComparison.OrdinalIgnoreCase))
                theme.SelectedIndex=schemes.Length-1;
        };
        add("捕捉细节",Col(T("捕捉与显示",15,Ink,true),Row(resetDelay,countVisible),Row(zoomLoupe,one,chime),active,
            Setting("图像分辨率",dpi,natural.Space(12)),Setting("滚动等待",step,T("毫秒    范围 25 至 5000",12,Muted).Space(10)),
            T("悬浮栏外观",15,Ink,true).Space(0,16,0,5),Setting("缩放比例",barScale,T("%    范围 70 至 200",12,Muted).Space(10)),
            Setting("颜色方案",theme),Setting("面板颜色",ChooseColorField(bar)),Setting("关闭时",close),Setting("拖入文件",drag)));
        var serial=Field(P.Serial);var reset=Flag("按天重置编号",P.ResetDaily);var folder=Flag("按日期分目录",P.DayFolder);
        var patterns=new ObservableCollection<string>(P.Templates);
        var list=new ListBox{ItemsSource=patterns,Height=132,Padding=new Thickness(8),BorderBrush=B(Line)};
        void Move(int delta){int ix=list.SelectedIndex;if(ix<0||ix+delta<0||ix+delta>=patterns.Count)return;patterns.Move(ix,ix+delta);list.SelectedIndex=ix+delta;}
        void Use(){if(list.SelectedItem is string val)naming.Text=val;}
        list.MouseDoubleClick+=(_,_)=>Use();
        var current=Field(P.Naming);current.Width=370;
        bool editing=false;
        void Connect(TextBox a,TextBox b){a.TextChanged+=(_,_)=>{if(editing)return;editing=true;b.Text=a.Text;editing=false;};}
        Connect(current,naming);Connect(naming,current);
        var sample=T("",13,Teal,true);
        void Render(){try{sample.Text=FilePattern.RenderFor(current.Text,DateTime.Now,int.TryParse(serial.Text,out int k)?k:1,1920,1080,P.Space);}catch(Exception ex){sample.Text=ex.Message;}}
        current.TextChanged+=(_,_)=>Render();serial.TextChanged+=(_,_)=>Render();Render();
        add("文件名",Col(T("文件名与连续编号",15,Ink,true),Setting("当前模板",current),Setting("预览",sample),
            T("$Y $M $D 年月日    $H $N $S 时分秒    $Z 毫秒    # 编号    @ 随机字符",12,Muted).Space(0,4,0,4),
            T("%WORKSPACE% 工作区    %COMPUTERNAME% 计算机    %USERNAME% 用户",12,Muted).Space(0,0,0,8),
            Setting("开始编号",serial,Btn("重置",()=>serial.Text="1").Space(6),reset.Space(10),folder.Space(10)),
            T("常用模板",14,Ink,true).Space(0,16,0,6),list,
            Row(Btn("使用",Use),Btn("添加当前",()=>{if(!string.IsNullOrWhiteSpace(current.Text)&&!patterns.Contains(current.Text))patterns.Add(current.Text);}),
                Btn("替换",()=>{if(list.SelectedIndex>=0&&!string.IsNullOrWhiteSpace(current.Text))patterns[list.SelectedIndex]=current.Text;}),
                Btn("移除",()=>{if(list.SelectedIndex>=0)patterns.RemoveAt(list.SelectedIndex);}),Btn("上移",()=>Move(-1)),Btn("下移",()=>Move(1)))));
        var caption=Field(P.CaptionText);caption.Width=338;
        var cp=Choice(Positions,P.CaptionPosition);var cs=Field(P.CaptionSize);var cc=Field(P.CaptionColor);var cshadow=Flag("阴影",P.CaptionShadow);
        var dateFormat=new ComboBox{ItemsSource=DateStyles,Text=P.StampTemplate,IsEditable=true,Width=251};
        var tp=Choice(Positions,P.StampPosition);var ts=Field(P.StampSize);var tc=Field(P.StampColor);var tshadow=Flag("阴影",P.StampShadow);
        var band=P.Heading with{};var trim=P.Trim with{};
        var titleOptions=Btn("图外标题…",()=>{});var edgeOptions=Btn("边缘与水印…",()=>{});
        titleOptions.Click+=(_,_)=>DecorPanel(Window.GetWindow(titleOptions),DecorSample(),true,band,trim,(h,_,_)=>band=h,true).ShowDialog();
        edgeOptions.Click+=(_,_)=>DecorPanel(Window.GetWindow(edgeOptions),DecorSample(),false,band,trim,(_,e,_)=>trim=e,true).ShowDialog();
        add("自动标注",Col(T("组合效果",15,Ink,true),Row(titleOptions,edgeOptions.Space(8)),T("图内文字",15,Ink,true).Space(0,12),Setting("标题内容",caption),Setting("位置",cp),Setting("字号",cs,cshadow.Space(14)),Setting("颜色",ChooseColorField(cc)),
            T("时间戳",15,Ink,true).Space(0,12,0,5),T("在「保存与输出」中启用日期和时间。",12,Muted),Setting("格式",dateFormat),Setting("位置",tp),Setting("字号",ts,tshadow.Space(14)),Setting("颜色",ChooseColorField(tc))));
        var ask=Toggle("输出前显示预览",P.AskBeforeOutput);var open=Toggle("保存后打开目录",P.OpenSavedFolder);
        var first=Toggle("先编辑，再点完成输出到指定目标",P.EditFirst);var announce=Toggle("保存后通知",P.AnnounceSave);
        first.Name="EditFirst";destination.Name="OutputChoice";
        void SetFirst()=>first.IsEnabled=destination.SelectedIndex>=0&&CanEditFirst(Dest.Keys.ElementAt(destination.SelectedIndex));
        destination.SelectionChanged+=(_,_)=>SetFirst();SetFirst();
        var gray=Toggle("文件使用灰度",P.GrayOutput);var external=Toggle("保存后打开外部编辑器",P.OpenExternal);
        var savedFile=Toggle("直接打开已保存文件，允许外部编辑器修改它",P.OpenSavedFile);
        savedFile.Name="OpenSavedFile";external.Name="OpenExternal";
        void EnableSavedFile()=>savedFile.IsEnabled=external.IsChecked==true;
        external.Checked+=(_,_)=>EnableSavedFile();external.Unchecked+=(_,_)=>EnableSavedFile();EnableSavedFile();
        var use=Toggle("显示工作区栏",P.UseSpaces);var follow=Toggle("移动后切换工作区",P.FollowSpace);
        var showPath=Toggle("标题显示完整路径",P.FullTitle);var dbl=Toggle("双击关闭标签",P.DoubleClose);
        var overwrite=Toggle("覆盖前确认",P.ConfirmOverwrite);var remember=Toggle("记住近期文件",P.RememberFiles);
        var check=Toggle("透明棋盘格",P.GridBackground);var dim=Toggle("暗化选区外部",P.DimOutside);var wheel=Toggle("滚轮缩放",P.WheelZoom);
        var activeColor=Field(P.ActiveColor);var canvas=Field(P.PageBackground);
        var ids=new[]{"move","selectrect","crop","arrow","pen","rect","ellipse","text","step","mosaic","blur","highlight","callout"};
        var tool=Choice(new[]{"选择 / 移动","矩形选区","裁剪","箭头","画笔","矩形","椭圆","文字","步骤","马赛克","模糊","高亮","对话框"},Array.IndexOf(ids,P.FirstTool));
        var drawStart=Choice(Artboard.DrawingStarts.Select(d=>d.Label).ToArray(),Math.Max(0,Array.FindIndex(Artboard.DrawingStarts,d=>d.Key==P.DrawingTool)));
        var shortcuts=Toggle("使用经典单键 D / T / G / O / B / E / X",P.ClassicKeys);
        var spaceFits=Toggle("静态图按空格适合窗口",P.SpaceFits);spaceFits.Name="SpaceFits";
        void SyncSpace()=>spaceFits.IsEnabled=shortcuts.IsChecked==true;
        shortcuts.Checked+=(_,_)=>SyncSpace();shortcuts.Unchecked+=(_,_)=>SyncSpace();SyncSpace();
        var instant=Toggle("截图进入编辑器时打开绘图窗口",P.DrawImmediately);
        var captions=Toggle("显示按钮名称",P.Captions);var locked=Toggle("锁定工具栏位置",P.LockTools);
        var escape=Choice(new[]{"取消选区或工具","关闭编辑器","关闭当前标签","最小化"},P.EscapeAction);
        var after=Choice(new[]{"保留标签","关闭当前标签","关闭编辑器","最小化"},P.AfterSave);
        var place=Choice(new[]{"标签下方","标签上方","编辑器底部"},P.ToolLocation);
        locked.Click+=(_,_)=>place.IsEnabled=!IsOn(locked);place.IsEnabled=!IsOn(locked);
        add("编辑器",Col(T("编辑器与工作区",15,Ink,true),Row(use,follow),Row(showPath,dbl),Row(overwrite,remember),Row(check,dim,wheel),Setting("编辑器工具",tool),Setting("绘图默认工具",drawStart),shortcuts,spaceFits,instant,Row(captions,locked),Setting("工具栏",place),Setting("按 Esc 时",escape),Setting("保存后",after),
            Setting("活动标签",ChooseColorField(activeColor)),Setting("工作台背景",ChooseColorField(canvas)),
            T("输出流程",15,Ink,true).Space(0,14,0,4),first,Row(ask,open),Row(announce,external),savedFile.Space(18),Setting("输出颜色",palette,gray.Space(12))));
        var d=new Preferences();
        resets["捕捉细节"]=()=>{
            resetDelay.IsChecked=d.ResetDelay;countVisible.IsChecked=d.CountdownVisible;zoomLoupe.IsChecked=d.ZoomLoupe;one.IsChecked=d.ThinLines;
            chime.IsChecked=d.Chime;active.IsChecked=d.ActiveScreen;dpi.Text=d.Dpi.ToString();natural.IsChecked=d.NaturalDpi;
            step.Text=d.ScrollDelay.ToString();barScale.Text=d.BarScale.ToString();theme.SelectedIndex=0;bar.Text=d.BarColor;
            close.SelectedIndex=0;drag.SelectedIndex=d.DropAction;
        };
        resets["文件名"]=()=>{
            current.Text=d.Naming;serial.Text=d.Serial.ToString();reset.IsChecked=d.ResetDaily;folder.IsChecked=d.DayFolder;
            patterns.Clear();foreach(var template in d.Templates)patterns.Add(template);Render();
        };
        resets["自动标注"]=()=>{
            caption.Text=d.CaptionText;cp.SelectedIndex=d.CaptionPosition;cs.Text=d.CaptionSize.ToString();cc.Text=d.CaptionColor;cshadow.IsChecked=d.CaptionShadow;
            dateFormat.Text=d.StampTemplate;tp.SelectedIndex=d.StampPosition;ts.Text=d.StampSize.ToString();tc.Text=d.StampColor;tshadow.IsChecked=d.StampShadow;
            band=d.Heading with{};trim=d.Trim with{};
        };
        resets["编辑器"]=()=>{
            use.IsChecked=d.UseSpaces;follow.IsChecked=d.FollowSpace;showPath.IsChecked=d.FullTitle;dbl.IsChecked=d.DoubleClose;
            overwrite.IsChecked=d.ConfirmOverwrite;remember.IsChecked=d.RememberFiles;check.IsChecked=d.GridBackground;dim.IsChecked=d.DimOutside;wheel.IsChecked=d.WheelZoom;
            tool.SelectedIndex=Array.IndexOf(ids,d.FirstTool);drawStart.SelectedIndex=Array.FindIndex(Artboard.DrawingStarts,v=>v.Key==d.DrawingTool);shortcuts.IsChecked=d.ClassicKeys;spaceFits.IsChecked=d.SpaceFits;instant.IsChecked=d.DrawImmediately;captions.IsChecked=d.Captions;
            locked.IsChecked=d.LockTools;place.IsEnabled=!d.LockTools;place.SelectedIndex=d.ToolLocation;escape.SelectedIndex=d.EscapeAction;after.SelectedIndex=d.AfterSave;
            activeColor.Text=d.ActiveColor;canvas.Text=d.PageBackground;first.IsChecked=d.EditFirst;ask.IsChecked=d.AskBeforeOutput;open.IsChecked=d.OpenSavedFolder;
            announce.IsChecked=d.AnnounceSave;external.IsChecked=d.OpenExternal;savedFile.IsChecked=d.OpenSavedFile;palette.SelectedIndex=0;gray.IsChecked=d.GrayOutput;
        };
        return ()=>{
            if(!Range(step,25,5000,out int s)||!Range(dpi,20,2400,out int resolution)||!Range(barScale,70,200,out int scale)||!Range(serial,1,999999999,out int seq)||
                !Range(cs,6,360,out int titleSize)||!Range(ts,6,360,out int dateSize))return null;
            try{
                foreach(var field in new[]{activeColor,canvas,cc,tc,bar})_=B(field.Text);
                _=DateTime.Now.ToString(dateFormat.Text);
                _=FilePattern.Render(current.Text,DateTime.Now,seq);
            }catch(Exception ex){Warn("请检查颜色、日期格式或文件名。\n"+ex.GetBaseException().Message);return null;}
            return ()=>{
            P.ResetDelay=IsOn(resetDelay);P.CountdownVisible=IsOn(countVisible);P.ZoomLoupe=IsOn(zoomLoupe);P.ThinLines=IsOn(one);P.Chime=IsOn(chime);P.ActiveScreen=IsOn(active);
            P.ScrollDelay=s;P.Dpi=resolution;P.NaturalDpi=IsOn(natural);P.BarScale=scale;P.Theme=schemes[Math.Clamp(theme.SelectedIndex,0,schemes.Length-1)];P.BarColor=bar.Text;P.BarAction=close.SelectedIndex==1?"quit":"tray";P.DropAction=drag.SelectedIndex;
            P.Serial=seq;P.ResetDaily=IsOn(reset);P.DayFolder=IsOn(folder);P.Templates=patterns.ToList();
            P.Heading=band;P.Trim=trim;P.CaptionText=caption.Text;P.CaptionSize=titleSize;P.CaptionColor=cc.Text;P.CaptionPosition=cp.SelectedIndex;P.CaptionShadow=IsOn(cshadow);
            P.StampTemplate=dateFormat.Text;P.StampSize=dateSize;P.StampColor=tc.Text;P.StampPosition=tp.SelectedIndex;P.StampShadow=IsOn(tshadow);
            P.EscapeAction=escape.SelectedIndex;P.AfterSave=after.SelectedIndex;P.Captions=IsOn(captions);P.LockTools=IsOn(locked);P.ToolLocation=place.SelectedIndex;P.ClassicKeys=IsOn(shortcuts);P.SpaceFits=IsOn(spaceFits);P.DrawImmediately=IsOn(instant);
            P.UseSpaces=IsOn(use);P.FollowSpace=IsOn(follow);P.FullTitle=IsOn(showPath);P.DoubleClose=IsOn(dbl);P.ConfirmOverwrite=IsOn(overwrite);P.RememberFiles=IsOn(remember);
            if(!P.RememberFiles){P.Recent.Clear();P.LastDirectory="";}
            P.GridBackground=IsOn(check);P.DimOutside=IsOn(dim);P.WheelZoom=IsOn(wheel);P.FirstTool=ids[tool.SelectedIndex];P.DrawingTool=Artboard.DrawingStarts[drawStart.SelectedIndex].Key;
            P.ActiveColor=activeColor.Text;P.PageBackground=canvas.Text;P.AskBeforeOutput=IsOn(ask);P.OpenSavedFolder=IsOn(open);P.EditFirst=IsOn(first);P.AnnounceSave=IsOn(announce);
            P.OpenExternal=IsOn(external);P.OpenSavedFile=IsOn(savedFile);P.GrayOutput=IsOn(gray);P.OutputColors=palette.SelectedIndex==0?0:1<<palette.SelectedIndex;
            };
        };
    }
}
