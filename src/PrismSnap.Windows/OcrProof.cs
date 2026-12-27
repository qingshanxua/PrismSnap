using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrismSnap;

internal sealed partial class OcrStudio
{
    internal static async Task VerifyLocations(App app,string root,Action<Window,string,int,int> view)
    {
        if(!App.Testing)throw new InvalidOperationException();
        string folder=Directory.CreateDirectory(Path.Combine(root,"reading")).FullName;
        void Test(string id,bool ok,string note){
            File.AppendAllText(Path.Combine(folder,"reading.tsv"),"read."+id+"\t"+(ok?"PASS":"FAIL")+"\t"+note+"\n");
            if(!ok)throw new InvalidDataException(note);
        }
        static void Put(DrawingContext context,string label,double x,double y,double size=38,Brush? paint=null)
        {
            var text=new FormattedText(label,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),size,paint??Brushes.Black,1);
            context.DrawText(text,new(x-text.Width/2,y-text.Height/2));
        }
        static string Compact(string v)=>Regex.Replace(v,@"\s+","");
        void Export(string key,BitmapSource input,OcrReading doc)
        {
            Images.Save(Path.Combine(folder,key+".png"),input);
            var evidence=new{
                doc.Text,doc.Joined,doc.Tiles,doc.Language,
                words=doc.Words.Select(w=>new{w.Text,w.Start,w.FlatStart,x=w.Bounds.X,y=w.Bounds.Y,w=w.Bounds.Width,h=w.Bounds.Height})};
            File.WriteAllText(Path.Combine(folder,key+".json"),JsonSerializer.Serialize(evidence));
        }
        var old=app.P;
        var board=Images.Draw(720,272,d=>{
            Put(d,"棱镜截图   2026",360,53);
            Put(d,"PrismSnap   12345",360,136);
            Put(d,"区域选择   67890",360,219);
        },Brushes.White);
        app.P=new Preferences{KeepBreaks=true,AutoCopyText=false,RecognitionDetail=0,RecognitionLanguage="",StackReading=false};
        var w=new OcrStudio(app,null,board);
        try{
            w.Show();await w.ReadText();w.UpdateLayout();
            var data=w.reading;
            Export("links",board,data);
            Test("language",Compact(data.Text).Contains("12345")&&Compact(data.Text).Contains("67890")&&
                (!data.Language.StartsWith("zh")||Compact(data.Text).Contains("棱镜截图")),"系统识别中文、英文和数字测试卡，语言 "+data.Language);
            Test("offset",data.Words.Length>=4&&data.Words.All(word=>data.Text.Substring(word.Start,word.Text.Length)==word.Text&&
                data.Joined.Substring(word.FlatStart,word.Text.Length)==word.Text),"逐词核对换行正文和单行正文中的位置");
            w.query.Text="12345";w.Find(false);
            Test("find",w.text.SelectedText=="12345"&&w.matches.Boxes.Length>0&&
                w.matches.Boxes.All(box=>Math.Abs((box.Top+box.Bottom)/2-w.image.Height/2)<.13*w.image.Height),
                "搜索数字，原图在第二行对应词组上绘制标记");
            await Dispatcher.Yield(DispatcherPriority.Background);
            view(w,"ocr-locate",(int)Math.Ceiling(((FrameworkElement)w.Content).ActualWidth+36),(int)Math.Ceiling(((FrameworkElement)w.Content).ActualHeight+30));
            var target=data.Locate(data.Text,data.Text.IndexOf("67890",StringComparison.Ordinal),5).First();
            var center=new Point(target.Bounds.Left+target.Bounds.Width/2,target.Bounds.Top+target.Bounds.Height/2);
            foreach(double factor in new[]{.5,1,2.5}){
                w.Zoom(factor);w.UpdateLayout();w.text.Select(0,0);
                Test("image"+(int)(10*factor),w.SelectFromImage(new(center.X*factor,center.Y*factor))&&w.text.SelectedText==target.Text&&
                    w.text.SelectionStart==target.Start&&w.matches.Boxes.Length==1,$"以 {factor:0.0} 倍显示原图，点选第三行回填选区");
            }
            w.BreakMode(false);
            Test("joined",w.text.Text==data.Joined&&w.SelectFromImage(new(center.X*2.5,center.Y*2.5))&&
                w.text.SelectionStart==target.FlatStart&&w.text.SelectedText==target.Text,"合并换行后点原图，选中单行正文里的正确位置");
            w.BreakMode(true);w.text.Text="手动校订 12345";w.text.Select(5,5);
            Test("edited",!w.Linked&&w.matches.Boxes.Length==0&&!w.SelectFromImage(new(center.X*2.5,center.Y*2.5)),"手动校订后不再错误映射到原图");
            var work=w.ReadText();
            w.stopReading.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await work;
            Test("cancel",!w.IsRecognizing&&w.text.Text=="手动校订 12345"&&w.pendingRead==null&&w.stopReading.Visibility==Visibility.Collapsed,
                "重新识别过程中按停止，保留手动校订文字并解除只读");
            w.Press("恢复原文");w.Zoom(1);
            Test("restore",w.Linked&&w.SelectFromImage(center)&&w.text.SelectedText==target.Text&&!w.SelectFromImage(new(4,4)),
                "恢复原文后定位恢复，点击空白位置不误选");
        }finally{w.Close();app.P=old;}
        var rectangle=TextLens.Original(new(50,20,60,12),90,new Int32Rect(60,160,200,100),2);
        Test("angle",Math.Abs(rectangle.X-89)<.01&&Math.Abs(rectangle.Y-80)<.01&&Math.Abs(rectangle.Width-6)<.01&&Math.Abs(rectangle.Height-30)<.01,
            "顺时针 90 度、带偏移分块和两倍增强叠加，词框回到原图像素坐标");
        var tilt=Images.Draw(780,300,d=>{
            d.PushTransform(new RotateTransform(9,390,150));Put(d,"54321    12345    67890",390,150,58);d.Pop();
        },Brushes.White);
        var tiltDoc=await TextLens.Scan(tilt);
        Export("tilt",tilt,tiltDoc);
        Test("tilt",Compact(tiltDoc.Text).Contains("543211234567890")&&tiltDoc.Words.First().Bounds.Y<tiltDoc.Words.Last().Bounds.Y,
            "顺时针倾斜 9 度的样本上，用 Windows 返回角度定位三组数字");
        var test=TextLens.Tiles(11520,11520);
        Test("tilePlan",test.Count==25&&test.Sum(t=>t.Own.Width*t.Own.Height)==11520L*11520&&
            test.All(t=>t.Pixels.Width<=2688&&t.Pixels.Height<=2688&&t.Pixels.X>=0&&t.Pixels.Y>=0&&
                t.Pixels.X+t.Pixels.Width<=11520&&t.Pixels.Y+t.Pixels.Height<=11520),
            "11,520 × 11,520 的大图规划 25 块，核心面积之和等于原图，含上下文的单块不超 2,688 × 2,688");
        string[] codes={"12345","23456","34567","45678","56789","67890"};
        var tall=Images.Draw(498,11520,d=>{
            for(int i=0;i<6;i++)Put(d,"屏幕记录   "+codes[i],249,Math.Clamp(i*2304,67,11453));
        },Brushes.White);
        var progress=new List<int>();
        var scroll=await TextLens.Scan(tall,progress:(a,b)=>progress.Add(a));
        Export("tall",tall,scroll);
        Test("tall",scroll.Tiles==5&&progress.SequenceEqual(new[]{1,2,3,4,5})&&Regex.Replace(scroll.Text,@"\D","")==string.Concat(codes),
            "11,520 像素长图，四行文字中心刚好压在分界线，6 组数字按顺序各出现一次");
        var wide=Images.Draw(11520,218,d=>{
            for(int i=1;i<=4;i++){
                Put(d,codes[i-1],2304*i,56,46);
                Put(d,codes[6-i],2304*i,159,46);
            }
        },Brushes.White);
        var banner=await TextLens.Scan(wide);Export("wide",wide,banner);
        foreach(var tile in TextLens.Tiles(wide.PixelWidth,wide.PixelHeight)){
            var diagnostic=new CroppedBitmap(wide,tile.Pixels);diagnostic.Freeze();
            var doc=await TextLens.Scan(diagnostic);
            Export("sample"+tile.Column,diagnostic,doc);
        }
        Test("wide",banner.Tiles==5&&Regex.Replace(banner.Text,@"\D","")==string.Concat(codes.Take(4).Concat(codes.Reverse().Take(4))),
            "11,520 像素宽图，八组数字跨四条竖直分界，按行先后读取，没有重复和截断");
        using var stopper=new CancellationTokenSource();
        int started=0;bool stopped=false;
        try{await TextLens.Scan(wide,token:stopper.Token,progress:(n,total)=>{started++;if(n==2)stopper.Cancel();});}
        catch(OperationCanceledException){stopped=true;}
        Test("interrupted",stopped&&started==2,"第二块开始时中止，其余三块不再读取");
        var light=Images.Draw(516,165,d=>Put(d,"76035",258,82,54,Brushes.White));
        var whiteInk=await TextLens.Scan(light);Export("light",light,whiteInk);
        var scaled=await OcrPixels.Prepare(light,0);
        var whiteAuto=await TextLens.Scan(scaled,scale:scaled.PixelWidth/light.PixelWidth);
        Test("light",Compact(whiteInk.Text).Contains("76035")&&Compact(whiteAuto.Text).Contains("76035"),
            "透明背景白字的原尺寸和自动增强两种路径均保留 76035");
        var clear=Images.Draw(516,165,d=>Put(d,"12875",258,82,54));
        var ink=await TextLens.Scan(clear);Export("alpha",clear,ink);
        Test("alpha",Compact(ink.Text).Contains("12875"),"透明背景上的黑字先在白色副本上合成，识别出 12875");
    }
}
