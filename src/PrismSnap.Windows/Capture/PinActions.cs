using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Threading;
using System.Globalization;

namespace PrismSnap;
internal sealed class PinProfile
{
    public bool LockZoom{get;set;}
    public bool ShowZoom{get;set;}=true;
    public bool ShowClose{get;set;}=true;
    public bool AutoDraw{get;set;}
    public bool AutoHide{get;set;}
    public bool AutoArrange{get;set;}
    public bool ConfirmClose{get;set;}
    public bool ConfirmAll{get;set;}=true;
    public bool Dashed{get;set;}
    public bool WhiteEdge{get;set;}
    public bool FlatTip{get;set;}
    public bool Shadow{get;set;}
    public int DoubleClick{get;set;}=0;
    public int Enter{get;set;}=2;
    public int Escape{get;set;}=6;
    public int Space{get;set;}=1;
    public string Family{get;set;}="Microsoft YaHei UI";
    public int Size{get;set;}=18;
    public bool Bold{get;set;}=true;
    public bool Italic{get;set;}
    public string Title{get;set;}="";
    internal static readonly string[] Choices={"实际像素","顶部收起 / 展开","复制","复制并关闭","保存并关闭","发送到编辑器","关闭","开始绘图","文字识别","不操作"};
}
public sealed partial class Pinned
{
    internal static PinProfile Defaults=new();
    internal static Action<BitmapSource>? RecognizeImage {get;set;}
    internal static Action? Options {get;set;}
    internal static Action? PasteNew {get;set;}
    internal static Action? NewCapture {get;set;}
    private bool lockZoom,folded,saved,dirty,allowClose;
    private double beforeFold;
    private readonly DispatcherTimer hideTimer=new(){Interval=TimeSpan.FromMilliseconds(600)};
    private readonly Border selectionBox=new(){BorderBrush=Brushes.White,BorderThickness=new Thickness(1),Background=ColorBrush("#3365ADFD"),Visibility=Visibility.Collapsed,IsHitTestVisible=false};
    private Rect selectedArea=Rect.Empty;
    private Point? selectStart;
    private bool ctrlPen;
    private readonly Stack<Rect> crops=new();
    private readonly Stack<Rect> cropRedo=new();
    private Func<string,string>? AskLabel{get;set;}
    private Func<string,MessageBoxButton,MessageBoxResult>? Ask{get;set;}
    private MessageBoxResult AskUser(string message,string caption,MessageBoxButton buttons)=>
        Ask?.Invoke(message,buttons)??MessageBox.Show(this,message,caption,buttons);
    static Pinned[] Pins()=>Application.Current?.Windows.OfType<Pinned>().ToArray()??Array.Empty<Pinned>();
    internal static void ArrangePins(bool autoHide=false)
    {
        var pins=Pins();if(pins.Length==0)return;
        var work=DisplayArea.For(pins.FirstOrDefault(p=>p.IsActive)??pins[0]);double x=work.Left+6,y=work.Top,maxH=0;
        foreach(var p in pins)
        {
            if(x+p.Width>work.Right&&x>work.Left+6){x=work.Left+6;y+=maxH+8;maxH=0;}
            p.UnfoldPin();p.Left=x;p.Top=Math.Max(work.Top,Math.Min(y,work.Bottom-32));x+=p.Width+8;maxH=Math.Max(maxH,p.Height);
            if(autoHide)p.FoldPin();
        }
    }
    private void FoldPin()
    {
        if(folded)return;beforeFold=Top;folded=true;
        var work=DisplayArea.For(this);Top=work.Top-Height+Math.Min(15,Height);
        Left=Math.Clamp(Left,work.Left,Math.Max(work.Left,work.Right-36));
    }
    private void UnfoldPin()
    {
        if(!folded)return;folded=false;
        Top=Math.Max(DisplayArea.For(this).Top,beforeFold);
    }
    private void SetupPin(Button close)
    {
        closeButton=close;
        panel.Children.Add(selectionBox);lockZoom=Defaults.LockZoom;
        if(!Defaults.ShowClose)close.Visibility=Visibility.Collapsed;
        if(Content is Border b&&Defaults.WhiteEdge)b.BorderBrush=Brushes.White;
        if(Defaults.Title.Length>0)Title=Defaults.Title;
        Loaded+=(_,_)=>{if(Defaults.AutoArrange)ArrangePins();if(Defaults.AutoDraw)Choose(Tool.Pen);};
        MouseEnter+=(_,_)=>{hideTimer.Stop();UnfoldPin();};
        MouseLeave+=(_,_)=>{if(Defaults.AutoHide&&Top<=DisplayArea.For(this).Top+24)hideTimer.Start();};
        hideTimer.Tick+=(_,_)=>{hideTimer.Stop();if(!IsMouseOver&&drawing==null&&IsVisible&&OwnedWindows.Count==0)FoldPin();};
        Closed+=(_,_)=>hideTimer.Stop();
        Closing+=(_,e)=>{if(!allowClose&&!ApproveClose())e.Cancel=true;};
    }
    private bool ApproveClose()
    {
        if(!dirty||saved||!Defaults.ConfirmClose)return true;
        var res=AskUser("保存贴图中的修改吗？",Title,MessageBoxButton.YesNoCancel);
        return res==MessageBoxResult.No||res==MessageBoxResult.Yes&&TrySave();
    }
    internal static bool CanExit()=>Pins().All(item=>item.ApproveClose());
    internal static void ClosingApplication()
    {
        foreach(var item in Pins())item.allowClose=true;
    }
    private Button? closeButton;
    internal void UpdateOptions()
    {
        lockZoom=Defaults.LockZoom;
        if(closeButton!=null)closeButton.Visibility=Defaults.ShowClose?Visibility.Visible:Visibility.Collapsed;
        if(Content is Border b)b.BorderBrush=Defaults.WhiteEdge?Brushes.White:Teal;
        Title=Defaults.Title==""?$"棱镜贴图  ·  {image.PixelWidth} × {image.PixelHeight}":Defaults.Title;
    }
    private bool TrySave(bool saveAs=false)
    {
        try{
            var bitmap=Snapshot();
            if(!saveAs&&outputPath!=null&&File.Exists(outputPath)&&WritePinFile!=null){
                if(AskUser("将修改写回 "+Path.GetFileName(outputPath)+"？","保存贴图",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return false;
                WritePinFile(outputPath,bitmap);
            }else if(SavePinFile!=null){var chosen=SavePinFile(this,bitmap);if(string.IsNullOrEmpty(chosen))return false;outputPath=chosen;}
            else save(bitmap);
            saved=true;Flash("贴图已保存");return true;
        }catch(Exception ex){Flash(ex.GetBaseException().Message);return false;}
    }
    private void ActionFor(int action)
    {
        switch(action)
        {
            case 0:Zoom(1/Dpi,mid);break;
            case 1:if(folded)UnfoldPin();else FoldPin();break;
            case 2:Send(copy);break;
            case 3:try{copy(Snapshot());allowClose=true;Close();}catch(Exception ex){Flash(ex.Message);}break;
            case 4:if(TrySave())Close();break;
            case 5:Send(edit);break;
            case 6:Close();break;
            case 7:Choose(Tool.Pen);break;
            case 8:RecognizeImage?.Invoke(Snapshot());break;
        }
    }
    private void CyclePin(int n)
    {
        var all=Pins();if(all.Length==0)return;int next=(Array.IndexOf(all,this)+n+all.Length)%all.Length;
        all[next].UnfoldPin();if(all[next].IsVisible)all[next].Activate();
    }
    private void SelectRegion(Point p)
    {
        if(selectStart is not {} start)return;
        var box=Rect.Intersect(canvas,new Rect(start,p));
        if(box.Width<1||box.Height<1){ClearSelection();return;}
        double l=Math.Max(canvas.Left,Math.Floor(box.Left)),t=Math.Max(canvas.Top,Math.Floor(box.Top));
        selectedArea=new Rect(l,t,Math.Min(canvas.Right,Math.Ceiling(box.Right))-l,Math.Min(canvas.Bottom,Math.Ceiling(box.Bottom))-t);
        double sx=preview.Width/canvas.Width,sy=preview.Height/canvas.Height;
        Canvas.SetLeft(selectionBox,(l-canvas.Left)*sx);Canvas.SetTop(selectionBox,(t-canvas.Top)*sy);
        selectionBox.Width=selectedArea.Width*sx;selectionBox.Height=selectedArea.Height*sy;selectionBox.Visibility=Visibility.Visible;
        Flash($"{selectedArea.Width} × {selectedArea.Height} px");
    }
    private void ClearSelection(){selectedArea=Rect.Empty;selectionBox.Visibility=Visibility.Collapsed;}
    private BitmapSource SelectionImage()
    {
        var img=Snapshot();if(selectedArea.IsEmpty)return img;
        var part=new CroppedBitmap(img,new Int32Rect((int)(selectedArea.X-canvas.X),(int)(selectedArea.Y-canvas.Y),(int)selectedArea.Width,(int)selectedArea.Height));
        part.Freeze();return part;
    }
    private void CropPin()
    {
        if(selectedArea.IsEmpty)return;
        crops.Push(canvas);cropRedo.Clear();Left+=(selectedArea.Left-canvas.Left)*zoom;Top+=(selectedArea.Top-canvas.Top)*zoom;
        canvas=selectedArea;ClearSelection();dirty=true;saved=false;Zoom(zoom,default,true);UpdateDrawing();Choose(Tool.Drag);
    }
    private void RestoreCrop(bool redo)
    {
        var from=redo?cropRedo:crops;var to=redo?crops:cropRedo;
        if(!from.TryPop(out var previous))return;
        to.Push(canvas);canvas=previous;dirty=true;saved=false;ClearSelection();Zoom(zoom,default,true);UpdateDrawing();
    }
    private void PinMenu(ContextMenu menu)
    {
        MenuItem Add(ItemsControl parent,string title,Action? action=null,string key="",bool check=false)
        {
            var item=new MenuItem{Header=title,InputGestureText=key,IsChecked=check};
            if(action!=null)item.Click+=(_,_)=>action();parent.Items.Add(item);return item;
        }
        if(!selectedArea.IsEmpty){
            Add(menu,"复制选区",()=>copy(SelectionImage()));Add(menu,"保存选区…",()=>save(SelectionImage()));
            Add(menu,"裁剪到选区",CropPin,"Enter");Add(menu,"取消选择",ClearSelection,"Esc");
        }
        Add(menu,"选择区域",()=>Choose(Tool.Select),"C");
        if(RecognizeImage!=null)Add(menu,"提取文字",()=>RecognizeImage(SelectionImage()),"F4");
        if(PasteNew!=null)Add(menu,"从剪贴板新建贴图",PasteNew,"Ctrl+V");
        if(NewCapture!=null)Add(menu,"重新截图贴屏",NewCapture,"Q");
        var more=Add(menu,"绘图扩展");
        foreach(var entry in new[]{(Tool.Ellipse,"椭圆","O"),(Tool.Highlight,"荧光区域","H"),(Tool.Marker,"荧光笔","F"),(Tool.Mosaic,"马赛克","B"),(Tool.Blur,"柔化模糊","U")})
            Add(more,entry.Item2,()=>Choose(entry.Item1),entry.Item3,tool==entry.Item1);
        Add(more,"虚线描边",()=>Defaults.Dashed=!Defaults.Dashed,"",Defaults.Dashed);
        Add(more,"荧光笔平头",()=>Defaults.FlatTip=!Defaults.FlatTip,"",Defaults.FlatTip);
        Add(more,"自选颜色…",()=>{
            using var dialog=new System.Windows.Forms.ColorDialog{FullOpen=true};
            if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK)ink=ColorBrush($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
        });
        var images=Add(menu,"贴图窗口");
        Add(images,"上一张",()=>CyclePin(-1),"PageUp");Add(images,"下一张",()=>CyclePin(1),"PageDown");
        Add(images,"收起到顶部",FoldPin);Add(images,"全部贴顶排列",()=>ArrangePins());Add(images,"全部收起到顶部",()=>ArrangePins(true));
        Add(images,"关闭全部贴图",()=>{
            if(Defaults.ConfirmAll&&AskUser("确认关闭所有贴图吗？","贴图窗口",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            foreach(var p in Pins()){p.Close();if(Pins().Contains(p))break;}
        });
        Add(menu,"锁定缩放",()=>lockZoom=!lockZoom,"L",lockZoom);
        if(crops.Count>0)Add(menu,"撤销裁剪",()=>RestoreCrop(false),"Ctrl+Shift+Z");
        if(cropRedo.Count>0)Add(menu,"恢复裁剪",()=>RestoreCrop(true),"Ctrl+Shift+Y");
        if(Options!=null)Add(menu,"贴图选项…",Options);
        menu.Items.Add(new Separator());
    }
    static BitmapSource Redact(BitmapSource src,Rect rect,bool pixels)
    {
        var box=Int32Rect.Empty;
        int x=(int)rect.Left,y=(int)rect.Top;
        box=new Int32Rect(x,y,Math.Min(src.PixelWidth-x,(int)Math.Ceiling(rect.Right)-x),Math.Min(src.PixelHeight-y,(int)Math.Ceiling(rect.Bottom)-y));
        BitmapSource crop=new CroppedBitmap(src,box);var bgra=new FormatConvertedBitmap(crop,PixelFormats.Bgra32,null,0);
        int w=box.Width,h=box.Height;var data=new byte[w*h*4];bgra.CopyPixels(data,w*4,0);
        if(pixels)
        {
            const int step=13;
            for(int top=0;top<h;top+=step)for(int left=0;left<w;left+=step)
            {
                int ymax=Math.Min(h,top+step),xmax=Math.Min(w,left+step);
                for(int k=0;k<4;k++){
                    int total=0;
                    for(int v=top;v<ymax;v++)for(int u=left;u<xmax;u++)total+=data[(v*w+u)*4+k];
                    byte mean=(byte)(total/((ymax-top)*(xmax-left)));
                    for(int v=top;v<ymax;v++)for(int u=left;u<xmax;u++)data[(v*w+u)*4+k]=mean;
                }
            }
        }
        else
        {
            var scratch=new byte[data.Length];
            for(int pass=0;pass<4;pass++){
                bool rows=pass%2==0;
                int parts=rows?h:w,len=rows?w:h;
                int step=rows?4:w*4,offset=rows?w*4:4;
                int radius=Math.Min(7,len-1);
                for(int i=0;i<parts;i++)for(int k=0;k<4;k++){
                    int start=i*offset+k,sum=0;
                    for(int j=-radius;j<=radius;j++)sum+=data[start+Math.Max(0,j)*step];
                    for(int j=0;j<len;j++){
                        scratch[start+j*step]=(byte)(sum/(2*radius+1));
                        sum+=data[start+Math.Min(len-1,j+radius+1)*step]-data[start+Math.Max(0,j-radius)*step];
                    }
                }
                (data,scratch)=(scratch,data);
            }
        }
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,data,w*4);result.Freeze();return result;
    }
    private void BakePatch(Mark m)
    {
        var box=Rect.Intersect(canvas,new Rect(m.Points[0],m.Points[^1]));
        if(box.IsEmpty||box.Width<1||box.Height<1){marks.Remove(m);return;}
        marks.Remove(m);var source=Snapshot();marks.Add(m);
        box.Offset(-canvas.X,-canvas.Y);
        m.Patch=Redact(source,box,m.Kind==Tool.Mosaic);box.Offset(canvas.X,canvas.Y);m.Painted=box;
    }
    internal static void CheckPins(BitmapSource input,string file)
    {
        using var writer=new StreamWriter(file){AutoFlush=true};
        void Test(string name,bool pass,string note){writer.WriteLine($"pin.{name}\t{(pass?"PASS":"FAIL")}\t{note}");if(!pass)throw new InvalidDataException(note);}
        var pin=new Pinned(input,_=>{},_=>{},_=>{});
        pin.Left=10;pin.Top=10;
        pin.selectStart=new Point(18,20);pin.SelectRegion(new Point(148,99));
        Test("select",pin.SelectionImage().PixelWidth==130&&pin.SelectionImage().PixelHeight==79,"贴图选区取样");
        pin.CropPin();Test("crop",pin.Snapshot().PixelWidth==130,"裁剪后新宽度");
        pin.RestoreCrop(false);Test("undoCrop",pin.Snapshot().PixelWidth==input.PixelWidth,"撤销裁剪恢复原图");
        static byte[] Pixels(BitmapSource image){var bytes=new byte[image.PixelWidth*image.PixelHeight*4];new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(bytes,image.PixelWidth*4,0);return bytes;}
        foreach(var id in new[]{Tool.Arrow,Tool.Highlight,Tool.Ellipse,Tool.Marker,Tool.Mosaic,Tool.Blur,Tool.Number,Tool.Text,Tool.Rect,Tool.Pen}){
            var a=Pixels(pin.Snapshot());
            var m=new Mark(id,Brushes.OrangeRed,3,new(){new Point(35,20),new Point(210,87)},"3");
            pin.marks.Add(m);if(id is Tool.Mosaic or Tool.Blur)pin.BakePatch(m);
            Test(id.ToString(),!a.SequenceEqual(Pixels(pin.Snapshot())),"贴图标注影响预期区域");
            pin.Undo();Test("undo."+id,a.SequenceEqual(Pixels(pin.Snapshot())),"撤销恢复像素");
        }
        pin.ObjectProof(Test,Pixels);pin.StyleProof(Test,Pixels);
        pin.Close();
        WindowProof(input,Test,Pixels);GroupProof(input,file,Test,Pixels);
    }
}
