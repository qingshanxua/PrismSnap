using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public partial class Artboard
{
    internal static void VerifyRegions(string dir)
    {
        using var file=new StreamWriter(Path.Combine(dir,"regions.tsv"));
        file.AutoFlush=true;
        void Verify(string id,bool passed,string description)
        {
            file.WriteLine($"{id}\t{(passed?"PASS":"FAIL")}\t{description}");
            AssertImage(passed,id+" "+description);
        }
        ScreenProof(Verify);
        int w=128,h=88;
        var data=new byte[w*h*4];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            int k=(y*w+x)*4;data[k]=(byte)(x*2);data[k+1]=(byte)(y*2);data[k+2]=(byte)((x+y)%256);data[k+3]=(byte)(y<3?y*80:255);
        }
        var src=Pixels(data,w,h);
        var b=new Artboard(src){testing=true};
        b.MarkDiagnostics(dir);
        var r=new Rect(20,20,50,40);
        static byte Alpha(BitmapSource image,int x,int y)=>Pixels(image)[(y*image.PixelWidth+x)*4+3];
        foreach(var form in new[]{"selectrect","selectround","selectoval","selectpoly","lasso"})
        {
            b.PickTool(form);
            Geometry? g=form switch {"selectpoly" or "lasso"=>PathGeometry(new Point[]{r.TopLeft,r.TopRight,new Point(45,60)}),_=>Shape(form,r)};
            b.SetArea(r,g);var cut=b.SelectionOrAll();
            Verify("region."+form,cut.PixelWidth==50&&cut.PixelHeight==40&&Alpha(cut,25,20)==255&&
                (form switch{"selectrect"=>Alpha(cut,0,0)==255,"selectpoly" or "lasso"=>Alpha(cut,1,38)==0,_=>Alpha(cut,0,0)==0}),"框选范围和遮罩像素");
            b.InvertArea();var inverse=b.SelectionOrAll();
            Verify("region.inverse."+form,inverse.PixelWidth==w&&inverse.PixelHeight==h&&Alpha(inverse,45,40)==0&&Alpha(inverse,4,12)==255,"反选后的中心和外部像素");
            b.InvertArea();b.ClearArea(false);
            Verify("region.delete."+form,Alpha(b.Render(),45,40)==0&&Alpha(b.Render(),8,5)==255,"删除仅影响选区");
            b.Run("undo");Verify("region.undo."+form,Pixels(b.Render()).SequenceEqual(data),"撤销恢复全部通道");
        }
        b.PickTool("selectoval");b.SetArea(r,Shape("selectoval",r));b.dragBox=r;b.dragShape=b.mask;b.edge=8;
        b.AlterArea(new Vector(6,-3));Verify("region.move",b.Selected.X==26&&b.Selected.Y==17&&b.Region.FillContains(new Point(51,37)),"移动保留形状");
        b.edge=4;b.AlterArea(new Vector(20,15));Verify("region.resize",b.Selected.Width==70&&b.Selected.Height==55,"手柄改变范围");
        SavePreview(Screen(b,1110,610),Path.Combine(dir,"regions.png"));
        b.PickTool("move");b.SetArea(r);
        b.Run("invert");var inv=Pixels(b.Render());
        Verify("region.invert",inv[(30*w+30)*4]==195&&inv[(80*w+90)*4]==180,"选区内反色，外部保留");
        b.Run("undo");b.SetArea(r);b.SetInk("#FF0000");b.Run("eraseink");var red=Pixels(b.Render());
        Verify("region.fill",red[(30*w+30)*4+2]==255&&red[(30*w+30)*4]==0,"指定颜色填充");
        b.Run("undo");
        foreach(bool v in new[]{false,true})
        {
            foreach(int at in new[]{0,17,v?w:h})
            {
                var added=Splice(src,v,true,at,7,Colors.HotPink);
                Verify($"strip.insert.{(v?"v":"h")}.{at}",added.PixelWidth==w+(v?7:0)&&added.PixelHeight==h+(v?0:7)&&
                    Pixels(added)[(v?at:at*w)*4+1]==Colors.HotPink.G,"边界或中间插入长条");
                var restored=Splice(added,v,false,at,7,Colors.White);
                Verify($"strip.remove.{(v?"v":"h")}.{at}",Pixels(restored).SequenceEqual(data),"移除后逐字节一致");
            }
        }
        bool rejected=false;try{Splice(src,true,false,0,w,Colors.White);}catch(ArgumentOutOfRangeException){rejected=true;}
        Verify("strip.reject",rejected,"拒绝删空画布");
        var larger=Expand(src,3,4,5,6,Colors.Transparent);
        Verify("canvas.expand",larger.PixelWidth==136&&larger.PixelHeight==98&&Alpha(larger,0,0)==0&&Alpha(larger,8,12)==255,"四边独立扩展与透明");
        foreach(int n in new[]{2,4,8,16,31,32,64,128,256})foreach(bool d in new[]{false,true})
        {
            var output=Reduce(src,n,d);var v=Pixels(output);
            int distinct=Enumerable.Range(0,w*h).Where(i=>v[i*4+3]>0).Select(i=>BitConverter.ToUInt32(v,4*i)&0xffffff).Distinct().Count();
            Verify($"palette.{n}.{(d?"dither":"flat")}",distinct>=2&&distinct<=n&&Enumerable.Range(0,w*h).All(i=>v[4*i+3]==data[4*i+3]),$"不超过 {n} 色，实际 {distinct} 色，逐像素保留透明度");
            if(n==16&&d)SavePreview(output,Path.Combine(dir,"palette16.png"));
        }
        foreach(var f in new[]{"sepia","sketch","oil","enhance","mono","details","soften","illumination"})
        {
            var outp=f is "details" or "soften" or "illumination"?Tune(src,f,5,80):Stylize(src,f);
            var v=Pixels(outp);
            Verify("tone."+f,!v.SequenceEqual(data)&&Enumerable.Range(0,w*h).All(i=>v[4*i+3]==data[4*i+3]),"变换像素，保留 alpha");
        }
        var split=Raster(22,20,dc=>{dc.DrawRectangle(Brushes.White,null,new Rect(0,0,22,20));dc.DrawRectangle(Brushes.Black,null,new Rect(9,0,3,20));});
        var tool=new Artboard(split){testing=true,alphaThreshold=0};tool.Flood(new Point(1,1),true);
        Verify("transparent.contiguous",Alpha(tool.Render(),3,6)==0&&Alpha(tool.Render(),19,8)==255,"只处理相邻背景色");
        tool.Run("undo");tool.alphaAll=true;tool.Flood(new Point(1,1),true);
        Verify("transparent.global",Alpha(tool.Render(),19,8)==0&&Alpha(tool.Render(),10,8)==255,"全图匹配，保留不同色");
        b.Add(new Mark{Kind="arrow",A=new Point(4,10),B=new Point(52,43)});
        var duplicate=b.Duplicate();duplicate.SelectMark(0);duplicate.Edit(duplicate.marks[0].Translate(new Vector(9,7)));
        Verify("tabs.independent",duplicate.HasMarks&&b.HasMarks&&duplicate.marks[0].A!=b.marks[0].A,"标注副本独立编辑");
        duplicate.SaveProject(Path.Combine(dir,"copy.prism"));
        Verify("tabs.roundtrip",Pixels(LoadProject(Path.Combine(dir,"copy.prism")).Render()).SequenceEqual(Pixels(duplicate.Render())),"副本工程重开像素一致");
        foreach(var n in new[]{25,50,75,100,200,300,400,500,600,700,800,900}){b.Run("zoom."+n);Verify("zoom."+n,Math.Abs(b.zoom*b.ScreenScale-n/100d)<.0001,"实际倍率");}
    }
}
