using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class OcrStudio
{
    internal bool IsRecognizing=>text.IsReadOnly;
}
public partial class Artboard
{
    internal static async Task FileCommands(App app,string root,Action<Window,string,int,int> view)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"drawout")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"menu.tsv")){AutoFlush=true};
        void Test(string id,bool ok,string note){
            log.WriteLine($"drawout.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        var old=app.P;var chooser=app.ImagePath;
        var pick=Snip.PickColorSource;
        var copy=Images.LocalClipboard;
        app.P=new(){Folder=dir,AdvancedSave=false,Format="png",Trim=new EdgePlan{Shadow=false,Outline=true,Thickness=3}};
        var input=Images.Draw(648,208,d=>{
            d.DrawText(new FormattedText("PrismSnap  12345",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),48,Brushes.Black,1),new Point(31,100));
            d.DrawRectangle(Brushes.OrangeRed,null,new Rect(47,21,417,37));
        },Brushes.White);
        var source=new Artboard(input);
        var original=source.Render();
        var win=new DrawingSession(null,source,app.P);
        try{
            win.Show();win.UpdateLayout();
            var board=win.Draft;var initial=board.Render();
            void Command(string cmd)=>win.FileMenu().RunItem(cmd);
            foreach(var context in new[]{"image","movie"}){
                var target=context=="movie"?NewMovieBoard(original,null):board;
                bool hit=false;
                Modal(()=>hit=target.DrawingKeys(Key.C,ModifierKeys.Alt),d=>{
                    var hex=App.UiTree(d).OfType<TextBox>().Single();
                    hex.Text="#12786C";d.Press("应用颜色");
                });
                Test("hotInk."+context,hit&&target.ink=="#12786C","Alt+C 实际打开颜色选择并应用到画笔");
                if(context=="movie")Test("movieBlock",!target.DrawingKeys(Key.K,ModifierKeys.Alt),"视频注释层保持帧大小，跳过图像扩边");
            }
            Test("unchanged",!board.DrawingKeys(Key.K,ModifierKeys.Control|ModifierKeys.Alt)&&Same(board.Render(),initial),"其他修饰组合不会误触扩展画布");
            board.area=new Rect(10,12,257,76);var piece=board.SelectionOrAll();
            var file=Path.Combine(dir,"choice.png");
            app.ImagePath=d=>{d.FileName=file;return true;};
            Command("另存图像…");
            Test("save",piece.PixelWidth==257&&piece.PixelHeight==76&&Same(piece,Images.Load(file)),"菜单另存严格按 257×76 选区输出");
            Command("复制图像");
            Test("copy",Images.Paste() is {} clip&&Same(piece,clip),"复制得到相同选区");
            Command("屏幕贴图");
            var pin=app.Windows.OfType<Pinned>().Single(x=>x.IsVisible);
            try{Test("pin",Same(piece,pin.Snapshot()),"屏幕贴图尺寸和颜色与选区相同");}finally{pin.Close();}
            Modal(()=>Command("打印…"),d=>{
                Test("print",d.Title.Contains("打印预览")&&App.UiTree(d).OfType<Image>().Any(x=>x.Source is DrawingImage b&&b.Width>100&&b.Drawing!=null),"从绘图选区进入打印预览并实际渲染，未提交打印机");
            });
            board.ClearPick();Command("文字识别…");
            var reader=app.Windows.OfType<OcrStudio>().Single(x=>x.Owner==win);
            try{
                for(int i=0;i<400&&reader.IsRecognizing;i++)await Task.Delay(50);
                Test("ocr",reader.Result.Replace(" ","").Contains("12345"),"绘图窗口直接打开识别并读回数字 12345");
            }finally{reader.Close();}
            foreach(bool vertical in new[]{false,true}){
                string id=vertical?"column":"row";
                foreach(bool add in new[]{true,false}){
                    string cmd=(add?"插入":"移除")+(vertical?"垂直":"水平")+"长条…";
                    Modal(()=>Command(cmd),d=>{
                        var boxes=App.UiTree(d).OfType<TextBox>().ToArray();
                        boxes[0].Text="21";boxes[1].Text="12";d.Press(add?"插入":"移除");
                    });
                    var value=board.Render();
                    if(add){
                        var insert=vertical?new Int32Rect(21,0,12,208):new Int32Rect(0,21,648,12);
                        Test(id+".insert",value.PixelWidth==(vertical?660:648)&&value.PixelHeight==(vertical?208:220)&&Bytes(new CroppedBitmap(value,insert)).All(b=>b==255),"指定位置插入 12 像素白色长条");
                    }else Test(id+".remove",Same(value,initial),"原位移除后逐像素恢复");
                }
            }
            int calls=0;
            Snip.PickColorSource=()=>{calls++;return CaptureOverlay.FixtureColor();};
            bool extended=false;
            Modal(()=>extended=board.DrawingKeys(Key.K,ModifierKeys.Alt),d=>{
                var edge=App.UiTree(d).OfType<CheckBox>().Single(x=>Equals(x.Content,"扩展前应用边缘效果"));
                edge.IsChecked=true;edge.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                d.Press("屏幕取色");d.UpdateLayout();
                var shades=App.UiTree(d).OfType<ComboBox>().Single();
                Test("hex",Equals(shades.SelectedValue,"#148261"),"背景列表显示已拾取的十六进制颜色");
                shades.SelectedIndex=0;shades.SelectedIndex=4;
                view(d,"edge-fill",(int)Math.Ceiling(d.ActualWidth),(int)Math.Ceiling(d.ActualHeight));
                d.Press("应用");
            });
            Test("hotExtend",extended,"Alt+K 进入扩展画布，完成取色后提交");
            var enlarged=board.Render();var bytes=Bytes(enlarged);
            Test("eyedropper",calls==1&&bytes.Take(4).SequenceEqual(new byte[]{0x61,0x82,0x14,255}),"取色覆盖层采样的颜色出现在左上角");
            var expected=Expand(TrimImage(initial,app.P.Trim),16,16,16,16,Color.FromRgb(0x14,0x82,0x61));
            Test("border",Same(enlarged,expected)&&enlarged.PixelWidth>680,"先应用 3 像素边框，再扩展四侧，检查全部像素");
            board.Run("undo");Test("undo",Same(board.Render(),initial),"扩边与边框整体撤销");
            Test("isolate",Same(original,source.Render())&&win.IsVisible,"绘图工具原稿与草稿互相独立");
        }finally{
            win.Close();app.ImagePath=chooser;Snip.PickColorSource=pick;Images.LocalClipboard=copy;app.P=old;
        }
    }
}
