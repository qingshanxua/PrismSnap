using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class OcrStudio
{
    OcrReading reading=OcrReading.Empty;
    BitmapSource? readingSource;
    CancellationTokenSource? pendingRead;
    readonly Button stopReading;
    readonly WordOverlay matches=new(){IsHitTestVisible=false,ClipToBounds=true};
    sealed class WordOverlay:FrameworkElement
    {
        static readonly Brush wash=B("#3903BE96");
        static readonly Pen outline=new(B("#008465"),1.4);
        internal Rect[] Boxes=Array.Empty<Rect>();
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            foreach(Rect area in Boxes)drawing.DrawRoundedRectangle(wash,outline,area,3,3);
        }
    }
    void OriginalText()
    {
        if(pendingRead!=null)return;
        withLines=recognized;
        rendered=text.Text=keep.IsChecked==true?recognized:Flatten(recognized);
        text.CaretIndex=0;HighlightWords();
    }
    bool Linked=>pendingRead==null&&ReferenceEquals(readingSource,source)&&reading.Words.Length>0&&reading.Matches(text.Text);
    Rect CanvasBox(Rect origin)
    {
        origin.Scale(image.Width/source.PixelWidth,image.Height/source.PixelHeight);
        origin.Inflate(2,2);return origin;
    }
    void HighlightWords(bool scroll=false)
    {
        if(image==null||text==null)return;
        bool available=Linked;
        bool enabled=available&&image.Width>0&&image.Height>0;
        image.Cursor=enabled?Cursors.Hand:Cursors.Arrow;
        image.ToolTip=available?"点击原图中的词，定位到识别结果":
            (readingSource==source&&reading.Words.Length!=0&&pendingRead==null?"正文已修改，恢复原文后可以重新定位":null);
        matches.Boxes=enabled&&text.SelectionLength>0?
            reading.Locate(text.Text,text.SelectionStart,text.SelectionLength).Select(w=>CanvasBox(w.Bounds)).ToArray():Array.Empty<Rect>();
        matches.InvalidateVisual();
        if(!scroll||matches.Boxes.Length==0)return;
        var focus=matches.Boxes[0];focus.Inflate(12,12);image.BringIntoView(focus);
    }
    bool SelectFromImage(Point where)
    {
        if(!Linked||!(image.Width>0&&image.Height>0))return false;
        var p=new Point(where.X*source.PixelWidth/image.Width,where.Y*source.PixelHeight/image.Height);
        var word=reading.Hit(p,Math.Min(16,4*source.PixelWidth/image.Width));
        if(word==null)return false;
        text.Focus();text.Select(word.At(text.Text==reading.Joined),word.Text.Length);
        int row=text.GetLineIndexFromCharacterIndex(text.SelectionStart);
        if(row>=0)text.ScrollToLine(row);
        info.Text="已定位到原图文字";HighlightWords();return true;
    }

    internal async Task ReadText()
    {
        string? code=languages.SelectedIndex>0&&languages.SelectedIndex<=codes.Length?codes[languages.SelectedIndex-1]:null;
        P.RecognitionLanguage=code??"";P.Save();int id=++revision;
        pendingRead?.Cancel();
        var job=pendingRead=new CancellationTokenSource();
        var token=job.Token;
        info.Text="正在本机识别…";text.IsReadOnly=true;stopReading.Visibility=Visibility.Visible;
        HighlightWords();
        void Part(int part,int count){
            if(id==revision)info.Text=$"正在本机识别…  {part} / {count}";
        }
        try{
            var original=source;
            int setting=detail.SelectedIndex;
            BitmapSource sample=original;
            try{sample=await OcrPixels.Prepare(original,setting);}
            catch(ImageMagick.MagickException)when(setting==0){sample=original;}
            if(id!=revision)return;
            token.ThrowIfCancellationRequested();
            var ratio=sample.PixelWidth/original.PixelWidth;
            var found=await TextLens.Scan(sample,code,ratio,token,Part);
            if(id==revision&&ratio>1&&string.IsNullOrWhiteSpace(found.Text)){
                found=await TextLens.Scan(original,code,1,token,Part);ratio=1;
            }
            if(id!=revision)return;
            token.ThrowIfCancellationRequested();
            readingSource=original;reading=found;
            recognized=withLines=found.Text;rendered=text.Text=P.KeepBreaks?found.Text:found.Joined;text.CaretIndex=0;
            info.Text=found.Text.Length==0?"未找到文字":"识别完成"+(ratio>1?"  ·  "+ratio+"×":"");
            if(P.AutoCopyText&&(!App.Testing||Images.LocalClipboard!=null))Copy(false);
        }catch(OperationCanceledException)when(token.IsCancellationRequested){
            if(id==revision)info.Text="已取消识别，保留原有文字";
        }catch(Exception ex){if(id==revision)info.Text=ex.GetBaseException().Message;}
        finally{
            if(ReferenceEquals(pendingRead,job))pendingRead=null;
            if(id==revision){text.IsReadOnly=false;stopReading.Visibility=Visibility.Collapsed;HighlightWords();}
            job.Dispose();
        }
    }
}
