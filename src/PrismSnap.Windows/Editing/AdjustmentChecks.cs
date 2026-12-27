using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PrismSnap;
public partial class Artboard
{
    static void CheckAdjustments(string folder)
    {
        using var writer=new StreamWriter(Path.Combine(folder,"adjust.tsv")){AutoFlush=true};
        void Expect(string id,bool ok,string text){
            writer.WriteLine($"adjust.{id}\t{(ok?"PASS":"FAIL")}\t{text}");
            if(!ok)throw new InvalidDataException(text);
        }
        var values=new byte[]{30,60,140,255, 0,0,255,255, 220,220,220,255, 30,30,30,255, 90,50,20,0, 100,128,111,137};
        var chart=Pixels(values,6,1);
        byte[] Transform(Adjustments p)=>Pixels(ColorAdjust(chart,p));
        Expect("identity",Transform(new()).SequenceEqual(values),"所有色彩参数归零时逐字节一致");
        Expect("red",Transform(new(){Red=37}).Take(3).SequenceEqual(new byte[]{30,60,177}),"红色单通道增益");
        Expect("green",Transform(new(){Green=-48}).Take(3).SequenceEqual(new byte[]{30,12,140}),"绿色单通道降低");
        Expect("blue",Transform(new(){Blue=44}).Take(3).SequenceEqual(new byte[]{74,60,140}),"蓝色单通道增益");
        Expect("clip",Transform(new(){Red=75,Blue=-65})[4]==0&&Transform(new(){Red=75})[6]==255,"色阶限制在 0 和 255");
        Expect("hue",Transform(new(){Hue=120}).Skip(4).Take(3).SequenceEqual(new byte[]{0,255,0})&&Transform(new(){Hue=-120})[4]==255,"正负 120 度将红色旋转到绿或蓝");
        var gray=Transform(new(){Saturation=-100});Expect("saturation",gray[0]==gray[1]&&gray[1]==gray[2],"饱和度最低时中性灰");
        Expect("contrast",Transform(new(){Contrast=50})[12]<30&&Transform(new(){Contrast=50})[8]>220,"提高对比度扩大灰阶差");
        Expect("gamma",Transform(new(){Gamma=200})[12]==87,"Gamma 2.0 时 30 映射到 87");
        Expect("exposure",Transform(new(){Exposure=30})[12]==60,"线性亮度");
        var shadows=Transform(new(){Shadows=70});var highlights=Transform(new(){Highlights=-70});
        Expect("shadows",shadows[12]-30>50&&shadows[8]-220<3,"暗部曲线主要作用于低亮度像素");
        Expect("highlights",220-highlights[8]>50&&30-highlights[12]<3,"高光压缩主要作用于高亮度像素");
        var mixed=Transform(new(){Hue=-72,Red=16,Gamma=168,Blue=-40,Saturation=80,Contrast=15});
        Expect("alpha",mixed[23]==137&&mixed.Skip(16).Take(4).SequenceEqual(values.Skip(16).Take(4)),"半透明像素保留 alpha，全透明像素完整保留");
        var line=new byte[101*4];
        for(int i=0;i<101;i++){line[i*4]=line[i*4+1]=line[i*4+2]=i<50?(byte)72:(byte)176;line[i*4+3]=255;}
        var step=Pixels(line,101,1);
        byte[] Detail(int mode,int threshold=0,int amount=100)=>Pixels(ContrastDetail(step,mode,3,amount,threshold));
        Expect("sharp",Detail(0)[49*4]<72&&Detail(0)[200]>176,"锐化使明暗边界变陡");
        Expect("usm",Detail(1)[49*4]<72&&Detail(1)[200]>176&&Detail(1,98).SequenceEqual(line),"USM 阈值抑制低对比细节");
        Expect("blur",Detail(2)[49*4]>72&&Detail(2)[200]<176,"模糊使边界变平缓");
        Expect("zero",Enumerable.Range(0,3).All(i=>Detail(i,0,0).SequenceEqual(line)),"三个模式强度 0 等于原像素");
        var scene=Images.Draw(180,120,d=>{
            d.DrawRectangle(Brushes.Coral,null,new Rect(0,0,180,120));
            d.DrawRectangle(Brushes.Blue,null,new Rect(0,0,20,120));
        });
        var zone=new RectangleGeometry(new Rect(50,20,80,80));
        var baseSpot=new Adjustments{Border=0,Darkness=0};
        byte[] Spot(Adjustments p)=>Pixels(SpotResult(scene,zone,p,"#135743",1));
        var reference=Pixels(scene);var plain=Spot(baseSpot);int mid=4*(60*180+90);
        Expect("spot.identity",plain.SequenceEqual(reference),"零强度聚光与原图一致");
        var fill=Spot(baseSpot with{Back="#03AC9D",Darkness=100});
        Expect("spot.fill",fill.Take(3).SequenceEqual(new byte[]{157,172,3})&&fill.Skip(mid).Take(4).SequenceEqual(reference.Skip(mid).Take(4)),"自定义背景色只覆盖选区外");
        var desat=Spot(baseSpot with{Gray=true});
        Expect("spot.gray",desat[0]==desat[1]&&desat[1]==desat[2]&&desat[mid]!=desat[mid+1],"背景去色，内部保留原色");
        var soft=Spot(baseSpot with{BackBlur=5});
        Expect("spot.blur",soft[19*4]<255&&soft[19*4]>80&&soft[mid]==reference[mid],"外部模糊但中心清晰");
        var mask=Spot(baseSpot with{Feather=6,Darkness=100,Back="#000000"});
        int red=(180*60+50)*4+2;
        Expect("spot.feather",mask[red]>70&&mask[red]<200&&mask[mid+2]==255,"羽化过渡不遮挡中心");
        Expect("spot.outline",!Spot(baseSpot with{Border=4,PenColor=true}).SequenceEqual(reference),"聚光轮廓描边");
        var board=new Artboard(scene){testing=true};
        board.SetArea(new Rect(50,20,80,80),zone);
        board.FilterSelection(b=>ColorAdjust(b,new(){Red=-80}));
        var result=Pixels(board.Render());
        Expect("area",result[0]==reference[0]&&result[mid+2]==175&&result[mid+1]==reference[mid+1],"只修改选区中的红色通道");
        board.Run("undo");Expect("undo",Pixels(board.Render()).SequenceEqual(reference),"局部调整一键撤销");
        var sampleEdge=Pixels(new byte[]{0,0,0,255, 16,16,16,255, 80,80,80,255, 0,0,0,255},4,1);
        var anti=Pixels(board.FillPixels(sampleEdge,new Point(0,0),true,0,false,true));
        Expect("antialias",anti[3]==0&&anti[7]==128&&anti[11]==255&&anti[15]==255,"透明边缘 16 级色差按 50% 覆盖，保持断开的区域");
        var all=Pixels(board.FillPixels(sampleEdge,new Point(0,0),true,18,true,false));
        Expect("tolerance",all[3]==0&&all[7]==0&&all[11]==255&&all[15]==0,"全图容差消除断开区域");
        Expect("mask",MaskStroke(25)==4&&MaskStroke(50)==8&&MaskStroke(75)==12,"三档模糊与像素化强度");
        var profile=new Adjustments{Red=25,BackBlur=80,SoftRadius=19,Gamma=150,Gray=true,PenColor=true,Split=true};
        Expect("store",profile==JsonSerializer.Deserialize<Adjustments>(JsonSerializer.Serialize(profile)),"滤镜配置序列化与读回");
        Expect("reset",profile.Restore("color").Red==0&&profile.Restore("color").BackBlur==80&&profile.Restore("spotsettings").BackBlur==0&&profile.Restore("details").SoftRadius==6,"独立重置色彩、聚光、锐化参数");
    }
}
