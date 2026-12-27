using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class Palette
{
    internal void ColorProof(string root,Action<Window,string,int,int> view)
    {
        using var log=new System.IO.StreamWriter(System.IO.Path.Combine(root,"appearance.tsv")){AutoFlush=true};
        void Check(string key,bool passed,string detail){
            log.WriteLine($"appearance.{key}\t{(passed?"PASS":"FAIL")}\t{detail}");
            if(!passed)throw new InvalidOperationException(detail);
        }
        var old=P;var choose=SelectColor;var previous=IsVisible;
        if(!App.Testing)throw new InvalidOperationException();
        try{
            app.P=new(){Folder=root,AutoFold=false,Compact=false};
            Build();Show();UpdateLayout();
            void Pick(string name){SkinMenu().Items.Cast<object>().ToArray().RunItem(name);UpdateLayout();}
            int k=0;
            foreach(var (name,color) in Surfaces){
                Pick(name);
                var card=this.Field<Border>("CaptureCard");
                Check("surface"+k++,P.Theme==name&&P.BarColor==color&&((SolidColorBrush)card.Background).Color==SurfaceColor(color),"切换到 "+name+" 并读回悬浮栏背景 "+color);
                if(name=="石墨黑")view(this,"toolbar-graphite",0,0);
            }
            SelectColor=_=>null;Pick("自选颜色…");
            Check("cancel",P.Theme=="石墨黑"&&P.BarColor=="#182B37","取消选色时保留之前的深色配色");
            SelectColor=_=>"#6B4339";Pick("自选颜色…");
            Check("custom",P.Theme=="自选颜色"&&((SolidColorBrush)this.Field<Border>("CaptureCard").Background).Color==Color.FromRgb(107,67,57),"通过菜单自选深棕，更新背景和文字");
            double minimumText=100,minimumIcon=100;
            foreach(int r in Enumerable.Range(0,9))foreach(int g in Enumerable.Range(0,9))foreach(int b in Enumerable.Range(0,9)){
                string bg=$"#{r*255/8:X2}{g*255/8:X2}{b*255/8:X2}";
                var theme=new BarInk(bg);
                double l=Lightness(SurfaceColor(bg));
                foreach(string text in new[]{theme.Label,theme.Auxiliary,theme.Accent})
                    minimumText=Math.Min(minimumText,Ratio(l,Lightness(SurfaceColor(text))));
                foreach(string t in new[]{"rec","ocr","pin"})
                    minimumIcon=Math.Min(minimumIcon,Ratio(l,Lightness(SurfaceColor(theme.Icon(t)))));
            }
            Check("contrast",minimumText>=4.5&&minimumIcon>=3.2,$"729 种底色计算对比度，标签最低 {minimumText:F2}，图标最低 {minimumIcon:F2}");
            Pick("默认");
            P.Actions=App.Captures.Skip(1).Concat(new[]{"ocr","pin","rec","interval","open","new","paste","scan","stitch","pdf","lastfolder","video"}).Concat(App.Tools).ToArray();
            Build();UpdateLayout();
            view(this,"toolbar-expanded",0,0);
            var rows=this.Field<StackPanel>("CaptureActions");
            var icons=App.UiTree(rows).OfType<Button>().Where(x=>x.Name.StartsWith("Capture_")).ToArray();
            var paths=icons.Select(b=>App.UiTree(b).OfType<System.Windows.Shapes.Path>().First().Data.ToString()).Distinct().ToList();
            Check("icons",icons.Length==P.Actions.Length+2&&paths.Count==icons.Length&&rows.Children.Count>=2,$"全部扩展命令 {icons.Length} 个，矢量图标 {paths.Count} 种，分为 {rows.Children.Count} 行");
            Check("width",ActualWidth<=Area.Width+1&&icons.All(b=>b.ActualWidth>=50&&b.ActualHeight>=48),"完整工具栏按钮尺寸和屏幕宽度检查");
            P.Compact=true;P.BarScale=180;Pick("石墨黑");Build();UpdateLayout();
            view(this,"toolbar-dense",0,0);
            Check("compact",this.Field<StackPanel>("CaptureActions").Children.Count>=2&&ActualWidth<=Area.Width+1,"紧凑布局启用全部工具并设为 180%，按工作区分行");
            Modal(()=>app.Settings(null),w=>{
                var tabs=App.UiTree(w).OfType<TabControl>().First();
                tabs.SelectedItem=tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"捕捉细节"));
                w.UpdateLayout();
                var theme=w.Field<ComboBox>("BarTheme");var box=w.Field<TextBox>("BarColor");
                Check("pref",Equals(theme.SelectedItem,"石墨黑")&&box.Text=="#182B37","偏好设置与悬浮栏菜单的配色保持一致");
                theme.SelectedIndex=1;
                Check("sync",box.Text=="#ECF5FF","选用海盐蓝后显示对应颜色值");
                box.Text="#214B51";Check("typed",Equals(theme.SelectedItem,"自选颜色"),"手工更改颜色时自动切换为自选颜色");
                w.Press("确定");
            });
            Check("applied",P.Theme=="自选颜色"&&P.BarColor=="#214B51","确定后保存正确的色值和预设名");
        }finally{if(!previous)Hide();SelectColor=choose;app.P=old;app.ApplyProfile();Build();UpdateLayout();}
    }
}