using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
public partial class Artboard
{
    internal int ConvertedCount{get;private set;}
    internal static Artboard FromCapture(CaptureFile capture)
    {
        var board=new Artboard(capture.Background);
        if(RecoverMarks(capture.EditPacket,capture.Objects) is {} retained){
            board.RestoredEdits=true;board.marks=retained;
            foreach(var item in retained)if(item.Kind=="step"&&int.TryParse(item.Text,out int value)&&value is >=0 and <=999)board.serial=value%999+1;
            board.Dirty=false;board.view.InvalidateVisual();return board;
        }
        board.IgnoredEdits=capture.HadPacket;
        foreach(var shape in capture.Objects){
            Mark m=DecodeShape(shape);
            if(shape.Parsed!=null)m.Origin=new ImportedObject(m,shape.Parsed);
            if(shape.Approximate)board.ConvertedCount++;
            if(m.Kind=="step"&&int.TryParse(m.Text,out var step)&&step>=0)board.serial=step%999+1;
            board.marks.Add(m);
        }
        board.Dirty=false;board.view.InvalidateVisual();return board;
    }
    static Mark DecodeShape(CaptureShape item)
    {
        int head=(item.AtStart?2:0)+(item.AtEnd?1:0);
        string tool=item.Kind switch{
            1=>head==1?"arrow":"line",2=>"rect",3 or 4=>"ellipse",5=>"image",6=>"text",
            7=>"line",8=>item.Closed&&item.Solid?"polygon":"polyline",9=>"polyline",
            10=>item.Solid?"boxtext":"text",11=>"step",_=>throw CaptureFile.Bad("未识别的绘图对象")
        };
        var start=item.A;var end=item.B;
        if(item.Points!=null){Rect bounds=Bounds(item.Points);start=bounds.TopLeft;end=bounds.BottomRight;}
        bool separate=tool is "rect" or "ellipse" or "polygon" or "polyline" or "boxtext" or "step";
        string fore=item.Kind==11&&item.Stroke==item.Fill?((SolidColorBrush)Contrast(Brush(item.Fill))).Color.ToString():item.Stroke;
        var style=new Appearance{SeparateColors=separate,Fore=fore,Border=item.TextBorder??item.Stroke,Background=item.Fill,
            Radius=0,Align=item.Alignment,Head=head,Closed=item.Closed,Dash=item.Dash,Italic=item.Italic,Underline=item.Underline,Strike=item.Strike,
            Shadow=item.Shadow,ShadeX=item.ShadowX,Depth=item.ShadowY,ShadowStrength=item.ShadowOpacity,ShadowBlur=item.ShadowBlur};
        return new Mark{Kind=tool,A=start,B=end,Ink=tool=="step"?item.Fill:item.Stroke,Line=item.Width,
            Size=item.Size,Alpha=item.Alpha/255d,Picture=item.Picture,Path=item.Points,Solid=item.Solid,
            Text=item.Text,Font=item.Font,Bold=item.Bold,Style=style,Runs=NativeRanges(item,fore)};
    }
    static int VectorKind(Mark m)
    {
        Appearance s=m.Style;
        if(m.Runs is {Length:>0}||s.Rotation!=0||s.MirrorX||s.MirrorY||s.Feather!=0||s.Gradient||s.Outline>0||
           (m.Text.Length>0&&AcceptsText(m))||s.Head==4||s.Smooth&&m.Path is {Count:>2})return 0;
        return m.Kind switch{
            "line" or "arrow"=>1,"rect" when s.Radius==0=>2,"ellipse"=>3,"image" when m.Picture!=null=>5,
            "text" when !m.Solid=>6,"pen" or "polyline" or "polygon" when m.Path is { Count:>=2 }=>8,
            "step" when s.Badge==0=>11,_=>0
        };
    }
    internal int PictureSubstitutions=>marks.Count(m=>VectorKind(m)==0);
    DrawingGroup ObjectDrawing(Mark mark)
    {
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open())DrawMark(dc,mark);
        return drawing;
    }
    static bool TryLayer(DrawingGroup drawing,ref long budget,out CaptureShape? layer)
    {
        layer=null;
        var b=drawing.Bounds;
        if(b.IsEmpty)throw CaptureFile.Bad("空图层无法导出，请保存棱镜工程");
        int x=checked((int)Math.Floor(b.Left))-1,y=checked((int)Math.Floor(b.Top))-1;
        int w=checked((int)Math.Ceiling(b.Right)-x+1),h=checked((int)Math.Ceiling(b.Bottom)-y+1);
        if(w<1||h<1||w>32766||h>32766||(long)w*h>budget)return false;
        budget-=(long)w*h;
        var picture=Raster(w,h,dc=>{dc.PushTransform(new TranslateTransform(-x,-y));dc.DrawDrawing(drawing);dc.Pop();});
        layer=new CaptureShape{Kind=5,A=new(x,y),B=new(x+w,y+h),Picture=picture,Width=0};
        return true;
    }
    CaptureShape PictureShape(Mark mark,ref long budget)
    {
        // Retain each object as a separate, movable layer.
        if(TryLayer(ObjectDrawing(mark),ref budget,out var layer))return layer!;
        throw CaptureFile.Bad("图层过大");
    }
    internal CaptureFile Exchange(bool retain=false,bool keepSource=false,bool writeText=false)
    {
        if(retain&&keepSource)throw CaptureFile.Bad("请选择一种编辑信息。");
        var layers=new List<CaptureShape>();
        long budget=CaptureFile.MaxImagePixels-(long)W*H;
        if(marks.Count>CaptureFile.MaxShapes)throw CaptureFile.Bad("标注过多");
        foreach(var mark in marks){
            if(keepSource&&mark.Origin is {} original&&original.TryOffset(mark,out var movement,out var changes)){
                layers.Add(new CaptureShape{
                    Kind=original.Record.Kind,Reuse=original.Record,Shift=movement,Changes=changes,
                    Picture=mark.Picture==null?null:Images.ForWorker(mark.Picture)});
                continue;
            }
            if(writeText&&NativeTextLayer(mark) is {} rich){layers.Add(rich);continue;}
            var s=mark.Style;
            int kind=VectorKind(mark);
            if(kind==0){layers.Add(PictureShape(mark,ref budget));continue;}
            var color=s.SeparateColors?s.Border:mark.Ink;
            var back=s.SeparateColors?s.Background:mark.Ink;
            if(kind==11&&!s.SeparateColors)color=((SolidColorBrush)Contrast(Brush(mark.Ink))).Color.ToString();
            int head=mark.Kind=="arrow"?1:s.Head;
            layers.Add(new CaptureShape{
                Kind=(byte)kind,A=mark.A,B=mark.B,Width=(int)Math.Round(mark.Line),Alpha=(int)Math.Round(mark.Alpha*255),
                Solid=mark.Solid,Stroke=kind==6&&s.SeparateColors?s.Fore:color,Fill=back,Dash=s.Dash,AtStart=head is 2 or 3,AtEnd=head is 1 or 3,
                Closed=mark.Kind=="polygon"||s.Closed,Points=mark.Path?.ToList(),Picture=mark.Picture==null?null:Images.ForWorker(mark.Picture),
                Shadow=s.Shadow,ShadowX=s.ShadeX??s.Depth,ShadowY=s.Depth,ShadowOpacity=s.ShadowStrength,ShadowBlur=s.ShadowBlur,
                Text=mark.Text,Size=(int)Math.Round(mark.Size),Font=mark.Font,Bold=mark.Bold,Italic=s.Italic,Strike=s.Strike,Underline=s.Underline
            });
        }
        bool keep=retain&&layers.Count>0;
        return new CaptureFile(Images.ForWorker(source),layers){WritePacket=keep,EditPacket=keep?RetainMarks():null};
    }
}

