using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Threading.Tasks;
using static PrismSnap.Kit;
using RGB=System.Drawing.Color;
namespace PrismSnap;
internal sealed partial class Preferences
{
    public Instruments Instruments{get;set;}=new();
}
internal sealed partial class App
{
    Func<Action?> InstrumentOptions(Action<string,UIElement> add,Dictionary<string,Action> resets)
    {
        var i=P.Instruments;
        var sizes=Instruments.GlassSizes;
        var scopes=Instruments.ScopeSizes;
        static void SetFactor(ComboBox box,double value){
            var text=value.ToString("0.###");
            box.SelectedIndex=box.Items.IndexOf(text);
            box.Text=text;
        }
        ComboBox ZoomBox(double value,params double[] options){
            var box=Choice(options.Select(k=>k.ToString("0.###")).ToArray(),0);
            box.IsEditable=true;box.IsTextSearchEnabled=false;box.MinWidth=86;box.Width=86;
            SetFactor(box,value);return box;
        }
        static bool Factor(ComboBox box,out double v){
            return (double.TryParse(box.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out v)
                || double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v))
                &&double.IsFinite(v)&&v>=1.5&&v<=24;
        }
        var lines=new[]{"不显示","水平线","垂直线","十字线"};
        var size=Choice(sizes.Select(x=>x==0?"全屏":x+" px").ToArray(),Array.IndexOf(sizes,i.Diameter));
        var zoom=ZoomBox(i.Magnification,1.5,2,2.5,3,4,6,8,10,12,16,20,24);
        var shape=Choice(new[]{"矩形","圆角矩形","圆形","横跨屏幕"},i.Shape);
        var cross=Choice(lines,i.Cross);
        var fine=Toggle("细线（1 像素）",i.ThinGuide);
        var scopeSize=Choice(scopes.Select(x=>x+" px").ToArray(),Array.IndexOf(scopes,i.ScopeSize));
        var scopeZoom=ZoomBox(i.ScopeZoom,2,3,4,5,6,7,8,9,10);
        var scopeLines=Choice(lines,i.ScopeLines);
        var scopeFine=Toggle("细线（1 像素）",i.ScopeThin);
        var scopeLens=Toggle("显示放大区域",i.ScopeLens);
        var scopePointer=Toggle("显示指针",i.ScopeCursor);
        var scopeSmooth=Toggle("平滑",i.ScopeSmooth);
        foreach(var (c,id) in new (Control,string)[]{
            (size,"GlassSize"),(zoom,"GlassZoom"),(shape,"GlassShape"),(cross,"GlassLines"),(fine,"GlassThin"),
            (scopeSize,"ScopeSize"),(scopeZoom,"ScopeZoom"),(scopeLines,"ScopeLines"),(scopeFine,"ScopeThin"),
            (scopeLens,"ScopeLens"),(scopePointer,"ScopePointer"),(scopeSmooth,"ScopeSmooth")})c.Name=id;
        var border=Toggle("边框",i.Border);var half=Toggle("半高",i.HalfHeight);var smooth=Toggle("平滑",i.Smooth);
        var invert=Toggle("底片",i.Negative);var cursor=Toggle("显示指针",i.ShowCursor);
        var help=Toggle("显示操作提示",i.ShowHints);var lens=Toggle("测量时显示放大镜",i.LensOnMeasure);
        var focus=Choice(new[]{"圆形聚焦","矩形聚焦","阅读模式"},i.FocusStyle);
        var shade=Field(i.FocusShade);var opacity=Field(i.RulerOpacity);var ppi=Field(i.RulerPpi,85);
        var unit=Choice(new[]{"像素","厘米","英寸"},i.RulerUnit);var copy=Toggle("复制测量结果",i.CopyMeasure);
        var line=Field(i.LineColor);
        var pause=Toggle("再次按工具热键时暂停或继续",i.PauseOnRepeat);
        var choose=Toggle("启动后点选放大起点",i.ChooseLens);var nudge=Toggle("方向键移动一像素",i.LensArrowNudge);
        void EnableSize(){shape.IsEnabled=half.IsEnabled=size.SelectedIndex!=sizes.Length-1;}
        size.SelectionChanged+=(_,_)=>EnableSize();EnableSize();
        void EnableScope(){scopeZoom.IsEnabled=scopeSize.IsEnabled=scopePointer.IsEnabled=scopeSmooth.IsEnabled=IsOn(scopeLens);}
        scopeLens.Checked+=(_,_)=>EnableScope();scopeLens.Unchecked+=(_,_)=>EnableScope();EnableScope();
        add("屏幕工具",Col(T("放大镜",15,Ink,true),Setting("放大倍率",zoom,T("倍").Space(7,0,16),size),Setting("镜片外形",shape,half.Space(14)),
            Setting("参考线",cross,fine.Space(14)),Row(border,smooth,invert,cursor),Row(choose,nudge),
            T("十字线",15,Ink,true).Space(0,11,0,5),Setting("放大倍率",scopeZoom,T("倍").Space(7,0,16),scopeSize,scopeLens.Space(14)),
            Setting("参考线",scopeLines,scopeFine.Space(14)),Row(scopePointer,scopeSmooth),
            T("通用",15,Ink,true).Space(0,11,0,5),Setting("线条颜色",ChooseColorField(line)),Row(help,lens),pause,
            T("聚焦与阅读",15,Ink,true).Space(0,11,0,5),Setting("聚焦方式",focus),Setting("外围暗度",shade,T("%    30 至 100",12,Muted).Space(10)),
            T("标尺与测量",15,Ink,true).Space(0,11,0,5),Setting("单位",unit,copy.Space(14)),Setting("屏幕 PPI",ppi,T("0 表示跟随系统  ·  D 输入对角线",12,Muted).Space(8)),
            Setting("标尺不透明度",opacity,T("%    40 至 100",12,Muted).Space(10))));
        var output=Choice(new[]{"显示取色窗口","复制十六进制","复制 RGB","复制十进制","复制 HSL"},i.CopyColor);
        var order=Choice(new[]{"RGB","BGR"},i.Bgr?1:0);
        var lower=Toggle("使用小写十六进制",i.Lower);
        var dec=Field(i.DecimalPrefix,95);var decEnd=Field(i.DecimalSuffix,95);
        var hex=Field(i.HexPrefix,95);var hexEnd=Field(i.HexSuffix,95);
        var rgb=Field(i.RgbPrefix,95);var rgbEnd=Field(i.RgbSuffix,95);
        var preview=T("",14,Teal,true);
        var pane=Col(T("取色器",15,Ink,true),Setting("取色后",output),Setting("通道顺序",order),lower,
            T("自定义格式",15,Ink,true).Space(0,15,0,8),T("在每个数值前后添加自定义文字，留空即仅输出数值。",12,Muted).Space(0,0,0,10),
            Setting("十六进制",hex,T("  4080FF  ",13,Muted),hexEnd),Setting("RGB",rgb,T(" 64,128,255 ",13,Muted),rgbEnd),Setting("十进制",dec,T("  4227327  ",13,Muted),decEnd),preview.Space(0,14));
        Instruments ReadColor(Instruments value){
            value.CopyColor=output.SelectedIndex;value.Bgr=order.SelectedIndex==1;value.Lower=IsOn(lower);
            value.HexPrefix=hex.Text;value.HexSuffix=hexEnd.Text;value.DecimalPrefix=dec.Text;value.DecimalSuffix=decEnd.Text;
            value.RgbPrefix=rgb.Text;value.RgbSuffix=rgbEnd.Text;return value;
        }
        void Demo(){var formats=ReadColor(new());preview.Text=string.Join("    ·    ",Enumerable.Range(1,3).Select(j=>formats.FormatColor(RGB.FromArgb(64,128,255),j)));}
        foreach(var input in new[]{hex,hexEnd,rgb,rgbEnd,dec,decEnd})input.TextChanged+=(_,_)=>Demo();
        lower.Click+=(_,_)=>Demo();order.SelectionChanged+=(_,_)=>Demo();Demo();
        add("取色",pane);
        var d=new Instruments();
        resets["屏幕工具"]=()=>{
            size.SelectedIndex=Array.IndexOf(sizes,d.Diameter);SetFactor(zoom,d.Magnification);shape.SelectedIndex=d.Shape;cross.SelectedIndex=d.Cross;
            fine.IsChecked=d.ThinGuide;scopeLens.IsChecked=d.ScopeLens;scopeSize.SelectedIndex=Array.IndexOf(scopes,d.ScopeSize);
            SetFactor(scopeZoom,d.ScopeZoom);scopeLines.SelectedIndex=d.ScopeLines;scopeFine.IsChecked=d.ScopeThin;
            scopePointer.IsChecked=d.ScopeCursor;scopeSmooth.IsChecked=d.ScopeSmooth;EnableScope();EnableSize();
            border.IsChecked=d.Border;half.IsChecked=d.HalfHeight;smooth.IsChecked=d.Smooth;invert.IsChecked=d.Negative;cursor.IsChecked=d.ShowCursor;
            help.IsChecked=d.ShowHints;lens.IsChecked=d.LensOnMeasure;focus.SelectedIndex=d.FocusStyle;shade.Text=d.FocusShade.ToString();opacity.Text=d.RulerOpacity.ToString();
            ppi.Text=d.RulerPpi.ToString();unit.SelectedIndex=d.RulerUnit;copy.IsChecked=d.CopyMeasure;line.Text=d.LineColor;
            pause.IsChecked=d.PauseOnRepeat;choose.IsChecked=d.ChooseLens;nudge.IsChecked=d.LensArrowNudge;
        };
        resets["取色"]=()=>{
            output.SelectedIndex=d.CopyColor;order.SelectedIndex=d.Bgr?1:0;lower.IsChecked=d.Lower;dec.Text=d.DecimalPrefix;decEnd.Text=d.DecimalSuffix;
            hex.Text=d.HexPrefix;hexEnd.Text=d.HexSuffix;rgb.Text=d.RgbPrefix;rgbEnd.Text=d.RgbSuffix;Demo();
        };
        return ()=>{
            if(!Factor(zoom,out double z)||!Factor(scopeZoom,out double sz)){Warn("放大倍率应为 1.5 至 24。");return null;}
            if(!double.TryParse(ppi.Text,out double p)||!double.IsFinite(p)||p<0||p>5000){Warn("屏幕 PPI 应在 0 至 5000 之间。");return null;}
            if(!Range(shade,30,100,out int dim)||!Range(opacity,40,100,out int alpha))return null;
            try{_=System.Drawing.ColorTranslator.FromHtml(line.Text);}catch{Warn("请选择正确的参考线颜色。");return null;}
            return ()=>{
            i.PauseOnRepeat=IsOn(pause);i.ChooseLens=IsOn(choose);i.LensArrowNudge=IsOn(nudge);
            i.Diameter=sizes[Math.Max(0,size.SelectedIndex)];i.Magnification=z;i.Shape=shape.SelectedIndex;i.Cross=cross.SelectedIndex;i.ThinGuide=IsOn(fine);
            i.ScopeLens=IsOn(scopeLens);i.ScopeSize=scopes[Math.Max(0,scopeSize.SelectedIndex)];i.ScopeZoom=sz;
            i.ScopeLines=scopeLines.SelectedIndex;i.ScopeThin=IsOn(scopeFine);i.ScopeCursor=IsOn(scopePointer);i.ScopeSmooth=IsOn(scopeSmooth);
            i.HalfHeight=IsOn(half);i.Border=IsOn(border);i.Smooth=IsOn(smooth);i.Negative=IsOn(invert);i.ShowCursor=IsOn(cursor);i.ShowHints=IsOn(help);
            i.FocusStyle=focus.SelectedIndex;i.FocusShade=dim;i.LensOnMeasure=IsOn(lens);i.LineColor=line.Text;
            i.RulerOpacity=alpha;i.RulerUnit=unit.SelectedIndex;i.RulerPpi=p;i.CopyMeasure=IsOn(copy);ReadColor(i);};
        };
    }
    internal bool ShowColor(RGB initial)
    {
        var settings=P.Instruments;
        static string Hex(RGB c)=>$"#{c.R:X2}{c.G:X2}{c.B:X2}";
        var preview=Box(T(""),Hex(initial),9,0);preview.Width=191;preview.Height=73;
        var original=Box(T(""),Hex(initial),9,0);original.Width=191;original.Height=73;
        var left=T(Hex(initial),14,Ink,true);var right=T("",14,Ink,true);
        var panel=Col(T("屏幕取色",20,Ink,true),Row(Col(T("原色",12,Muted),original.Space(0,7,0,6),left),
            Col(T("新颜色",12,Muted),preview.Space(0,7,0,6),right).Space(16)).Space(0,16,0,16)).Space(23,20,23,18);
        var dialog=Dialog(null,"颜色与格式",463,panel);
        var data=new[]{initial.R,initial.G,initial.B};
        var copyFields=new List<TextBox>();var sliders=new List<Slider>();
        void Show(){
            var current=RGB.FromArgb(data[0],data[1],data[2]);
            preview.Background=B(Hex(current));right.Text=Hex(current);
            for(int k=0;k<copyFields.Count;k++)copyFields[k].Text=settings.FormatColor(current,k+1);
        }
        foreach(var index in Enumerable.Range(0,3)){
            var control=new Slider{Minimum=0,Maximum=255,Value=data[index],Width=274,TickFrequency=1,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center};
            var value=Field(data[index],59);sliders.Add(control);
            control.ValueChanged+=(_,_)=>{data[index]=(byte)control.Value;value.Text=data[index].ToString();Show();};
            value.TextChanged+=(_,_)=>{if(byte.TryParse(value.Text,out var n))control.Value=n;};
            value.LostFocus+=(_,_)=>value.Text=data[index].ToString();
            panel.Children.Add(Row(T(new[]{"R","G","B"}[index],14,Ink,true).Space(0,0,15),control,value.Space(11)));
        }
        foreach(int index in Enumerable.Range(0,4)){
            var result=Field("",204);result.IsReadOnly=true;copyFields.Add(result);
            var name=T(new[]{"十六进制","RGB","十进制","HSL"}[index]);name.Width=76;
            panel.Children.Add(Row(name,result,Btn("复制并关闭",()=>{Images.DeliverText(result.Text);dialog.Close();}).Space(8)).Space(0,6));
        }
        bool again=false;
        panel.Children.Add(Row(Btn("恢复原色",()=>{for(int i=0;i<3;i++)sliders[i].Value=new[]{initial.R,initial.G,initial.B}[i];}),
            Btn("关闭",dialog.Close),Btn("重新取色",()=>{again=true;dialog.Close();},"primary").Space(8)).Space(0,15));
        Show();dialog.ShowDialog();return again;
    }
    internal void VerifyInstruments(string dir)
    {
        var i=new Instruments();var c=RGB.FromArgb(64,128,255);
        using var w=new StreamWriter(Path.Combine(dir,"tools.tsv")){AutoFlush=true};
        void Test(string name,bool ok,string note){w.WriteLine($"tools.{name}\t{(ok?"PASS":"FAIL")}\t{note}");if(!ok)throw new InvalidDataException(note);}
        Test("hex",i.FormatColor(c,1)=="#4080FF","原色十六进制");Test("rgb",i.FormatColor(c,2)=="rgb(64, 128, 255)","三个分量");
        Test("dec",i.FormatColor(c,3)=="4227327","十进制顺序");
        i.Bgr=true;i.Lower=true;i.HexPrefix="0x";i.HexSuffix="u";
        Test("bgr",i.FormatColor(c,1)=="0xff8040u","BGR、小写和前后缀");
        Test("ppi",Math.Abs(i.DistanceUnit(300,150,1)-5.08)<.0001&&i.DistanceUnit(300,150,2)==2,"校准单位换算");
        Test("hsl",i.FormatColor(RGB.Red,4)=="hsl(0, 100%, 50%)","HSL 色值");
        var held=P.Instruments;
        try{
            P.Instruments=new();
            var resets=new Dictionary<string,Action>();
            var named=new Dictionary<string,Control>();
            void Visit(UIElement pane){
                if(pane is Panel children)foreach(UIElement child in children.Children)Visit(child);
                else if(pane is Control field&&field.Name.Length>0)named[field.Name]=field;
            }
            ComboBox List(string name)=>(ComboBox)named[name];
            CheckBox Box(string name)=>(CheckBox)named[name];
            var validate=InstrumentOptions((name,pane)=>{if(name=="屏幕工具")Visit(pane);},resets);
            Test("sizes",List("GlassSize").Items.Count==13&&List("GlassSize").Items.Contains("900 px")&&List("GlassSize").Items.Contains("全屏")
                &&List("GlassZoom").Items.Count>=5&&List("ScopeSize").Items.Count==4&&List("ScopeZoom").Items.Count==9,"放大镜尺寸含 100 至 900 像素和全屏，十字线四档尺寸和 2 至 10 倍");
            List("GlassSize").SelectedItem="全屏";Box("ScopeLens").IsChecked=false;
            Test("conditional",!List("GlassShape").IsEnabled&&!List("ScopeSize").IsEnabled&&!Box("ScopePointer").IsEnabled&&List("ScopeLines").IsEnabled,"全屏与隐藏镜片时停用不适用的选项");
            Box("ScopeLens").IsChecked=true;
            List("GlassZoom").Text=2.5.ToString();List("GlassLines").SelectedIndex=2;Box("GlassThin").IsChecked=true;
            List("ScopeSize").SelectedIndex=3;List("ScopeZoom").SelectedIndex=7;List("ScopeLines").SelectedIndex=1;
            Box("ScopeThin").IsChecked=false;Box("ScopePointer").IsChecked=true;Box("ScopeSmooth").IsChecked=true;
            var apply=validate();
            Test("pending",apply!=null&&P.Instruments.Magnification==3&&P.Instruments.Diameter==320&&P.Instruments.ScopeSize==240,
                "验证设置后未提交，原有放大倍率与尺寸不变");
            apply!();
            var q=System.Text.Json.JsonSerializer.Deserialize<Instruments>(System.Text.Json.JsonSerializer.Serialize(P.Instruments))!;
            Test("glass",q.Diameter==0&&q.Magnification==2.5&&q.Cross==2&&q.ThinGuide&&!q.ShowCursor&&!q.Smooth,"保存后从 JSON 重读放大镜全屏、2.5 倍、单像素垂直线");
            Test("scope",q.ScopeLens&&q.ScopeSize==480&&q.ScopeZoom==9&&q.ScopeLines==1&&!q.ScopeThin&&q.ScopeCursor&&q.ScopeSmooth,
                "单独读回十字线 480 像素、9 倍、水平线、指针和平滑");
            named.Clear();var load=InstrumentOptions((name,pane)=>{if(name=="屏幕工具")Visit(pane);},resets);
            Test("reopen",Equals(List("GlassSize").SelectedItem,"全屏")&&List("ScopeZoom").Text=="9"&&IsOn(Box("ScopePointer"))&&List("ScopeSize").SelectedIndex==3,
                "重开设置后下拉框和输入框仍对应两个独立工具");
            resets["屏幕工具"]();load()!();
            Test("reset",P.Instruments.Diameter==320&&P.Instruments.Cross==3&&P.Instruments.ScopeSize==240&&P.Instruments.ScopeZoom==4
                &&P.Instruments.ScopeThin&&List("GlassShape").IsEnabled,"重置后恢复默认尺寸和线条，形状控制可用");
        }finally{P.Instruments=held;}
    }
}
