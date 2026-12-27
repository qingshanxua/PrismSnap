using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal sealed partial class App
{
    internal void DecorationProof(string root,Action<Window,string,int,int> snapshot)
    {
        using var log=new StreamWriter(Path.Combine(root,"finishing.tsv"));
        log.WriteLine("check\tstatus\tmeasurement");
        void Check(bool good,string id,string info=""){log.WriteLine($"{id}\t{(good?"PASS":"FAIL")}\t{info}");if(!good)throw new Exception(id+" "+info);}
        var src=Images.WithResolution(Images.Draw(160,100,_=>{},Brushes.White),144);
        var logo=Images.Draw(16,10,_=>{},Brushes.Red);
        Color At(BitmapSource image,int x,int y)
        {
            var p=new byte[4];new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(x,y,1,1),p,4,0);
            return Color.FromArgb(p[3],p[2],p[1],p[0]);
        }
        var e=new EdgePlan{Shadow=false,Logo=true,Inset=4,Size=20,Opacity=50};
        var path=Path.Combine(root,"logo.png");Images.Save(path,logo);
        {
            var plan=e with{Anchor=9,Shadow=true,DepthX=-4,DepthY=6,Blur=8,Outline=true,Thickness=2,Opacity=100};
            var layout=WatermarkPlacement.Compute(src,logo,plan,1);
            layout.Position(plan,new Point(36,28));
            layout=WatermarkPlacement.Compute(src,logo,plan,1);
            Check(layout.Target.TopLeft==new Point(36,28),"watermark.drag","移动后保持锁定的图像坐标");
            var rendered=Artboard.TrimImage(src,plan,1,logo);
            var origin=layout.Target.TopLeft+layout.OutputOffset;
            Check(origin==new Point(50,32)&&At(rendered,50,32).G==0&&At(rendered,49,32).G==255,"watermark.pad","左移阴影加边框的实际输出偏移");
            var pointer=layout.ToInput(new Point(origin.X*2,origin.Y*2+12),new Size(rendered.PixelWidth*2,rendered.PixelHeight*2+24),rendered);
            Check(pointer==new Point(36,28),"watermark.hit","两倍缩放含预览留白时的逆映射");
            var keep=layout.Target.Location+new Vector(layout.Target.Width/2,layout.Target.Height/2);
            plan.Size+=12;WatermarkPlacement.Compute(src,logo,plan,1).Center(plan,keep);var after=WatermarkPlacement.Compute(src,logo,plan,1);
            Check(Math.Abs(after.Target.X+after.Target.Width*.5-keep.X)<=.5&&Math.Abs(after.Target.Y+after.Target.Height*.5-keep.Y)<=.5&&after.Target.Width>layout.Target.Width,"watermark.zoom","缩放后保持中心");
            after.Position(plan,new Point(-1000,900));var clamped=WatermarkPlacement.Compute(src,logo,plan,1);
            Check(clamped.Target.Left==4&&clamped.Target.Bottom==96,"watermark.clamp","拖出边界时按水印边距约束");
        }
        for(int a=0;a<9;a++)
        {
            var result=Artboard.TrimImage(src,e with{Anchor=a,File=path});
            var p=At(result,20+60*(a%3),14+36*(a/3));var bg=At(result,0,0);
            Check(p.G is >=125 and <=130&&p.R==255&&bg.G==255&&result.DpiX==144,"watermark."+a,$"G={p.G},dpi={result.DpiX}");
        }
        for(int a=0;a<4;a++)
        {
            var pt=new[]{(0,50),(80,0),(159,50),(80,99)};
            foreach(bool tear in new[]{false,true})
            {
                var result=Artboard.TrimImage(src,new(){Shadow=false,Tear=tear?1<<a:0,Fade=tear?0:1<<a});
                var values=pt.Select(p=>At(result,p.Item1,p.Item2).A).ToArray();
                Check(values[a]==0&&values.Count(x=>x==255)==3&&At(result,80,50).A==255,(tear?"tear.":"fade.")+a,string.Join(",",values));
            }
        }
        var border=Artboard.TrimImage(src,new(){Outline=true,Color="#123456",Thickness=4,Shadow=false});
        Check(border.PixelWidth==168&&border.PixelHeight==108&&At(border,2,2)==Color.FromRgb(0x12,0x34,0x56),"border.solid");
        var shadow=Artboard.TrimImage(src,new(){Blur=0,DepthX=-7,DepthY=8,Darkness=60,Shade="#000000"});
        Check(shadow.PixelWidth==167&&shadow.PixelHeight==108&&At(shadow,0,0).A==0&&At(shadow,1,9).A==153&&At(shadow,8,0).R==255,"shadow.offset.alpha");
        var soft=Artboard.TrimImage(src,new(){Blur=8,DepthX=0,DepthY=0,Darkness=60});
        Check(soft.PixelWidth==176&&At(soft,7,30).A is >0 and <153,"shadow.feather");
        var paper=Artboard.TrimImage(src,new(){Shadow=false,Fade=1,Transparent=false,Paper="#00DDAA"});
        Check(At(paper,0,40)==Color.FromRgb(0,221,170),"background.fill");
        var at=new DateTime(2025,1,2,3,4,5);
        var head=new TitleBand{Header="{date} {time}",Body="第 1 页",Style=0,Border="#FF0000",Outline=2,Paper="#113344",Text="#FFFFFF",Bold=true,Italic=true,Underline=true,Strike=true};
        Check(head.Format(at)=="2025-01-02 03:04:05\n第 1 页"&&(head with{HeaderOnly=true}).Format(at)=="2025-01-02 03:04:05","caption.tokens");
        Check((head with{Header="{computer}/{user}",HeaderOnly=true}).Format(at)==Environment.MachineName+"/"+Environment.UserName,"caption.optin");
        foreach(bool above in new[]{true,false})
        {
            var band=Artboard.AddTitle(src,head with{Above=above},at);int row=above?0:100;
            Check(band.DpiX==144&&band.PixelHeight>135&&At(band,3,row).G==0&&At(band,5,row+6).R==17&&At(band,0,above?band.PixelHeight-1:1).G==255,"caption."+(above?"top":"bottom"),band.PixelWidth+"x"+band.PixelHeight);
        }
        var line=Artboard.AddTitle(src,head with{Style=1,Above=true,HeaderOnly=true},at);
        Check(At(line,4,line.PixelHeight-101).G==0&&At(line,4,1).R==17,"caption.rule");
        var mirror=Artboard.Mirror(src,.4,.6,10,90,0,Brushes.Transparent);
        Check(mirror.PixelWidth==150&&mirror.PixelHeight==160&&At(mirror,2,80).A<At(mirror,34,80).A,"reflect.angle.opacity");
        var shade=Artboard.Mirror(src,.5,.5,7,0,.5,Brushes.White);
        Check(shade.PixelWidth>160&&shade.PixelHeight>157&&At(shade,0,0).A==255,"reflect.shadow");
        var board=new Artboard(src);board.ApplyDecoration(shadow);board.Run("undo");Check(board.Render().PixelWidth==160,"decoration.undo");
        board.Run("redo");Check(board.Render().PixelWidth==167,"decoration.redo");
        var old=P;P=new(){Heading=head with{Auto=true,HeaderOnly=true},Trim=new(){Auto=true,Shadow=false,Outline=true,Thickness=3}};
        try{var final=Decorate(src);Check(final.PixelHeight>106&&final.PixelWidth==166,"auto.decorated");}
        finally{P=old;}
        MarkInputProof(root,snapshot,Check);
        var example=DecorSample();var title=new TitleBand{Header="PRISMSNAP     /     使用示例",Body="屏幕取色工具与放大镜",Size=22,Gap=17,Bold=true};
        var style=new EdgePlan{Tear=8,Fade=1,DepthX=8,DepthY=12,Blur=25,Darkness=50};
        var (held,words)=CaptionResult(title,"  统计分组\r\n本月变化   ",true);
        var (released,latest)=CaptionResult(held,"修订后的标题",false);
        Check(held.Remember&&words=="统计分组\n本月变化"&&held.Body==words&&title.Body=="屏幕取色工具与放大镜","caption.remember","自动标题保留换行，操作前的样式保持原样");
        Check(!released.Remember&&released.Body==""&&latest=="修订后的标题"&&held.Body==words,"caption.once","本次更新照常输出，下一次清空输入");
        var quick=CaptureCaption(null,example,held,(_,_)=>{});snapshot(quick,"capture-caption",534,532);quick.Close();
        var pic=Artboard.TrimImage(Artboard.AddTitle(example,title,at),style);Images.Save(Path.Combine(root,"caption-example.png"),pic);
        foreach(bool t in new[]{true,false}){
            var win=DecorPanel(null,example,t,title,style,(_,_,_)=>{});snapshot(win,t?"captions":"edges",908,602);win.Close();
        }
    }
}
