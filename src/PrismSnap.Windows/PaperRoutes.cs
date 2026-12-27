using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using static PrismSnap.DialogProof;
namespace PrismSnap;

internal static partial class SheetPrint
{
    internal static async Task CheckDialog(App app,string root,Action<Window,string,int,int> view)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"paper-routes")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"routes.tsv")){AutoFlush=true};
        void Check(string id,bool success,string note){
            log.WriteLine($"paperui.{id}\t{(success?"PASS":"FAIL")}\t{note}");
            if(!success)throw new InvalidDataException(id+" "+note);
        }
        var old=app.P;var chooser=PdfPath;var dispatch=PrintCheck;
        app.P=new(){Folder=dir,PrintStyle=Profile.Native,PdfStyle=Profile.Native};app.ApplyProfile();
        var swatches=new[]{Color.FromRgb(65,113,168),Colors.DarkOrange,Colors.Firebrick};
        var photos=swatches.Select((c,i)=>Images.Draw(264+i*36,176+i*8,_=>{},new SolidColorBrush(c))).ToArray();
        var names=new[]{"一","二","三"};var saved=Path.Combine(dir,"dialog.pdf");
        try{
            Modal(()=>Show(null,photos,names),w=>{
                Button Get(string s)=>App.UiTree(w).OfType<Button>().Single(b=>Equals(b.Content,s));
                var number=w.Field<TextBox>("PageNumber");
                var frame=App.UiTree(w).OfType<Image>().Single(i=>i.Source is DrawingImage);
                BitmapSource Preview()=>Images.Draw((int)frame.Source.Width,(int)frame.Source.Height,dc=>dc.DrawImage(frame.Source,new Rect(0,0,frame.Source.Width,frame.Source.Height)));
                var previous=Get("〈");var next=Get("〉");
                Check("start",!previous.IsEnabled&&next.IsEnabled&&number.Text=="1"&&Same(Preview(),photos[0]),"预览首张与源图相同，首页禁用上一页");
                Press(next);Check("second",number.Text=="2"&&Same(Preview(),photos[1]),"前进至第二张橙色页面");
                Press(next);Check("end",number.Text=="3"&&!next.IsEnabled&&Same(Preview(),photos[2]),"末页不能再向后翻动");
                Press(previous);Check("back",number.Text=="2"&&previous.IsEnabled&&next.IsEnabled,"回到中间页");
                void Jump(string page){
                    number.Text=page;
                    number.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w)!,0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
                }
                Jump("-8");Check("min",number.Text=="1"&&Same(Preview(),photos[0]),"负页码自动定位到首页");
                Jump("999");Jump("x");Check("max",number.Text=="3"&&Same(Preview(),photos[2]),"过大页码定位末页，非数字保持原页");
                Jump("1");w.UpdateLayout();
                var box=(Border)frame.Parent;
                var fit=Get("适合页面");var normal=box.Width;
                w.Press("＋");w.UpdateLayout();
                Check("zoom",box.Width>normal&&!Equals(fit.Content,"适合页面"),"预览放大，按钮更新为比例");
                var large=box.Width;w.Press("−");w.UpdateLayout();
                Check("reduce",box.Width<large,"预览缩小");
                Press(fit);w.UpdateLayout();
                Check("fit",Math.Abs(normal-box.Width)<.5&&Equals(fit.Content,"适合页面"),"适合页面恢复初始比例");
                var gamma=w.Field<TextBox>("GammaInput");var copies=w.Field<TextBox>("Copies");
                var print=Get("打印…");var pdf=Get("保存为 PDF");
                gamma.Text="5.1";w.Press("刷新预览");
                Check("badGamma",!print.IsEnabled&&!pdf.IsEnabled,"伽马超出范围时禁用输出");
                gamma.Text="2";w.Press("刷新预览");
                var transformed=Bytes(Preview());
                var expected=Bytes(photos[0]).Take(3).Select(b=>(byte)Math.Round(255*Math.Sqrt(b/255d))).Append((byte)255).ToArray();
                Check("gamma",transformed.Take(4).SequenceEqual(expected)&&print.IsEnabled&&pdf.IsEnabled,"伽马 2.0 按平方根变换独立核算像素");
                copies.Text="0";Check("zero",!print.IsEnabled&&pdf.IsEnabled,"零份禁用打印，PDF 导出独立");
                copies.Text="1000";Check("over",!print.IsEnabled,"超过 999 份禁止提交");
                copies.Text="abc";Check("invalid",!print.IsEnabled,"非数字份数禁止提交");
                copies.Text="3";Jump("2");
                int sent=0;PrintCheck=(plan,media,landscape,current,n,direct)=>{
                    if(media==3&&current==1&&n==3&&!direct&&plan.Count==3&&Same(plan[current],Preview()))sent++;
                };
                Press(print);Check("copies",sent==1,"打印按钮将三份、第二页和已校正页面送到提交前检查点，未调用系统打印");
                w.Press("保存当前设置为默认值");
                Check("persist",app.P.PrintStyle.Format.Gamma==2&&app.P.PrintStyle.Media==3&&app.P.PrintStyle.Format.Labels.Length==0,"保存打印默认参数时剔除临时标题与页名");
                w.Press("重置");Check("factory",gamma.Text=="1"&&copies.Text=="1"&&w.Field<ComboBox>("Paper").SelectedIndex==0,"重置后回到出厂 A4、伽马和份数");
                w.Press("恢复默认值");
                Check("defaults",gamma.Text=="2"&&copies.Text=="1"&&Bytes(Preview()).SequenceEqual(transformed),"重新加载个人设置，打印份数保持 1");
                w.Press("关闭");
            });
            Modal(()=>app.PrintOptions(app.DockBar,true),w=>{
                var paper=w.Field<ComboBox>("Paper");var direction=w.Field<ComboBox>("OrientationChoice");
                Check("pdfNative",paper.SelectedIndex==3&&!direction.IsEnabled,"原始尺寸不强制纸张方向");
                paper.SelectedIndex=1;direction.SelectedIndex=1;w.Field<TextBox>("Heading").Text="图册";
                w.Field<ComboBox>("MarginChoice").SelectedIndex=5;
                w.Field<TextBox>("Margin0").Text="25.4";w.Field<ComboBox>("Units").SelectedIndex=2;
                Check("unit",w.Field<TextBox>("Margin0").Text=="1","25.4 毫米换算为 1 英寸");
                w.Field<ComboBox>("Compression").SelectedIndex=2;w.Press("保存为默认值");
            });
            var user=app.P.PdfStyle;
            Check("pdfSave",user.Media==1&&user.Direction==1&&user.Quality==90&&user.Format.CustomMargin is {} margin&&Math.Abs(margin.Left-96)<.01&&user.Format.Header=="图册"&&app.P.PrintStyle.Format.Gamma==2,"PDF 默认 A5 横向、左边距 1 英寸和 JPEG 90，独立于打印");
            await ModalAsync(()=>Show(null,photos,names,pdf:true),async w=>{
                Check("pdfOpen",w.Field<ComboBox>("Paper").SelectedIndex==1&&w.Field<TextBox>("Heading").Text=="图册"&&w.Field<ComboBox>("OrientationChoice").SelectedIndex==1,"三个页面重开 PDF 设置后复用预设");
                w.Record("pdf-personal",view);
                w.Press("重置");Check("pdfReset",w.Field<ComboBox>("Paper").SelectedIndex==3&&w.Field<TextBox>("Heading").Text=="","重置 PDF 设置后清空临时标题");
                w.Press("恢复默认值");
                PdfPath=d=>false;w.Press("保存为 PDF");Check("cancel",!File.Exists(saved)&&w.IsVisible,"取消另存后仍可调整预览");
                PdfPath=d=>{d.FileName=saved;return true;};
                w.Press("保存为 PDF");
                await Until(()=>((FrameworkElement)w.Content).IsEnabled&&File.Exists(saved),"PDF 保存未结束");
                Check("async",File.ReadAllBytes(saved).Take(4).SequenceEqual("%PDF"u8.ToArray()),"确认保存按钮实际输出 PDF");
            });
            var pages=await PageIO.Read(saved);
            Check("reopen",pages.Count==3&&pages.All(b=>b.PixelWidth>b.PixelHeight),"读回三张横向 PDF 页面");
        }finally{
            PrintCheck=dispatch;PdfPath=chooser;app.P=old;app.ApplyProfile();
        }
    }
}
