using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class OcrStudio
{
    string[] codes=Array.Empty<string>();
    string rendered="",withLines="";
    bool refreshing;
    readonly TextBlock dimensions;
    readonly Grid flex;
    readonly GridSplitter separator;
    readonly Border resultHost;
    bool refreshAfterInstall;
    Action<string>? OpenLanguageSettingsInTest;
    void LanguageSettings()
    {
        try{
            const string uri="ms-settings:regionlanguage";
            refreshAfterInstall=true;
            if(App.Testing){OpenLanguageSettingsInTest?.Invoke(uri);return;}
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri){UseShellExecute=true});
            info.Text="在语言选项中安装光学字符识别包，返回后会自动刷新。";
        }catch(Exception ex){refreshAfterInstall=false;info.Text=ex.GetBaseException().Message;}
    }
    internal void ReloadLanguages()
    {
        refreshing=true;
        try{
            var list=OcrEngine.AvailableRecognizerLanguages.ToArray();
            codes=list.Select(l=>l.LanguageTag).ToArray();
            languages.ItemsSource=new[]{"系统默认语言"}.Concat(list.Select(l=>l.NativeName+"   "+l.LanguageTag)).ToArray();
            languages.SelectedIndex=Array.IndexOf(codes,P.RecognitionLanguage)+1;
        }finally{refreshing=false;}
    }
    bool ReplaceAllowed()=>text.Text==rendered||text.Text.Length==0||App.Testing||
        MessageBox.Show(this,"重新识别会替换手动修改的文本，是否继续？","文字识别",MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK;
    void BreakMode(bool retain)
    {
        bool edited=text.Text!=rendered;
        if(!retain){
            withLines=text.Text;
            text.Text=Flatten(text.Text);
        }else if(text.Text==Flatten(withLines))text.Text=withLines;
        if(!edited)rendered=text.Text;
        keep.IsChecked=P.KeepBreaks=retain;P.Save();
    }
    void LayoutPanels(bool rows)
    {
        flex.RowDefinitions.Clear();flex.ColumnDefinitions.Clear();
        if(rows){
            flex.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star),MinHeight=85});
            flex.RowDefinitions.Add(new RowDefinition{Height=new GridLength(10)});
            flex.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1.1,GridUnitType.Star),MinHeight=90});
        }else{
            flex.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.94,GridUnitType.Star),MinWidth=255});
            flex.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});
            flex.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.06,GridUnitType.Star),MinWidth=265});
        }
        Grid.SetRow(separator,rows?1:0);Grid.SetColumn(separator,rows?0:1);
        Grid.SetRow(resultHost,rows?2:0);Grid.SetColumn(resultHost,rows?0:2);
        separator.ResizeDirection=rows?GridResizeDirection.Rows:GridResizeDirection.Columns;
        separator.VerticalAlignment=rows?VerticalAlignment.Center:VerticalAlignment.Stretch;
        separator.HorizontalAlignment=rows?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
        separator.Width=rows?double.NaN:5;separator.Height=rows?5:double.NaN;
        P.StackReading=rows;
    }
    void StyleText()
    {
        text.FontWeight=numbers.FontWeight=P.TextBold?FontWeights.Bold:FontWeights.Normal;
        text.FontStyle=numbers.FontStyle=P.TextItalic?FontStyles.Italic:FontStyles.Normal;
    }
    void WriteText(string file,bool utf8)=>Images.Write(file,tmp=>File.WriteAllText(tmp,text.Text,utf8?new UTF8Encoding(true):Encoding.Unicode));
    internal static BitmapSource Turn(BitmapSource img,double degrees)
    {
        var result=new TransformedBitmap(img,new RotateTransform(degrees));result.Freeze();return result;
    }
    async Task Reprocess(string method)
    {
        if(!ReplaceAllowed())return;
        try{
            source=method switch{
                "reset"=>initial,"left"=>Turn(source,-90),"right"=>Turn(source,90),
                "straight"=>Artboard.Deskew(source),"contrast"=>Artboard.AutoGamma(source),"trim"=>Artboard.TrimWhite(source,16),_=>source};
            image.Source=source;dimensions.Text=$"{source.PixelWidth} × {source.PixelHeight}";Zoom(0);await ReadText();
        }catch(Exception ex){info.Text=ex.GetBaseException().Message;}
    }
    object[] ImageTasks()=>new object[]{
        Item("自动拉直并识别",async()=>await Reprocess("straight")),
        Item("逆时针旋转 90°",async()=>await Reprocess("left")),
        Item("顺时针旋转 90°",async()=>await Reprocess("right")),
        Item("修正亮度并识别",async()=>await Reprocess("contrast")),
        Item("去除白边并识别",async()=>await Reprocess("trim")),
        Item("恢复原图并识别",async()=>await Reprocess("reset")),"",
        Item("左右排列",()=>{LayoutPanels(false);P.Save();},"",!P.StackReading),
        Item("上下排列",()=>{LayoutPanels(true);P.Save();},"",P.StackReading),
        Item("粗体",()=>{P.TextBold=!P.TextBold;StyleText();P.Save();},"",P.TextBold),
        Item("斜体",()=>{P.TextItalic=!P.TextItalic;StyleText();P.Save();},"",P.TextItalic),"",
        Item("刷新已安装的识别语言",ReloadLanguages),
        Item("将当前图片送到编辑器",()=>app.Editor().Add(source))
    };
    async Task LanguageSelection(Action<string,bool,string> check)
    {
        string uri="";
        OpenLanguageSettingsInTest=v=>uri=v;
        this.Press("安装语言…");
        check("open",uri=="ms-settings:regionlanguage"&&refreshAfterInstall,"指向系统语言设置，拦截实际启动，不修改语言包");
        var keep=Result;
        OnActivated(EventArgs.Empty);
        check("returnSettings",!refreshAfterInstall&&keep==Result&&languages.Items.Count==codes.Length+1,"返回识别窗口后自动刷新语言列表且保留正文");
        OpenLanguageSettingsInTest=null;
        var first=codes[0];
        int version=revision;
        languages.SelectedIndex=1;
        await DialogProof.Until(()=>revision>version&&!IsRecognizing,"切换到已安装的识别语言超时");
        check("select",P.RecognitionLanguage==first&&Result.Length>0,"选择本机已安装语言 "+first+" 后实际识别文字");
        version=revision;
        ImageTasks().RunItem("刷新已安装的识别语言");
        check("keep",languages.SelectedIndex>0&&codes[languages.SelectedIndex-1]==first&&revision==version,"刷新时保留语言和现有识别结果，不重复运行");
        languages.SelectedIndex=0;
        await DialogProof.Until(()=>revision>version&&!IsRecognizing,"切换到系统默认识别语言超时");
        check("default",P.RecognitionLanguage==""&&Result.Replace(" ","").Contains("12345"),"恢复系统默认后识别预置数字 12345");
    }
    internal async Task VerifyStudio(string root,Action<Window,string,int,int> view)
    {
        void Check(string id,bool ok,string note)
        {
            File.AppendAllText(Path.Combine(root,"recognize.tsv"),"ocr."+id+"\t"+(ok?"PASS":"FAIL")+"\t"+note+"\n");
            if(!ok)throw new Exception(note);
        }
        var before=P.StackReading;
        ReloadLanguages();
        Check("languages",codes.Length>0&&languages.Items.Count==codes.Length+1,"刷新后存在 "+codes.Length+" 个识别语言及系统默认入口");
        await LanguageSelection(Check);
        var sourceBefore=Images.Bytes(initial);
        foreach(var level in new[]{1,2,3,0}){
            int v=revision;
            detail.SelectedIndex=level;
            await DialogProof.Until(()=>revision>v&&!IsRecognizing,"切换文字增强超时");
            Check("detail"+level,detail.SelectedIndex==level&&P.RecognitionDetail==level&&Result.Replace(" ","").Contains("12345")&&info.Text.StartsWith("识别完成"),
                $"识别模式 {detail.SelectedItem} 应用到系统 OCR 后读回数字 12345");
        }
        Check("pixels",ReferenceEquals(initial,source)&&sourceBefore.SequenceEqual(Images.Bytes(source)),"增强后原图像素及其编码不变");
        Check("scale",OcrPixels.Scale(340,182,0)==3&&OcrPixels.Scale(1200,500,0)==1&&OcrPixels.Scale(340,182,1)==1&&
            OcrPixels.Scale(5400,4200,2)==1&&OcrPixels.Scale(50000,150000,2)==1,"自动、原图、强制和大图预算");
        int prev=revision;
        detail.SelectedIndex=3;detail.SelectedIndex=1;detail.SelectedIndex=0;
        await DialogProof.Until(()=>revision==prev+3&&!IsRecognizing,"连续调整文字增强超时");
        Check("latest",P.RecognitionDetail==0&&Result.Replace(" ","").Contains("12345")&&info.Text.StartsWith("识别完成"),"三次连续切换保留最后一次识别结果");
        LayoutPanels(true);UpdateLayout();
        Check("horizontal",Grid.GetRow(resultHost)==2&&resultHost.ActualHeight>85&&separator.ResizeDirection==GridResizeDirection.Rows,"水平分隔，上图下文");
        view(this,"ocr-stacked",(int)Math.Ceiling(((FrameworkElement)Content).ActualWidth+36),(int)Math.Ceiling(((FrameworkElement)Content).ActualHeight+30));
        LayoutPanels(false);UpdateLayout();
        Check("vertical",Grid.GetColumn(resultHost)==2&&resultHost.ActualWidth>250&&separator.ResizeDirection==GridResizeDirection.Columns,"垂直分隔，左图右文");
        var turned=Turn(initial,90);
        Check("rotate",turned.PixelWidth==initial.PixelHeight&&turned.PixelHeight==initial.PixelWidth,"旋转后宽高互换");
        var clip=Images.LocalClipboard;bool wasAuto=P.AutoCopyText;
        try{
            Images.LocalClipboard=new DataObject();P.AutoCopyText=true;
            source=turned;await Reprocess("left");
            Check("automatic",Result.Length>=5&&Images.TextData()==Result,"自动将真实识别结果交给隔离剪贴板");
            text.Select(0,3);Copy(true);
            Check("selection",Images.TextData()==Result[..3],"仅复制选中的三个字符");
            Copy(false);Check("all",Images.TextData()==Result,"选区存在时仍可单独复制全文");
        }finally{Images.LocalClipboard=clip;P.AutoCopyText=wasAuto;}
        Check("return",source.PixelWidth==initial.PixelWidth&&Result.Replace(" ","").Contains("12345"),"转回后重新调用系统识别");
        await Reprocess("straight");
        Check("deskew",Result.Replace(" ","").Contains("12345"),"自动拉直与识别串联");
        string name=Path.Combine(root,"ocr-result.txt");WriteText(name,true);
        Check("utf8",File.ReadAllText(name)==Result&&File.ReadAllBytes(name).AsSpan().StartsWith(Encoding.UTF8.Preamble),"UTF-8 文本读回");
        var saved=Result;
        text.Text="校订第一段\r\n第二段";BreakMode(false);string one=text.Text;BreakMode(true);
        Check("breaks",one=="校订第一段 第二段"&&text.Text.Contains("\r\n")&&text.Text.Contains("校订"),"手工校订的文本在合并与复原换行后仍保留");
        BreakMode(false);text.Text+=" 新内容";BreakMode(true);
        Check("preserve",text.Text.EndsWith("新内容"),"合并后再编辑，切换模式保留最新输入");
        WriteText(Path.Combine(root,"ocr-utf16.txt"),false);
        Check("unicode",File.ReadAllText(Path.Combine(root,"ocr-utf16.txt"))==text.Text,"UTF-16 文本读回");
        P.TextBold=true;P.TextItalic=true;StyleText();
        Check("font",text.FontWeight==FontWeights.Bold&&text.FontStyle==FontStyles.Italic,"结果面板字体样式设置");
        P.TextBold=P.TextItalic=false;LayoutPanels(before);text.Text=saved;
    }
}
