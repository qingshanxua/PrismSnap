using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace PrismSnap;
public partial class Artboard
{
    internal Func<Key,ModifierKeys,IInputElement?,bool>? DrawingProbe;
    internal void UseDrawingKeys(Window owner,Action accept,Action? print)
    {
        bool Press(Key key,ModifierKeys m,IInputElement? focus)
        {
            if(focus is TextBoxBase or PasswordBox or ComboBoxItem or ComboBox{IsDropDownOpen:true} or ComboBox{IsEditable:true})return false;
            if(DrawingKeys(key,m))return true;
            if(key==Key.Escape&&m==ModifierKeys.None){owner.Close();return true;}
            if(m==ModifierKeys.Control&&key is Key.S or Key.Enter||
                print!=null&&m==ModifierKeys.None&&key==Key.Enter&&focus is not ComboBox&&FinishDrawKey){accept();return true;}
            if(m!=ModifierKeys.Control)return false;
            if(key==Key.P&&print!=null){print();return true;}
            var cmd=key switch{
                Key.Z=>"undo",Key.Y=>"redo",Key.X=>"cut",Key.C=>"copy",Key.V=>"paste",
                Key.A when print!=null=>"select",Key.D when print!=null=>"flatten",_=>""
            };
            if(cmd.Length==0)return false;
            Run(cmd);return true;
        }
        if(App.Testing)DrawingProbe=Press;
        owner.PreviewKeyDown+=(_,e)=>{
            if(Press(e.Key==Key.System?e.SystemKey:e.Key,Keyboard.Modifiers,Keyboard.FocusedElement))e.Handled=true;
        };
    }
}
