using System;
using System.Collections.Generic;
using System.IO;
using System.Buffers.Binary;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
namespace PrismSnap;

internal sealed record MovieOverlay(byte[] Png,byte[] Project,List<MovieMask> Masks)
{
    internal Image Display(double width,double height)
    {
        if(Png.Length<24||!Png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})||
           BinaryPrimitives.ReadUInt32BigEndian(Png.AsSpan(16,4))!=width||BinaryPrimitives.ReadUInt32BigEndian(Png.AsSpan(20,4))!=height||
           width<1||height<1||width*height>66000000||Masks==null||Masks.Count>96)
            throw new InvalidDataException("视频绘图层无效。");
        using var stream=new MemoryStream(Png);
        var bmp=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);bmp.Freeze();
        var item=new Image{Source=bmp,Stretch=Stretch.Fill,Width=width,Height=height,Tag=this};
        Canvas.SetLeft(item,0);Canvas.SetTop(item,0);
        return item;
    }
}

public partial class TimelineWindow
{
    bool editingOverlay;
    async void RichDrawing(object sender,RoutedEventArgs e)
    {
        if(editingOverlay||rendering!=null||loading||media.Width<1||Studio.EditDrawing==null)return;
        bool edit=(sender as Button)?.Tag as string=="modify";int index=Objects.SelectedIndex;
        if(edit&&(index<0||index>=layers.Count||layers[index].Item.Tag is not MovieOverlay))return;
        try{
            editingOverlay=true;Pause();Settings.IsEnabled=OpenButton.IsEnabled=SaveButton.IsEnabled=PreviewButton.IsEnabled=ExportButton.IsEnabled=false;
            if(locating is {IsCompleted:false} moving)await moving;
            double time=Position.Value;
            var priorItem=edit?layers[index].Item:null;
            var frame=await CurrentFrame(false);
            if(!IsLoaded||edit&&(index>=layers.Count||layers[index].Item!=priorItem))return;
            var shape=Studio.EditDrawing(this,frame,edit?layers[index].Item.Tag as MovieOverlay:null);
            if(shape==null)return;
            var elt=shape.Display(media.Width,media.Height);
            if(edit){
                var prior=layers[index];
                Canvas.SetLeft(elt,Canvas.GetLeft(prior.Item));Canvas.SetTop(elt,Canvas.GetTop(prior.Item));
                int order=Ink.Children.IndexOf(prior.Item);Ink.Children.RemoveAt(order);Ink.Children.Insert(order,elt);
                layers[index]=(elt,prior.Start,prior.End);
            }else{
                double a=Life.SelectedIndex==0?0:Math.Min(time,Math.Max(0,media.Duration-Unit));
                double b=Math.Min(media.Duration,Life.SelectedIndex switch{1=>a+3,2=>a+5,_=>media.Duration});
                Ink.Children.Add(elt);layers.Add((elt,a,b));index=layers.Count-1;
            }
            UpdateTime();RefreshMarks();Objects.SelectedIndex=index;MarkPanel.IsExpanded=true;
            Info.Text="已加入可编辑绘图层。动态模糊和马赛克可在成片预览中检查。";
        }catch(Exception ex){Info.Text=ex.GetBaseException().Message;}
        finally{editingOverlay=false;Settings.IsEnabled=OpenButton.IsEnabled=SaveButton.IsEnabled=PreviewButton.IsEnabled=ExportButton.IsEnabled=true;}
    }
}