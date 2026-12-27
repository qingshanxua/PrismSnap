using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace PrismSnap;
public partial class Artboard
{
    sealed partial class TypeEditor
    {
        internal void SetPaper(string? ink)=>Apply(TextElement.BackgroundProperty,ink==null?Brushes.Transparent:Brush(ink));

        // Keep the perpendicular decoration on every subrange of a mixed selection.
        // RichTextBox.GetPropertyValue returns UnsetValue when those disagree.
        void ToggleDecoration(bool underline)
        {
            var selected=body.Selection;
            var pieces=new List<(TextRange Range,bool Underline,bool Strike)>();
            for(TextPointer? p=selected.Start;p!=null&&p.CompareTo(selected.End)<0;p=p.GetNextContextPosition(LogicalDirection.Forward)){
                if(p.GetPointerContext(LogicalDirection.Forward)!=TextPointerContext.Text)continue;
                var end=p.GetNextContextPosition(LogicalDirection.Forward);
                if(end==null||end.CompareTo(selected.End)>0)end=selected.End;
                var part=new TextRange(p,end);
                var decorations=part.GetPropertyValue(Inline.TextDecorationsProperty);
                pieces.Add((part,Decorated(decorations,TextDecorationLocation.Underline),
                    Decorated(decorations,TextDecorationLocation.Strikethrough)));
                if(pieces.Count>8192){Fail("文字过长或样式过多，请分成多个文字对象。");return;}
            }
            if(pieces.Count==0){
                bool u=Active(selected,"Underline"),s=Active(selected,"Strike");
                Apply(Inline.TextDecorationsProperty,Decorations(underline?!u:u,underline?s:!s));
                return;
            }
            bool enable=!pieces.All(r=>underline?r.Underline:r.Strike);
            body.BeginChange();
            try{
                for(int i=pieces.Count-1;i>=0;i--){
                    var r=pieces[i];
                    if((underline?r.Underline:r.Strike)==enable)continue;
                    r.Range.ApplyPropertyValue(Inline.TextDecorationsProperty,
                        Decorations(underline?enable:r.Underline,underline?r.Strike:enable));
                }
            }finally{body.EndChange();}
            FocusText();Hint();
        }
    }
}
