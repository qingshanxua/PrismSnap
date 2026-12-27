using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PrismSnap;
internal sealed partial class Desk
{
    const string LocalDrop="PrismSnap2.WorkspaceTab";
    const DragDropEffects BothActions=DragDropEffects.Move|DragDropEffects.Copy;

    // Only a presence marker leaves the WPF window. Keep the live document and
    // its original workspace local for the lifetime of this drag gesture.
    sealed record DraggedTabs(string Origin,Document? Single);
    DraggedTabs? draggingTabs;
    static DataObject InternalDrop()=>new(LocalDrop,new MemoryStream(new byte[]{1},false),false);

    void TabDrag(UIElement owner,DraggedTabs item)
    {
        if(draggingTabs!=null)return;
        if(Mouse.Captured is UIElement active&&owner.IsMouseCaptureWithin)active.ReleaseMouseCapture();
        draggingTabs=item;
        try{DragDrop.DoDragDrop(owner,InternalDrop(),BothActions);}
        finally{draggingTabs=null;}
    }
    DragDropEffects DeskDrop(IDataObject input,string target,Document? tab,DragDropKeyStates keys,DragDropEffects allowed,bool apply)
    {
        if(draggingTabs is not {} held||!input.GetDataPresent(LocalDrop,false)||!P.Spaces.ContainsKey(target))return DragDropEffects.None;
        var single=held.Single;
        if(!P.Spaces.ContainsKey(held.Origin)||single!=null&&(!Docs.Contains(single)||single.Space!=held.Origin))return DragDropEffects.None;
        bool copy=keys.HasFlag(DragDropKeyStates.ControlKey);
        DragDropEffects effect;
        if(tab!=null){
            if(single==null||single==tab||single.Space!=target||tab.Space!=target||!Docs.Contains(tab))return DragDropEffects.None;
            effect=DragDropEffects.Move;
        }else{
            if(!P.UseSpaces||held.Origin==target&&(single==null||!copy)||single==null&&!Docs.Any(d=>d.Space==held.Origin))
                return DragDropEffects.None;
            effect=copy?DragDropEffects.Copy:DragDropEffects.Move;
        }
        if(!allowed.HasFlag(effect))return DragDropEffects.None;
        if(apply){
            if(tab!=null)Reorder(single!,tab);
            else if(single!=null)Transfer(target,false,copy,single);
            else GroupMove(held.Origin,target,copy);
        }
        return effect;
    }

    void BindTabTarget(UIElement surface,string name,Document? tab=null)
    {
        void Respond(DragEventArgs e,bool commit){
            if(draggingTabs==null||!e.Data.GetDataPresent(LocalDrop,false))return;
            e.Handled=true;
            e.Effects=DeskDrop(e.Data,name,tab,e.KeyStates,e.AllowedEffects,commit);
        }
        surface.AllowDrop=true;
        surface.DragEnter+=(_,e)=>Respond(e,false);
        surface.DragOver+=(_,e)=>Respond(e,false);
        surface.Drop+=(_,e)=>Respond(e,true);
    }

    string? FileWorkspace(DependencyObject? source)
    {
        if(!P.UseSpaces)return null;
        static DependencyObject? Parent(DependencyObject n)=>(n is Visual?VisualTreeHelper.GetParent(n):null)??LogicalTreeHelper.GetParent(n);
        for(var node=source;node!=null&&node!=this;node=Parent(node)){
            if(node is Button b&&b.DataContext is string name&&workStrip.Children.Contains(b)&&P.Spaces.ContainsKey(name))return name;
        }
        return null;
    }
    void ImportDrop(string[] files,DragDropKeyStates keys,DependencyObject? hit)
    {
        string? directly=KeepWorkspace(keys)?P.Space:FileWorkspace(hit);
        OpenPaths(files,false,directly);
    }
}
