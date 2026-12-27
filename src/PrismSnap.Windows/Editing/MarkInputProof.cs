using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrismSnap;
internal sealed partial class App
{
    void MarkInputProof(string root,Action<Window,string,int,int> view,Action<bool,string,string> verify)
    {
        void Test(string id,bool good,string detail)=>verify(good,"watermark.input."+id,detail);
        string dir=Directory.CreateDirectory(Path.Combine(root,"watermark")).FullName;
        string file=Path.Combine(dir,"Review.png");
        var badge=Images.WithResolution(Images.Draw(203,97,d=>{
            d.DrawRectangle(Brushes.White,null,new Rect(0,0,203,97));
            var label=new FormattedText("REVIEWED",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface("Segoe UI Bold"),28,Kit.B("#115E55"),1);
            d.DrawText(label,new Point((203-label.Width)/2,23));
            d.DrawRectangle(Kit.B("#4CBA9F"),null,new Rect(33,65,137,5));
        }),220);
        Images.Save(file,badge);
        var demo=DecorSample();
        var src=Images.WithResolution(Images.Draw(1800,1000,d=>d.DrawImage(demo,new Rect(0,0,1800,1000))),144);
        Images.Save(Path.Combine(dir,"source.png"),src);
        var plan=new EdgePlan{Logo=true,File=file,Anchor=4,Size=18,Inset=16,Opacity=100,Outline=true,Thickness=4,DepthX=-12,DepthY=10,Darkness=25,Blur=16};
        EdgePlan? committed=null;BitmapSource? output=null;
        var dialog=DecorPanel(null,src,false,new TitleBand(),plan,(_,style,picture)=>{committed=style;output=picture;});
        var input=(WatermarkView)dialog.Tag;
        Exception? fault=null;
        dialog.ShowInTaskbar=false;dialog.ShowActivated=false;dialog.Opacity=0;
        dialog.Loaded+=(_,_)=>dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            try{
                input.Options.ScrollToEnd();dialog.UpdateLayout();
                var first=input.Geometry();
                Point center=input.Screen(first.Midpoint);input.Move(center);
                Test("handle",input.Handle.Visibility==Visibility.Visible&&input.Press(center,1),"鼠标位于水印时显示右下手柄，中心命中移动区域");
                var diff=new Vector(171,-69);
                input.Move(input.Screen(first.Midpoint+diff));input.Release();dialog.UpdateLayout();
                var moved=input.Geometry();Test("move",input.Settings().Anchor==9&&(moved.Midpoint-first.Midpoint-diff).Length<=1,
                    $"拖动图片，预览移动 {moved.Midpoint-first.Midpoint}，坐标已经扣除阴影和边框");
                input.Press(input.Screen(moved.Target.BottomRight),1);
                input.Move(input.Screen(moved.Target.TopLeft+(moved.Target.BottomRight-moved.Target.TopLeft)*1.5));
                input.Release();dialog.UpdateLayout();
                var resized=input.Geometry();
                Test("corner",Math.Abs(resized.Target.Width/moved.Target.Width-1.5)<.035&&resized.Target.TopLeft==moved.Target.TopLeft,
                    $"右下手柄放大，宽度 {moved.Target.Width} 至 {resized.Target.Width}，左上角固定");
                bool wheeled=input.Wheel(input.Screen(resized.Midpoint),-120);dialog.UpdateLayout();
                var smaller=input.Geometry();
                Test("wheel",wheeled&&smaller.Target.Width<resized.Target.Width&&(smaller.Midpoint-resized.Midpoint).Length<=1,
                    "滚轮缩小并保持水印中心");
                bool capture=input.Press(input.Screen(smaller.Midpoint),2);
                dialog.UpdateLayout();
                Test("native",!capture&&input.Original.IsChecked==true&&!input.Percent.IsEnabled&&input.Settings().OriginalPixels&&
                    input.Geometry().Target.Width==102&&input.Geometry().Target.Height==48,"双击恢复原始像素，半尺寸预览按最接近的整数显示");
                var off=input.Screen(new Point(31,40));
                input.Press(off,1);
                Test("peek",input.Handle.Visibility!=Visibility.Visible,"按住未覆盖区域隐藏手柄，预览原图");
                input.Release();dialog.UpdateLayout();input.Move(input.Screen(input.Geometry().Midpoint));dialog.UpdateLayout();
                var panel=(FrameworkElement)dialog.Content;
                view(dialog,"watermark-size",(int)Math.Ceiling(panel.ActualWidth+38),(int)Math.Ceiling(panel.ActualHeight+34));
                input.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,input.Apply));
            }catch(Exception e){fault=e;}
            finally{if(dialog.IsVisible)dialog.Close();}
        }));
        var applied=dialog.ShowDialog();
        if(fault!=null)throw fault;
        if(applied!=true||committed==null||output==null)throw new IOException("水印应用窗口未提交");
        var final=WatermarkPlacement.Compute(src,badge,committed,1);
        Test("confirm",committed.OriginalPixels&&final.Target.Size==new Size(203,97)&&!plan.OriginalPixels&&plan.Size==18&&plan.Anchor==4,
            "实际应用按 203 × 97 放置，保留输入样式，目标图 DPI 与水印 DPI 不同");
        var corner=final.Target.TopLeft+final.OutputOffset;
        Images.Save(Path.Combine(dir,"result.png"),output);
        File.WriteAllText(Path.Combine(dir,"position.txt"),$"{(int)corner.X} {(int)corner.Y}");
        static byte[] Pixels(BitmapSource b)=>PngSource.Straight(b);
        var crop=new CroppedBitmap(output,new Int32Rect((int)corner.X,(int)corner.Y,203,97));
        var expected=Pixels(badge);
        var beneath=Pixels(new CroppedBitmap(src,new Int32Rect((int)final.Target.X,(int)final.Target.Y,203,97)));
        int partial=0;
        for(int i=0;i<expected.Length;i+=4){
            if(beneath[i+3]!=255)throw new InvalidDataException("expected opaque test background");
            if(expected[i+3] is >0 and <255)partial++;
            decimal a=expected[i+3]/255m;
            for(int j=0;j<3;j++)expected[i+j]=(byte)Math.Round(expected[i+j]*a+beneath[i+j]*(1-a),MidpointRounding.AwayFromZero);
            expected[i+3]=255;
        }
        Test("pixels",Pixels(crop).SequenceEqual(expected),$"原尺寸 19,691 个像素逐通道核对，{partial} 个半透明像素按实际背景计算");
        BitmapSource Ramp(bool stamp){
            var bytes=new byte[4*256*256];
            for(int a=0;a<256;a++)for(int b=0;b<256;b++){
                int i=4*(a*256+b);
                bytes[i]=(byte)(stamp?251:17);bytes[i+1]=(byte)(stamp?b:a);bytes[i+2]=(byte)(stamp?37:218);
                bytes[i+3]=(byte)(stamp?b:a);
            }
            var result=BitmapSource.Create(256,256,96,96,PixelFormats.Bgra32,null,bytes,1024);result.Freeze();return result;
        }
        var background=Ramp(false);var overlay=Ramp(true);
        foreach(int opacity in new[]{1,50,73,100}){
            var combined=Artboard.TrimImage(background,new EdgePlan{Shadow=false,Logo=true,Inset=0,OriginalPixels=true,Opacity=opacity},1,overlay);
            var path=Path.Combine(dir,$"mix-{opacity}.png");
            Images.Save(path,combined);
            Test("mix"+opacity,Pixels(Images.Load(path)).SequenceEqual(Pixels(combined)),
                $"原图与水印的 65,536 组透明度组合，强度 {opacity}%，重新打开 PNG 后字节一致");
        }
        var round=System.Text.Json.JsonSerializer.Deserialize<EdgePlan>(System.Text.Json.JsonSerializer.Serialize(committed))!;
        var small=WatermarkPlacement.Compute(Images.Draw(127,82,_=>{},Brushes.Black),badge,round,1);
        Test("fit",round.OriginalPixels&&small.Target.Width==95&&small.Target.Height==45&&small.Target.Left>=16&&small.Target.Bottom<=66,
            "保留原始尺寸设置，换到 127 × 82 小画布后缩至 95 × 45 并保持边距");
    }
}
