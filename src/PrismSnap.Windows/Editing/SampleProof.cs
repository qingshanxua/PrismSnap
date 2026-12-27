using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Threading.Tasks;
using static PrismSnap.DialogProof;

namespace PrismSnap;

public partial class Artboard
{
    internal static async Task SampleProof(App app,string root,Action<Window,string,int,int> record)
    {
        var path=Directory.CreateDirectory(Path.Combine(root,"brush-routes")).FullName;
        using var log=new StreamWriter(Path.Combine(path,"brush.tsv")){AutoFlush=true};
        void Check(string id,bool ok,string note){
            log.WriteLine($"brushui.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        var old=app.P;app.P=new(){Folder=path};
        var swatch=Images.Draw(416,260,dc=>dc.DrawRectangle(Kit.B("#148261"),null,new Rect(20,20,88,70)),Brushes.AliceBlue);
        var b=new Artboard(swatch){testing=true};
        void Click(UIElement target,double x,double y,RoutedEvent route){
            b.inputOverride=new Point(x,y);
            try{
                MouseEventArgs e=route==Mouse.MouseMoveEvent?new MouseEventArgs(Mouse.PrimaryDevice,0):new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left);
                e.RoutedEvent=route;target.RaiseEvent(e);
            }finally{b.inputOverride=null;}
        }
        void Drag(UIElement target,Point a,Point z){
            Click(target,a.X,a.Y,Mouse.MouseDownEvent);
            if(a!=z)Click(target,z.X,z.Y,Mouse.MouseMoveEvent);
            Click(target,z.X,z.Y,Mouse.MouseUpEvent);
        }
        string Pixel(int x,int y){
            var bytes=DialogProof.Bytes(new CroppedBitmap(b.Render(),new Int32Rect(x,y,1,1)));
            return $"#{bytes[2]:X2}{bytes[1]:X2}{bytes[0]:X2}";
        }
        try{
            b.Run("picker");Drag(b.view,new(23,35),new(23,35));
            Check("pick",b.ink=="#148261"&&b.tool=="move"&&!b.Dirty,"画布吸管选择已知绿色像素并返回移动工具");
            b.Run("picker");Drag(b.view,new(416,260),new(416,260));
            Check("last",b.ink=="#F0F8FF","右下边界取最后一个可见像素");
            b.Run("clone");Drag(b.view,new(45,40),new(45,40));
            Check("local",b.clonePoint==new Point(45,40)&&b.cloneImage==null&&!b.Dirty,"首次点击仿制图章只采样");
            Drag(b.view,new(241,126),new(275,126));
            Check("stroke",Pixel(241,126)=="#148261"&&Pixel(259,126)=="#148261"&&Pixel(275,126)=="#148261","拖动仿制连续笔迹，无断点");
            b.Run("undo");Check("undo",DialogProof.Same(b.Render(),swatch),"一次撤销恢复整段仿制");
            var external=Path.Combine(path,"two-colors.png");
            Images.Save(external,Images.Draw(250,156,d=>d.DrawRectangle(Brushes.Gold,null,new Rect(124,0,126,156)),Brushes.Crimson));
            b.CloneSourcePath=d=>{d.FileName=external;return true;};
            Modal(()=>b.Run("clonesettings"),win=>{
                win.Press("选择外部源图…");win.UpdateLayout();
                var preview=App.UiTree(win).OfType<Image>().Single(x=>x.Source is BitmapSource);
                win.Press("1∶1");win.UpdateLayout();
                Check("zoom",Math.Abs(preview.Width*VisualTreeHelper.GetDpi(preview).DpiScaleX-250)<.01,"外部源按实际像素显示");
                win.Press("+");win.UpdateLayout();double enlarged=preview.Width;win.Press("−");win.UpdateLayout();
                Check("reduce",enlarged>preview.Width,"源图放大和缩小");
                win.Press("开始仿制");Check("required",win.IsVisible,"尚未采样时不开始外部仿制");
                win.Press("适应");win.UpdateLayout();
                Drag(preview,new(preview.ActualWidth*.75,preview.ActualHeight*.5),new(preview.ActualWidth*.75,preview.ActualHeight*.5));
                var boxes=App.UiTree(win).OfType<TextBox>().ToArray();boxes[0].Text="100";boxes[1].Text="24";
                win.Record("clone-sample",record);win.Press("开始仿制");
            });
            Check("external",b.cloneImage?.PixelWidth==250&&b.clonePoint?.X==187&&b.line==6&&b.cloneHardness==1,"在缩略图上指定 75% 横向位置，映射到外部源图第 188 列");
            Drag(b.view,new(151,121),new(170,121));
            Check("diameter",Pixel(155,121)=="#FFD700"&&Pixel(155,132)=="#FFD700"&&Pixel(155,134)=="#F0F8FF","24 px 外部笔刷颜色及半径边界");
            Images.Save(Path.Combine(path,"paint.png"),b.Render());
            b.Run("undo");
            Modal(()=>b.Run("clonesettings"),win=>{win.Press("本图采样");win.Press("开始仿制");});
            Check("reset",b.cloneImage==null&&b.clonePoint==null&&b.tool=="clone","改回本图后外部源及采样点均已清空");
            var photo=Images.Draw(1440,982,d=>{
                d.DrawRectangle(new LinearGradientBrush(Colors.DarkSlateBlue,Colors.LightSkyBlue,22),null,new Rect(0,0,1440,982));
                for(int i=0;i<13;i++)d.DrawEllipse(i%2==0?Brushes.Cornsilk:Brushes.LightCoral,null,new Point(117+104*i,320+180*Math.Sin(i)),70,70);
            });
            b=new Artboard(photo){testing=true};
            app.P.Tuning=new(){Split=true,Exposure=37};
            await ModalAsync(()=>b.Run("color"),async win=>{
                var left=win.Field<Image>("BeforeTune");var right=win.Field<Image>("AfterTune");
                var a=win.Field<ScrollViewer>("BeforePane");var z=win.Field<ScrollViewer>("AfterPane");
                BitmapSource A()=>(BitmapSource)left.Source;
                BitmapSource Z()=>(BitmapSource)right.Source;
                Check("split",left.IsVisible&&right.IsVisible&&A().PixelWidth<1440&&!DialogProof.Same(A(),Z()),"并排预览采用缩略图，左图与亮度调整结果不同");
                var hold=App.UiTree(win).OfType<Button>().Single(button=>Equals(button.Content,"按住看原图"));
                Click(hold,1,1,UIElement.PreviewMouseLeftButtonDownEvent);
                Check("hold",left.Source==right.Source,"按住按钮会显示原图");
                Click(hold,1,1,UIElement.PreviewMouseLeftButtonUpEvent);
                Check("release",left.Source!=right.Source,"松开恢复调整结果");
                win.Press("1∶1");win.UpdateLayout();
                await Until(()=>A().PixelWidth==1440,"切换全分辨率超时");
                Check("actual",Math.Abs(left.Width*VisualTreeHelper.GetDpi(left).DpiScaleX-1440)<1,"1∶1 按显示器像素显示");
                win.Press("+");win.Press("+");win.UpdateLayout();
                Drag(right,new Point(230,182),new Point(122,148));
                await Until(()=>a.HorizontalOffset>0&&Math.Abs(z.HorizontalOffset-a.HorizontalOffset)<1&&Math.Abs(z.VerticalOffset-a.VerticalOffset)<1,"并排滚动没有同步");
                Check("sync",a.HorizontalOffset>100&&z.VerticalOffset>=33,"右图拖动后左图同步横移 108 和纵移 34");
                win.Press("−");win.Press("适应");
                await Until(()=>A().PixelWidth<1440,"恢复适应失败");
                var split=App.UiTree(win).OfType<CheckBox>().Single(x=>Equals(x.Content,"并排"));
                void Toggle(){split.IsChecked=split.IsChecked!=true;split.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));win.UpdateLayout();}
                Toggle();Check("single",!left.IsVisible&&right.IsVisible,"关闭并排只显示调整结果");
                Toggle();win.Record("adjust-compare",record);
                Modal(()=>win.Press("全屏"),viewer=>{
                    var result=App.UiTree(viewer).OfType<Image>().Single();
                    var effect=result.Source;
                    Check("full",viewer.WindowStyle==WindowStyle.None&&viewer.WindowState==WindowState.Maximized&&!DialogProof.Same(photo,(BitmapSource)effect),"无边框全屏渲染完整分辨率");
                    void KeyInput(Key key,bool down)=>viewer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(viewer)!,0,key){RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent});
                    KeyInput(Key.Space,true);
                    Check("original",DialogProof.Same(photo,(BitmapSource)result.Source),"全屏空格键显示未处理画面");
                    KeyInput(Key.Space,false);Check("restore",result.Source==effect,"松开空格恢复效果图");
                    KeyInput(Key.Escape,true);Check("escape",!viewer.IsVisible,"Esc 返回调节窗口");
                });
                win.Press("全部重置");Check("default",DialogProof.Same(A(),Z()),"恢复亮度与颜色后输入输出相等");
                var exposure=App.UiTree(win).OfType<Slider>().First();
                bool Wheel(Slider target,int delta){
                    var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){RoutedEvent=Mouse.PreviewMouseWheelEvent};
                    target.RaiseEvent(wheel);return wheel.Handled;
                }
                var sliders=App.UiTree(win).OfType<Slider>().ToArray();
                Check("fields",sliders.Length==10,"调色面板的 10 项滑块可独立微调");
                string[] codes={"exp","contrast","gamma","dark","light","red","green","blue","hue","sat"};
                for(int j=0;j<sliders.Length;j++){
                    var bar=sliders[j];double n=bar.Value;
                    var value=((DockPanel)bar.Parent).Children.OfType<TextBox>().Single();
                    bool up=Wheel(bar,120)&&bar.Value==n+1&&value.Text==(n+1).ToString();
                    bool back=Wheel(bar,-120)&&bar.Value==n&&value.Text==n.ToString();
                    Check("wheel."+codes[j],up&&back,"滚轮上下各一次，滑块和输入框同步并复原，初始值 "+n);
                }
                exposure.Value=exposure.Maximum;Wheel(exposure,120);
                Check("max",exposure.Value==100,"亮度上限处继续滚动，数值保持 100");
                exposure.Value=exposure.Minimum;Wheel(exposure,-120);
                Check("min",exposure.Value==-100,"亮度下限处继续滚动，数值保持负 100");
                exposure.Value=22;Wheel(exposure,0);
                Check("noDelta",exposure.Value==22,"零增量滚轮事件不改变亮度");
                Wheel(exposure,120);
                Check("applyWheel",exposure.Value==23,"末次滚轮调整亮度到 23，接着应用");
                await Until(()=>!DialogProof.Same(A(),Z()),"预览未刷新");
                win.Press("应用");
            });
            Check("apply",DialogProof.Same(b.Render(),ColorAdjust(photo,new(){Exposure=23})),"预览使用缩略图，确认后按原分辨率处理");
            b.Run("undo");Check("back",DialogProof.Same(b.Render(),photo),"撤销颜色调整后像素无损");
        }finally{app.P=old;}
    }
}
