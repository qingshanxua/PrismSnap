using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace PrismSnap;
public partial class Artboard
{
    // Persist only text and a small list of style fields. The editable WPF document
    // is never serialized or loaded from clipboard markup or an untrusted project.
    sealed partial class TypeEditor
    {
        readonly Mark initial;
        readonly string baseInk;
        static string Hex(Brush? b,string otherwise)=>b is SolidColorBrush pen?
            $"#{pen.Color.R:X2}{pen.Color.G:X2}{pen.Color.B:X2}":otherwise;
        static string MainInk(Mark m)
        {
            if(m.Style.SeparateColors)return m.Style.Fore;
            return m.Kind=="callout"||m.Kind=="text"&&m.Solid?Hex(Contrast(Brush(m.Ink)),"#151F2C"):m.Ink;
        }
        FlowDocument Build(Mark m)
        {
            var temp=new FlowDocument{
                FontFamily=new FontFamily(m.Font),FontSize=m.Size,
                Foreground=Brush(baseInk),FontStyle=m.Style.Italic?FontStyles.Italic:FontStyles.Normal,
                FontWeight=m.Bold?FontWeights.SemiBold:FontWeights.Normal,
                TextAlignment=TextAlign(m.Style.Align),PagePadding=new Thickness(5)};
            var sheet=new Paragraph{Margin=new Thickness(0)};
            temp.Blocks.Add(sheet);
            void AddText(string label,SpanFace f)
            {
                var lines=label.ReplaceLineEndings("\n").Split('\n');
                for(int j=0;j<lines.Length;j++){
                    if(j!=0)sheet.Inlines.Add(new LineBreak());
                    if(lines[j].Length==0)continue;
                    var run=new Run(lines[j]);
                    if(f.Family!=null)run.FontFamily=new FontFamily(f.Family);
                    if(f.Scale!=null)run.FontSize=Math.Clamp(m.Size*f.Scale.Value,1,2048);
                    if(f.Bold!=null)run.FontWeight=f.Bold.Value?FontWeights.SemiBold:FontWeights.Normal;
                    if(f.Italic!=null)run.FontStyle=f.Italic.Value?FontStyles.Italic:FontStyles.Normal;
                    if(f.Ink!=null)run.Foreground=Brush(f.Ink);
                    if(f.Paper!=null)run.Background=Brush(f.Paper);
                    run.TextDecorations=Decorations(f.Underline??m.Style.Underline,f.Strike??m.Style.Strike);
                    sheet.Inlines.Add(run);
                }
            }
            int cursor=0;
            foreach(var section in m.Runs??Array.Empty<StyledRange>()){
                if(cursor<section.At)AddText(m.Text[cursor..section.At],new());
                AddText(m.Text.Substring(section.At,section.Length),section.Face);
                cursor=section.At+section.Length;
            }
            if(cursor<m.Text.Length)AddText(m.Text[cursor..],new());
            return temp;
        }
        static bool Decorated(object? obj,TextDecorationLocation where)=>
            obj is TextDecorationCollection decorations&&decorations.Any(v=>v.Location==where);

        (string Text,StyledRange[]? Runs)? opening;
        (string Text,StyledRange[]? Runs) ReadText()
        {
            var text=new StringBuilder();
            List<StyledRange> runs=new();
            static bool? Change(bool value,bool previous)=>value!=previous?value:null;
            void NewLine()=>text.Append('\n');
            void Walk(InlineCollection items,bool below=false,bool through=false)
            {
                foreach(Inline part in items){
                    bool u=below||Decorated(part.TextDecorations,TextDecorationLocation.Underline);
                    bool s=through||Decorated(part.TextDecorations,TextDecorationLocation.Strikethrough);
                    if(part is LineBreak){NewLine();continue;}
                    if(part is Span span){Walk(span.Inlines,u,s);continue;}
                    if(part is not Run run)throw new InvalidDataException("请只粘贴纯文本。");
                    string value=run.Text.ReplaceLineEndings("\n");
                    if(value.Length==0)continue;
                    string face=run.FontFamily.Source;
                    string ink=Hex(run.Foreground,baseInk);
                    var look=new SpanFace(
                        string.Equals(initial.Font,face,StringComparison.OrdinalIgnoreCase)?null:face,
                        Math.Abs(initial.Size-run.FontSize)<.0001?null:run.FontSize/initial.Size,
                        string.Equals(ink,baseInk,StringComparison.OrdinalIgnoreCase)?null:ink,
                        Change(run.FontWeight.ToOpenTypeWeight()>=600,initial.Bold),
                        Change(run.FontStyle==FontStyles.Italic,initial.Style.Italic),
                        Change(u,initial.Style.Underline),Change(s,initial.Style.Strike),
                        run.Background is SolidColorBrush shade&&shade.Color.A>0?Hex(shade,"#FFFFFF"):null);
                    if(look!=new SpanFace()){
                        if(runs.Count>0&&runs[^1].At+runs[^1].Length==text.Length&&runs[^1].Face==look)
                            runs[^1]=runs[^1] with{Length=runs[^1].Length+value.Length};
                        else runs.Add(new(text.Length,value.Length,look));
                    }
                    text.Append(value);
                    if(text.Length>100000||runs.Count>4096)throw new InvalidDataException("文字过长或样式过多，请分成多个文字对象。");
                }
            }
            bool first=true;
            foreach(var block in body.Document.Blocks){
                if(block is not Paragraph paragraph)throw new InvalidDataException("请只粘贴纯文本。");
                if(!first)NewLine();first=false;
                Walk(paragraph.Inlines);
            }
            if(text.Length>100000)throw new InvalidDataException("文字过长或样式过多，请分成多个文字对象。");
            return(text.ToString(),runs.Count==0?null:runs.ToArray());
        }
        internal Mark Extract()
        {
            var snapshot=ReadText();
            // The editor's line separators are canonical LF; opening and accepting
            // a CRLF document must not rewrite the original character indices.
            if(opening is {} original&&original.Text==snapshot.Text&&
               (original.Runs??Array.Empty<StyledRange>()).SequenceEqual(snapshot.Runs??Array.Empty<StyledRange>())&&
               alignment.SelectedIndex==initial.Style.Align)return initial;
            var edited=initial with{Text=snapshot.Text,Runs=snapshot.Runs,
                Style=initial.Style with{Align=alignment.SelectedIndex<0?initial.Style.Align:alignment.SelectedIndex}};
            if(string.IsNullOrWhiteSpace(edited.Text))throw new InvalidDataException("请输入标注文字。");
            ValidateMark(edited);
            if(edited.Text==initial.Text&&edited.Style==initial.Style&&
                (edited.Runs??Array.Empty<StyledRange>()).SequenceEqual(initial.Runs??Array.Empty<StyledRange>()))return initial;
            // A manually sized text frame retains its width unless the user changes it.
            if(initial.Kind is "boxtext" or "ovaltext"&&initial.Text.Length>0&&initial.Box.Width>2*initial.Style.Padding+8){
                var formatted=Type(edited,Brush(baseInk));
                formatted.MaxTextWidth=initial.Box.Width-2*initial.Style.Padding;
                double h=Math.Max(initial.Box.Height,formatted.Height+2*initial.Style.Padding);
                return edited with{B=initial.A+new Vector(initial.Box.Width,h)};
            }
            return Relayout(edited);
        }
    }
}
