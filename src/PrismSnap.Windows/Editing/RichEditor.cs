using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace PrismSnap;
public partial class Artboard
{
    sealed partial class TypeEditor
    {
        internal readonly Window Window;
        internal readonly RichTextBox body;
        internal readonly ComboBox familyBox,pointSize,alignment;
        readonly TextBlock status;
        readonly Dictionary<string,Button> actions=new();
        readonly Border sampleInk=new(){Width=21,Height=5,CornerRadius=new CornerRadius(2)};
        static readonly SpanFace normalFace=new();
        bool changing=true;
        internal Mark? Accepted{get;private set;}
        static bool SingleFamily(string face)=>face.Length is >0 and <=128&&face.IndexOfAny(new[]{'#',',',':','\\','/'})<0;
        internal TypeEditor(Mark parent,Window? owner)
        {
            initial=parent;baseInk=MainInk(parent);
            double width=Math.Min(728,Math.Max(420,SystemParameters.WorkArea.Width-55));
            var column=new StackPanel();
            Window=Sheet(initial.Text.Length==0?"添加文字":"编辑文字",column,owner,width);
            var header=new StackPanel{Orientation=Orientation.Horizontal};
            var tools=new StackPanel{Orientation=Orientation.Horizontal};
            var inner=new StackPanel();inner.Children.Add(header);inner.Children.Add(tools);
            var rack=new Border{Background=Brush("#F2F6F8"),BorderBrush=Brush("#DEE7EA"),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(9),Padding=new Thickness(10,8,10,8),
                Child=new Viewbox{StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left,Child=inner}};
            column.Children.Add(rack);
            ComboBox List(string name,double w,IEnumerable<string> values,string hint,bool edit=false){
                var pick=new ComboBox{Name=name,ItemsSource=values.ToArray(),Width=w,MinHeight=31,ToolTip=hint,
                    MaxDropDownHeight=335,IsEditable=edit,IsTextSearchEnabled=!edit,Margin=new Thickness(2)};
                AutomationProperties.SetName(pick,hint);return pick;
            }
            var families=Fonts.SystemFontFamilies.Select(x=>x.Source).Where(SingleFamily).Append(initial.Font)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase);
            familyBox=List("RangeFamily",184,families,"字体");
            pointSize=List("RangeSize",76,new[]{"8","9","10","11","12","14","16","18","20","22","24","26","28","32","36","42","48","54","60","72","96","128"},"字号",true);
            alignment=List("RangeAlign",104,new[]{"左对齐","居中","右对齐","两端对齐"},"段落对齐");
            alignment.SelectedIndex=initial.Style.Align;
            header.Children.Add(familyBox);header.Children.Add(pointSize);
            void Divider(Panel bar)=>bar.Children.Add(new Border{Width=1,Height=23,Margin=new Thickness(8,0,8,0),Background=Brush("#D0DCDE")});
            Button Tool(Panel row,string key,object face,string hint,Action run,double length=34)
            {
                var button=Btn(face,run,hint);button.Name="Range"+key;button.Height=31;button.Width=length;
                button.Padding=new Thickness(3,1,3,1);button.Focusable=false;
                AutomationProperties.SetName(button,hint);
                actions[key]=button;row.Children.Add(button);return button;
            }
            Divider(header);
            foreach(var (key,letter,hint) in new[]{("Bold","B","粗体  Ctrl+B"),("Italic","I","斜体  Ctrl+I"),
                ("Underline","U","下划线  Ctrl+U"),("Strike","S","删除线  Ctrl+Shift+X")}){
                var label=Label(letter,16,Dark);
                label.FontFamily=new FontFamily("Segoe UI");label.FontWeight=key=="Bold"?FontWeights.Bold:FontWeights.SemiBold;
                if(key=="Italic")label.FontStyle=FontStyles.Italic;
                label.TextDecorations=Decorations(key=="Underline",key=="Strike");
                Tool(header,key,label,hint,()=>Toggle(key));
            }
            Divider(header);header.Children.Add(alignment);
            Tool(header,"Clear","清除样式","清除所选文字的格式",ResetFace,78);
            tools.Margin=new Thickness(0,6,0,0);
            var painter=new StackPanel();painter.Children.Add(new TextBlock{Text="A",FontSize=13,FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center});painter.Children.Add(sampleInk);
            Tool(tools,"Custom",painter,"自选颜色",ChooseInk,35);
            foreach(string color in new[]{"#14293A","#52718C","#007D69","#168BCE","#5550CA","#AB3D94","#D1433A","#DD761A","#FFC643","#FFFFFF"}){
                var block=new Border{Width=19,Height=19,CornerRadius=new CornerRadius(5),Background=Brush(color),
                    BorderThickness=new Thickness(1),BorderBrush=Brush("#25000000")};
                Tool(tools,"C"+color[1..],block,color,()=>Apply(TextElement.ForegroundProperty,Brush(color)),31);
            }
            Divider(tools);
            var yellow=new TextBlock{Text="ab",FontSize=14,Foreground=Brush("#183742"),Background=Brush("#FFE87B")};
            Tool(tools,"Highlight",yellow,"文字底色",()=>SetPaper("#FFE87B"),32);
            Tool(tools,"Unpaint","∅","清除底色",()=>SetPaper(null),32);
            Divider(tools);
            Tool(tools,"Undo","撤销","撤销   Ctrl+Z",()=>{if(body!.CanUndo)body.Undo();FocusText();},55);
            Tool(tools,"Redo","重做","重做   Ctrl+Y",()=>{if(body!.CanRedo)body.Redo();FocusText();},55);
            Tool(tools,"All","全选","全选   Ctrl+A",()=>{body!.SelectAll();FocusText();},55);
            var baseColor=Brush(baseInk).Color;bool darkPaper=(baseColor.R*54+baseColor.G*183+baseColor.B*19)>47500;
            var sheetColor=darkPaper?Brush("#233748"):Brush("#FFFFFF");
            body=new RichTextBox(Build(parent)){
                Name="RangeBody",AcceptsReturn=true,AcceptsTab=true,AllowDrop=false,IsDocumentEnabled=false,
                IsUndoEnabled=true,UndoLimit=80,IsInactiveSelectionHighlightEnabled=true,BorderThickness=new Thickness(0),
                CaretBrush=darkPaper?Brushes.White:Dark,SelectionBrush=Brush("#4DC6A9"),SelectionOpacity=.36,
                Background=sheetColor,Padding=new Thickness(5),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Height=Math.Clamp(SystemParameters.WorkArea.Height-339,112,236)};
            if(initial.Text.Length!=0)opening=ReadText();
            DataObject.AddPastingHandler(body,(_,e)=>{
                if(!e.DataObject.GetDataPresent(DataFormats.UnicodeText,true)){e.CancelCommand();return;}
                e.FormatToApply=DataFormats.UnicodeText;
            });
            var paper=new Border{Background=sheetColor,CornerRadius=new CornerRadius(9),Margin=new Thickness(0,12,0,0),Padding=new Thickness(6),
                BorderThickness=new Thickness(1),BorderBrush=Brush("#C5D7DD"),Child=body};
            column.Children.Add(paper);
            status=Label("",12,Brush("#516879"));status.TextWrapping=TextWrapping.Wrap;
            status.Margin=new Thickness(2,10,2,0);column.Children.Add(status);
            Buttons(Window,column,"确定",Accept);
            familyBox.SelectionChanged+=(_,_)=>{if(!changing&&familyBox.SelectedItem is string chosen)Apply(TextElement.FontFamilyProperty,new FontFamily(chosen));};
            pointSize.SelectionChanged+=(_,_)=>{if(!changing&&pointSize.SelectedItem is string chosen)SetSize(chosen);};
            pointSize.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;SetSize(pointSize.Text);}};
            pointSize.LostKeyboardFocus+=(_,_)=>{if(!changing&&!pointSize.IsKeyboardFocusWithin&&!pointSize.IsDropDownOpen&&pointSize.Text.Length>0)SetSize(pointSize.Text,false);};
            alignment.SelectionChanged+=(_,_)=>{if(!changing&&alignment.SelectedIndex>=0){body.Document.TextAlignment=TextAlign(alignment.SelectedIndex);FocusText();}};
            body.SelectionChanged+=(_,_)=>Refresh();
            body.TextChanged+=(_,_)=>{if(!changing)Hint();};
            Window.PreviewKeyDown+=(_,e)=>{
                if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){if(Accept())Window.DialogResult=true;e.Handled=true;return;}
                if(body.IsKeyboardFocusWithin&&Shortcut(e.Key,Keyboard.Modifiers))e.Handled=true;
            };
            Window.Loaded+=(_,_)=>{body.Focus();if(initial.Text.Length>0)body.SelectAll();else ResetFace();Refresh();};
            changing=false;Refresh();Hint();
        }
        void Hint(){status.Foreground=Brush("#516879");status.Text="选中文字后设置样式。Enter 换行，Ctrl + Enter 完成。";}
        void Fail(string message){status.Foreground=Brush("#B12D35");status.Text=message;}
        internal bool Accept()
        {
            try{Accepted=Extract();return true;}catch(Exception ex){Fail(ex.GetBaseException().Message);return false;}
        }
        internal bool Shortcut(Key key,ModifierKeys mods){
            if(mods==ModifierKeys.Control&&key is Key.B or Key.I or Key.U){
                Toggle(key==Key.B?"Bold":key==Key.I?"Italic":"Underline");return true;
            }
            if(mods==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.X){Toggle("Strike");return true;}
            return false;
        }
        void SetSize(string label,bool focus=true)
        {
            if(!double.TryParse(label,NumberStyles.Float,CultureInfo.CurrentCulture,out double points)||!(points>=1&&points<=2048)){
                Fail("字号范围为 1 至 2048。");return;
            }
            if(body.Selection.GetPropertyValue(TextElement.FontSizeProperty) is double current&&Math.Abs(current-points)<.0001){
                if(focus)FocusText();return;
            }
            Apply(TextElement.FontSizeProperty,points,focus);
        }
        void FocusText(){body.Focus();Refresh();}
        void Apply(DependencyProperty property,object value,bool focus=true)
        {
            body.Selection.ApplyPropertyValue(property,value);
            if(focus)body.Focus();Refresh();Hint();
        }
        static bool Active(TextSelection selected,string key)=>key switch{
            "Bold"=>selected.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight weight&&weight.ToOpenTypeWeight()>=600,
            "Italic"=>selected.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle style&&style==FontStyles.Italic,
            _=>Decorated(selected.GetPropertyValue(Inline.TextDecorationsProperty),key=="Strike"?TextDecorationLocation.Strikethrough:TextDecorationLocation.Underline)
        };
        void Toggle(string key)
        {
            var selection=body.Selection;bool on=Active(selection,key);
            if(key=="Bold")Apply(TextElement.FontWeightProperty,on?FontWeights.Normal:FontWeights.SemiBold);
            else if(key=="Italic")Apply(TextElement.FontStyleProperty,on?FontStyles.Normal:FontStyles.Italic);
            else ToggleDecoration(key=="Underline");
        }
        void ChooseInk()
        {
            using var chooser=new Forms.ColorDialog{FullOpen=true};
            if(sampleInk.Background is SolidColorBrush swatch){var c=swatch.Color;chooser.Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B);}
            if(chooser.ShowDialog()==Forms.DialogResult.OK)Apply(TextElement.ForegroundProperty,Brush($"#{chooser.Color.R:X2}{chooser.Color.G:X2}{chooser.Color.B:X2}"));
        }
        internal void ResetFace()
        {
            body.BeginChange();
            try{
                var selection=body.Selection;
                selection.ApplyPropertyValue(TextElement.FontFamilyProperty,new FontFamily(initial.Font));
                selection.ApplyPropertyValue(TextElement.FontSizeProperty,initial.Size);
                selection.ApplyPropertyValue(TextElement.FontWeightProperty,initial.Bold?FontWeights.SemiBold:FontWeights.Normal);
                selection.ApplyPropertyValue(TextElement.FontStyleProperty,initial.Style.Italic?FontStyles.Italic:FontStyles.Normal);
                selection.ApplyPropertyValue(TextElement.ForegroundProperty,Brush(baseInk));
                selection.ApplyPropertyValue(TextElement.BackgroundProperty,Brushes.Transparent);
                selection.ApplyPropertyValue(Inline.TextDecorationsProperty,Decorations(initial.Style.Underline,initial.Style.Strike));
            }finally{body.EndChange();}
            FocusText();
        }
        void Refresh()
        {
            if(changing)return;changing=true;
            try{
                var selected=body.Selection;
                familyBox.SelectedItem=(selected.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily)?.Source;
                pointSize.Text=selected.GetPropertyValue(TextElement.FontSizeProperty) is double n?n.ToString("0.##"):"";
                sampleInk.Background=selected.GetPropertyValue(TextElement.ForegroundProperty) as Brush??Brush(baseInk);
                foreach(string f in new[]{"Bold","Italic","Underline","Strike"}){
                    var btn=actions[f];
                    if(Active(selected,f)){btn.Background=Brush("#BDE9DE");btn.BorderBrush=Brush("#78C7B6");}
                    else{btn.ClearValue(Control.BackgroundProperty);btn.ClearValue(Control.BorderBrushProperty);}
                }
            }finally{changing=false;}
        }
    }
    Mark? ComposeType(Mark initial)
    {
        var editor=new TypeEditor(initial,Window.GetWindow(this));
        return editor.Window.ShowDialog()==true?editor.Accepted:null;
    }
}
