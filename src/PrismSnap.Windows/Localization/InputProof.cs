using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PrismSnap;
internal sealed partial class App
{
    internal static void InputProof(string root)
    {
        using var log=new StreamWriter(Path.Combine(root,"widgets.tsv")){AutoFlush=true};
        void Test(string id,bool ok,string text){
            log.WriteLine($"widgets.{id}\t{(ok?"PASS":"FAIL")}\t{text}");
            if(!ok)throw new InvalidOperationException(text);
        }
        var list=new StackPanel();
        var box=new CheckBox{IsThreeState=true,Content="检验切换"};
        var one=new RadioButton{Content="选项一",IsChecked=true,GroupName="format"};
        var two=new RadioButton{Content="选项二",GroupName="format"};
        var slider=new Slider{Minimum=-20,Maximum=80,Value=5,LargeChange=20,SmallChange=1,Width=216};
        var input=new TextBox{Text="一二三",AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=61,Width=225};
        foreach(var element in new Control[]{box,one,two,slider,input})list.Children.Add(element);
        var panel=new Window{ShowActivated=false,ShowInTaskbar=false,Width=390,Height=360,Opacity=0,Content=list};
        try{
            panel.Show();panel.UpdateLayout();
            // WPF peers point directly to the new in-process test controls.
            var toggle=(IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!;
            var tick=(System.Windows.Shapes.Path)box.Template.FindName("tick",box)!;
            toggle.Toggle();
            Test("check",box.IsChecked==true&&tick.Visibility==Visibility.Visible,"框内标记跟随选中状态");
            toggle.Toggle();bool partial=box.IsChecked==null&&tick.Visibility==Visibility.Visible;
            toggle.Toggle();
            Test("mixed",partial&&box.IsChecked==false&&tick.Visibility==Visibility.Collapsed,"混合、未选中状态及复选符号");
            var second=(ISelectionItemProvider)new RadioButtonAutomationPeer(two).GetPattern(PatternInterface.SelectionItem)!;
            second.Select();
            Test("radio",two.IsChecked==true&&one.IsChecked==false&&((FrameworkElement)two.Template.FindName("dot",two)).Visibility==Visibility.Visible,"单选互斥和指示点");
            var track=(Track)slider.Template.FindName("PART_Track",slider);
            Test("track",track.Thumb.ActualWidth==16&&Math.Abs(track.Value-5)<.01&&Math.Abs(track.ValueFromDistance(20,0)-10)<.01,"滑块拖动范围按轨道去除滑块本身的宽度计算");
            Slider.IncreaseLarge.Execute(null,slider);
            Test("more",slider.Value==25&&track.Value==25,"滑条向上增加一大步");
            track.Value=-18;
            Test("binding",slider.Value==-18,"滑块与数值双向同步");
            Slider.DecreaseLarge.Execute(null,slider);
            Test("less",slider.Value==-20&&track.Value==-20,"滑条在最小值处停止");
            input.Select(1,1);input.SelectedText="插入";
            Test("input",input.Text=="一插入三"&&input.CanUndo&&input.Template.FindName("PART_ContentHost",input) is ScrollViewer,"文本编辑、选区替换与滚动宿主");
            input.Undo();Test("undo",input.Text=="一二三","输入框撤销");
            input.Text=string.Join(Environment.NewLine,Enumerable.Range(0,35));input.UpdateLayout();input.ScrollToEnd();input.UpdateLayout();
            Test("multi",input.LineCount==35&&input.VerticalOffset>0&&input.GetLastVisibleLineIndex()==34,"多行输入框可滚动到文末");
        }finally{panel.Close();}
    }
}
