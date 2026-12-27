using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    internal static void VerifyMarkDetails(string path)
    {
        using var log=new StreamWriter(Path.Combine(path,"objects.tsv")){AutoFlush=true};
        var failed=new List<string>();
        void Check(string key,bool ok,string note){
            log.WriteLine($"mark.{key}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)failed.Add(key+" "+note);
        }
        var set=new InkSet(null);
        set.Change("add","#05abdd");Check("swatch.add",set.Index==8&&set.Values.Last()=="#05ABDD","追加预设并转大写");
        set.Change("insert","#604321");Check("swatch.insert",set.Index==8&&set.Values[9]=="#05ABDD","在当前项前插入");
        set.Change("edit","#793CDE");Check("swatch.edit",set.Values[8]=="#793CDE","自定义色值修改");
        set.Change("up");Check("swatch.up",set.Index==7&&set.Values[7]=="#793CDE","移入工具栏前八项");
        set.Change("down");Check("swatch.down",set.Index==8&&set.Values[8]=="#793CDE","向后移位");
        set.Change("delete");Check("swatch.delete",!set.Values.Contains("#793CDE"),"仅删除选中预设");
        set.Change("reset");Check("swatch.reset",set.Values.SequenceEqual(InkSet.Defaults),"还原预设颜色");
        Check("swatch.reject",new InkSet(new[]{"!", "#no-color"}).Values.Count==8,"异常色卡数据回退默认值");
        var b=new Artboard(Raster(210,146,_=>{})){testing=true};
        var seed=new Mark{Kind="line",A=new Point(32,29),B=new Point(151,100),Line=3,Ink="#087A81",Size=17};
        var s=new Appearance{SeparateColors=true,Fore="#D3F6E4",Border="#CE4731",Background="#153A4A"};
        byte[] Render(Mark mark){
            b.marks.Clear();b.marks.Add(mark);return Pixels(b.Render());
        }
        void Variants(string name,int count,Func<int,Mark> make,string label)
        {
            var seen=new List<byte[]>();
            for(int i=0;i<count;i++){
                var value=Render(make(i));
                Check(name+"."+i,value.Any(n=>n>0)&&!seen.Any(x=>value.SequenceEqual(x)),label+" "+(i+1)+" 渲染非空，与其他同类结果不同");
                seen.Add(value);
            }
        }
        Variants("bracket",4,i=>seed with{Kind="bracket",Style=new(){Bracket=i}},"括号形状");
        Variants("bracketH",4,i=>seed with{Kind="bracket",Style=new(){Bracket=i,HorizontalBracket=true}},"横向括号形状");
        var brace=seed with{Kind="bracket",Style=new(){Bracket=0}};
        b.PlaceBracket(brace,new Point(20,32),new Point(172,48),true);
        var snap=Render(brace);
        int AlphaAt(int x,int y)=>snap[(y*210+x)*4+3];
        Check("bracketAcross",brace.Style.HorizontalBracket&&brace.Box.Width==152&&brace.Box.Height<25&&AlphaAt(96,32)>200&&AlphaAt(96,54)==0&&AlphaAt(172,52)>200,"Ctrl 横拖，核验水平主线、端点和开口");
        b.PlaceBracket(brace,new Point(201,135),new Point(208,15),true);snap=Render(brace);
        Check("bracketUp",!brace.Style.HorizontalBracket&&brace.Box.Right<=210&&brace.Box.Height==120&&AlphaAt(182,70)>150&&AlphaAt(200,70)==0,"Ctrl 向上拖，靠近右边界时内缩，核验竖直侧边和开口");
        b.PlaceBracket(brace,new Point(12,18),new Point(120,35),false);
        Check("bracketFree",!brace.Style.HorizontalBracket&&brace.Box==new Rect(12,18,108,17),"松开 Ctrl 恢复自由拖动和当前方向");
        Variants("pattern",5,i=>seed with{Kind="wave",Style=new(){Pattern=i}},"花样线条");
        Variants("head",5,i=>seed with{Style=new(){Head=i}},"箭头和端点");
        Variants("dash",5,i=>seed with{Style=new(){Dash=i}},"虚线");
        Variants("cap",3,i=>seed with{Line=12,Style=new(){Ends=i}},"笔触端点");
        var poly=seed with{Line=9,Kind="polyline",Path=new(){new Point(15,25),new Point(125,96),new Point(176,32)}};
        Variants("join",3,i=>poly with{Style=new(){Join=i}},"转折连接");
        Variants("badge",5,i=>seed with{A=new Point(60,28),B=new Point(121,89),Text="3",Kind="step",Style=new(){Badge=i}},"编号样式");
        Variants("icon",21,i=>seed with{Kind="pointer",Style=new(){Cursor=i}},"鼠标或图标");
        Variants("click",3,i=>seed with{Kind="pointer",Style=new(){Click=i}},"鼠标点击高亮");
        Variants("shape",3,i=>seed with{Kind="highlight",Style=new(){HighlightShape=i,Radius=20}},"荧光形状");
        Variants("vertical",3,i=>seed with{Kind="boxtext",Text="字形",Style=s with{VerticalText=i}},"文本框垂直对齐");
        Variants("textalign",3,i=>seed with{Kind="ovaltext",Text="示例",Style=s with{Align=i}},"椭圆文字水平对齐");
        Variants("linecaption",3,i=>seed with{Kind="arrow",Text=i==0?"":"宽度",Style=new(){ArrowText=i==1}},"无字、跟随连线、水平文字");
        Variants("highlight",4,i=>seed with{Kind="highlight",Style=s with{Inset=i>0?8:0,HighlightBorder=i>1,Feather=i>2?5:0}},"缩进、框线与柔化");
        Variants("gradient",2,i=>seed with{Kind="rect",Solid=true,Style=s with{Gradient=i!=0}},"纯色与渐变填充");
        Variants("solid",2,i=>seed with{Kind="ellipse",Solid=i==1,Style=s},"空心与实心椭圆");
        Variants("poly",3,i=>poly with{Kind="polygon",Solid=i>0,Style=s with{Smooth=i==2}},"多边形轮廓、实心和平滑");
        Variants("closed",2,i=>poly with{Style=new(){Closed=i==1}},"折线封闭");
        Variants("tip",2,i=>poly with{Kind="marker",Line=6,Style=new(){Ends=i}},"荧光笔圆头与平头");
        Variants("glow",2,i=>seed with{Kind="magnify",Style=new(){LensGlow=i==1}},"放大镜高亮");
        Variants("shade",4,i=>seed with{Kind="rect",Solid=true,Style=s with{Shadow=i>0,Depth=7,ShadeX=i>1?-7:4,ShadowBlur=i==3?6:0}},"独立阴影方向与柔化");
        Variants("style",5,i=>seed with{Kind="text",Text="Prism",Style=s with{Strike=i==1,Underline=i==2,Italic=i==3,Rotation=i==4?22:0}},"文字修饰");
        var art=new Artboard(Images.Draw(130,100,_=>{},Brushes.White)){testing=true,start=new Point(45,60)};
        art.Dab(new Mark{Kind="eraser",Line=8,Path=new(){art.start},Ink="#006C56",Style=new(){EraseColor=true,Feather=8}});
        var flat=Pixels(art.Render());Check("eraser",flat[4*(60*130+45)+2]==0&&flat[4*(60*130+57)+2] is >0 and <255,"橡皮擦颜色与柔化");
        art.Run("undo");Check("eraserUndo",Pixels(art.Render()).All(v=>v==255),"撤销橡皮擦恢复白色");
        var top=seed with{Kind="rect",Solid=true};var low=seed with{Kind="ellipse",Ink="#B280F1",Solid=true};
        var layered=new Artboard(Images.Draw(210,146,_=>{},Brushes.White)){testing=true};
        layered.Add(top);layered.Add(low);layered.SelectMark(0);layered.ArrangeLayer(true);
        Check("front",layered.marks[^1]==top,"选中对象置顶");layered.ArrangeLayer(false);
        Check("back",layered.marks[0]==top,"选中对象置底");
        foreach(string op in new[]{"swap","horizontal","vertical","flipx","flipy","right90","left90","straight"}){
            var probe=seed with{Style=s with{Rotation=op=="straight"?60:0}};
            layered.marks.Clear();layered.marks.Add(probe);layered.SelectMark(0);layered.TransformGroup(op);
            var change=layered.marks[0];
            bool ok=op switch{"swap"=>change.A==probe.B&&change.B==probe.A,"horizontal"=>change.B.Y==probe.A.Y,"vertical"=>change.B.X==probe.A.X,"flipx"=>change.Style.MirrorX,"flipy"=>change.Style.MirrorY,"right90"=>change.Style.Rotation==90,"left90"=>change.Style.Rotation==-90,_=>change.Style.Rotation==0};
            Check(op,ok,"几何变换 "+op);
        }
        foreach(string op in new[]{"left","right","top","bottom","centerX","centerY","size","width","height"}){
            layered.marks.Clear();layered.marks.Add(top);layered.marks.Add(low with {A=new(45,24),B=new(130,55)});
            layered.SelectMark(0);layered.ToggleMark(1);layered.TransformGroup(op);
            var a=layered.marks[0].Box;var other=layered.marks[1].Box;
            bool ok=op switch{"left"=>a.Left==other.Left,"right"=>a.Right==other.Right,"top"=>a.Top==other.Top,"bottom"=>a.Bottom==other.Bottom,"centerX"=>Center(a).X==Center(other).X,"centerY"=>Center(a).Y==Center(other).Y,"size"=>a.Size==other.Size,"width"=>a.Width==other.Width,_=>a.Height==other.Height};
            Check("align."+op,ok,"选择两个对象对齐 "+op);
        }
        var sample=new Artboard(App.DecorSample()){testing=true};
        sample.Add(seed with{Kind="arrow",A=new(378,206),B=new(566,135),Text="设计评审",Ink="#E5F5CD",Style=s with{Head=1,Shadow=true,Depth=4,ShadeX=3,ShadowBlur=3}});
        sample.Add(seed with{Kind="bracket",A=new(25,61),B=new(41,208),Ink="#9DE7CA",Style=new(){Bracket=2}});
        sample.Add(seed with{Kind="wave",A=new(74,325),B=new(335,325),Ink="#FFE6BB",Style=new(){Pattern=1}});
        sample.Add(seed with{Kind="boxtext",Text="重点记录",A=new(378,240),B=new(585,295),Ink="#FFFFFF",Style=s with{Align=1,Border="#93EED9",Radius=12,Shadow=true,ShadowBlur=6}});
        var file=Path.Combine(path,"details.prism");sample.SaveProject(file);var loaded=LoadProject(file);
        Check("project",sample.marks.SequenceEqual(loaded.marks)&&Pixels(sample.Render()).SequenceEqual(Pixels(loaded.Render())),"带新样式的四个对象逐字段、逐像素回读");
        SavePreview(sample.Render(),Path.Combine(path,"details.png"));
        if(failed.Count>0)throw new InvalidDataException(string.Join(" • ",failed));
    }
}