internal sealed partial class Desk
{
    internal static bool IsSourceFile(string? path,string? other)=>path!=null&&other!=null&&
        Path.GetFullPath(path).Equals(Path.GetFullPath(other),StringComparison.OrdinalIgnoreCase);
    internal static string CaptureCopyName(string name,string extension)
    {
        string parent=Path.GetDirectoryName(Path.GetFullPath(name))!;
        string stem=Path.GetFileNameWithoutExtension(name);
        string copy=Path.Combine(parent,stem+"."+extension);
        for(int n=2;File.Exists(copy)||Directory.Exists(copy)||IsSourceFile(copy,name);n++)copy=Path.Combine(parent,stem+"_"+n+"."+extension);
        return copy;
    }
    internal static void SaveInterchange(Document doc,string path,bool retain=false,bool keepSource=false,bool writeText=false)
    {
        if(IsSourceFile(doc.Path,path))throw new IOException("当前工程按只读方式导入，请另存副本。");
        doc.Editor.Exchange(retain,keepSource,writeText).Save(path);
    }
    Artboard ReadInterchange(string file,out string caption)
    {
        try{
            var capture=CaptureFile.Open(file);var board=Artboard.FromCapture(capture);
            caption="   ·  FSC "+capture.Objects.Count+" 对象  ·  导入副本";
            if(board.RestoredEdits)caption+="   ·  已恢复编辑信息";
            if(board.IgnoredEdits&&!App.Testing)Warn("棱镜编辑信息已失效，已使用文件中现有的图层。");
            if(board.ConvertedCount!=0&&!App.Testing)Warn($"已导入 {capture.Objects.Count} 个对象，其中 {board.ConvertedCount} 个使用相近样式。请核对文字布局、特殊效果和字体，再另存工程。");
            return board;
        }catch(Exception error)when(!App.Testing&&error is InvalidDataException or EndOfStreamException or NotSupportedException){
            if(MessageBox.Show(this,error.Message+"\n标注未载入。是否只读取未加标注的 PNG 底图？", "读取工程",
                MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
                throw new OperationCanceledException();
            caption="   ·  仅底图  ·  导入副本";
            return new Artboard(CaptureFile.Open(file,true).Background);
        }
    }
    internal static CheckBox EditingChoice(bool enabled)
    {
        var box=new CheckBox{Name="KeepPrismMarks",IsChecked=false,IsEnabled=enabled,
            Content="保留棱镜编辑信息（含原图层）",ToolTip="可在棱镜中继续编辑特殊标注。其他程序可能移除此信息。"};
        return box;
    }
    internal void ExportInterchange()
    {
        if(Current is not {} doc)return;
        var card=Col().Space(24,20,24,20);
        var viewport=new ScrollViewer{Content=card,MaxHeight=Math.Max(270,SystemParameters.WorkArea.Height-80),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var win=Dialog(this,"兼容工程副本",Math.Min(544,Math.Max(366,SystemParameters.WorkArea.Width-36)),viewport);
        card.Children.Add(T("FSC / FSCX",21,Ink,true));
        void Note(string text){var note=T(text,13,Muted);note.TextWrapping=TextWrapping.Wrap;card.Children.Add(note.Space(0,10));}
        Note("导出当前页，保留独立对象。特殊外观转换为可移动的透明图片层。");
        Note("实验性互通。已按本机 11.3 文件结构校验，原版应用回读仍待验证。建议同时保留棱镜工程。");
        Note("请留意，工程包含未遮挡的原始底图。交付脱敏图片请导出 PNG。");
        var keep=EditingChoice(doc.Editor.HasMarks);
        card.Children.Add(keep.Space(0,12));
        var native=new CheckBox{Name="ReuseSourceRecords",IsChecked=false,Content="沿用原始对象的兼容字段"};
        var board=doc.Editor;
        int converted=board.PictureSubstitutions,original=board.OriginalObjectCount,reusable=board.ReusableObjectCount;
        if(original>0){
            var details=Col();
            native.IsEnabled=reusable>0;
            details.Children.Add(native);
            var help=T("保留原始 IEVB 字段与批注，更新整像素位移和兼容的外观属性。其他对象会重新生成。",12.5,Muted);
            help.TextWrapping=TextWrapping.Wrap;
            details.Children.Add(help.Space(0,6));
            var detail=new TextBlock{Name="NativeCount",FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=B(Teal),
                Text=UiLanguage.Text("可沿用的标注")+"   "+reusable+" / "+original};
            details.Children.Add(detail.Space(0,8));
            int adjusted=board.AdjustedObjectCount;
            if(adjusted>0)details.Children.Add(T(UiLanguage.Text("其中更新外观")+"   "+adjusted,12,Muted).Space(0,3));
            card.Children.Add(Box(details,"#EBF5F2",8,12,false).Space(0,12));
        }
        int editable=board.EligibleText(false),editableAfterReuse=board.EligibleText(true);
        var rich=new CheckBox{Name="NativeText",IsChecked=false,Content="导出可编辑的分段文字（实验性）"};
        if(editable>0){
            card.Children.Add(rich.Space(0,12));
            Note("仅对兼容的文字生效。字体、换行与外观请在接收端核对。");
        }
        var layers=T("",13,Teal);layers.Name="PictureCount";
        void UpdateCount(){
            bool reuse=native.IsChecked==true;
            int eligible=reuse?editableAfterReuse:editable;
            rich.IsEnabled=eligible>0;
            int pictures=(reuse?board.RebuiltSubstitutions:converted)-(rich.IsChecked==true?eligible:0);
            layers.Text=UiLanguage.Text("图片层转换")+"  "+pictures;
        }
        rich.Checked+=(_,_)=>UpdateCount();rich.Unchecked+=(_,_)=>UpdateCount();
        native.Checked+=(_,_)=>{keep.IsChecked=false;UpdateCount();};
        native.Unchecked+=(_,_)=>UpdateCount();
        keep.Checked+=(_,_)=>native.IsChecked=false;
        UpdateCount();
        var select=new ComboBox{Name="ExchangeType",ItemsSource=new[]{"FSC   (*.fsc)","FSCX   (*.fscx)"},SelectedIndex=P.CompanionType=="fscx"?1:0,Width=160};
        card.Children.Add(Row(select,layers.Space(14)).Space(0,16));
        var actions=Row(Btn("取消",win.Close),Btn("导出工程副本…",()=>win.DialogResult=true,"primary").Space(8));
        actions.HorizontalAlignment=HorizontalAlignment.Right;card.Children.Add(actions.Space(0,18));
        if(win.ShowDialog()!=true)return;
        string ext=select.SelectedIndex==1?"fscx":"fsc";
        var name=CaptureCopyName(doc.Path??Path.Combine(Folder,doc.Title),ext);
        var dlg=new SaveFileDialog{InitialDirectory=Path.GetDirectoryName(name),FileName=Path.GetFileName(name),
            AddExtension=true,DefaultExt="."+ext,Filter=ext.ToUpperInvariant()+"|*."+ext};
        if(!ChooseDocumentTarget(dlg))return;
        try{SaveInterchange(doc,dlg.FileName,keep.IsChecked==true,native.IsChecked==true,rich.IsEnabled&&rich.IsChecked==true);app.Remember(dlg.FileName);app.Notify("已另存工程副本  "+Path.GetFileName(dlg.FileName));}
        catch(Exception e){Warn(e.GetBaseException().Message);}
    }
}
