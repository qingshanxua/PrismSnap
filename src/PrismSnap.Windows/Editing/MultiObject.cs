using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
namespace PrismSnap;

public partial class Artboard
{
    private readonly HashSet<int> groupSelection=new();
    private BitmapSource? cloneImage;
    private double cloneHardness=1;
    private bool selectMore;
    private Geometry? initialMask;
    private void ToggleMark(int index)
    {
        if(index<0)return;
        if(Active==null){SelectMark(index);return;}
        if(index==picked&&groupSelection.Count>0){picked=groupSelection.First();groupSelection.Remove(picked);}
        else if(index!=picked&&!groupSelection.Remove(index))groupSelection.Add(index);
        status.Text=$"选中 {groupSelection.Count+1} 个对象，右键对齐或调整大小";view.InvalidateVisual();
    }
    private void TransformGroup(string op)
    {
        if(Active is not {} a)return;
        bool visual=op is "left" or "right" or "top" or "bottom" or "centerX" or "centerY";
        Rect anchor=visual?VisualBox(a):a.Box;
        var selected=groupSelection.Append(picked).ToHashSet();SavePoint();
        if(op=="merge")
        {
            var merged=Raster(W,H,dc=>{dc.DrawImage(source,Page);for(int i=0;i<marks.Count;i++)if(selected.Contains(i))DrawMark(dc,marks[i]);});
            source=Normalize(Images.WithResolution(merged,source.DpiX));marks=marks.Where((m,i)=>!selected.Contains(i)).ToList();ClearPick();Notify();return;
        }
        foreach(var i in selected)
        {
            var m=marks[i];var b=visual?VisualBox(m):m.Box;
            marks[i]=op switch{
                "left"=>m.Translate(new Vector(anchor.X-b.X,0)),
                "right"=>m.Translate(new Vector(anchor.Right-b.Right,0)),
                "top"=>m.Translate(new Vector(0,anchor.Y-b.Y)),
                "bottom"=>m.Translate(new Vector(0,anchor.Bottom-b.Bottom)),
                "centerX"=>m.Translate(new Vector(Center(anchor).X-Center(b).X,0)),
                "centerY"=>m.Translate(new Vector(0,Center(anchor).Y-Center(b).Y)),
                "width"=>Scale(m,new Vector(anchor.Width-b.Width,0)),
                "height"=>Scale(m,new Vector(0,anchor.Height-b.Height)),
                "size"=>Scale(m,new Vector(anchor.Width-b.Width,anchor.Height-b.Height)),
                "swap"=>m with{A=m.B,B=m.A,Path=m.Path?.AsEnumerable().Reverse().ToList()},
                "horizontal"=>m with{B=new Point(m.B.X,m.A.Y)},
                "vertical"=>m with{B=new Point(m.A.X,m.B.Y)},
                "flipx"=>m with{Style=m.Style with{MirrorX=!m.Style.MirrorX}},
                "flipy"=>m with{Style=m.Style with{MirrorY=!m.Style.MirrorY}},
                "right90"=>m with{Style=m.Style with{Rotation=(m.Style.Rotation+90)%360}},
                "left90"=>m with{Style=m.Style with{Rotation=(m.Style.Rotation-90)%360}},
                "straight"=>m with{Style=m.Style with{Rotation=0}},
                _=>m};
        }
        Notify();
    }
    private void GroupMenu(ContextMenu menu,Mark a)
    {
        Item(menu,"样式与阴影…",StylePanel);
        if(AcceptsText(a)){
            Item(menu,a.Text.Length==0?"插入线条文字…":"编辑线条文字…",LineCaption);
            Item(menu,a.Style.ArrowText?"文字保持水平":"文字沿线条方向",()=>Edit(a with{Style=a.Style with{ArrowText=!a.Style.ArrowText}}));
        }
        if(groupSelection.Count>0)
        {
            var arrange=new MenuItem{Header=$"对齐与尺寸（{1+groupSelection.Count} 个）"};
            foreach(var (id,title) in new[]{("left","左对齐"),("right","右对齐"),("top","顶部对齐"),("bottom","底部对齐"),("centerX","水平居中"),("centerY","垂直居中"),("width","相同宽度"),("height","相同高度"),("size","相同大小")})
            {
                var sub=new MenuItem{Header=title};sub.Click+=(_,_)=>TransformGroup(id);arrange.Items.Add(sub);
            }
            menu.Items.Add(arrange);
        }
        var flip=new MenuItem{Header="旋转与翻转"};
        foreach(var (id,title) in new[]{("flipx","水平翻转"),("flipy","垂直翻转"),("left90","左转 90°"),("right90","右转 90°"),("straight","恢复角度")})
        {
            var sub=new MenuItem{Header=title};sub.Click+=(_,_)=>TransformGroup(id);flip.Items.Add(sub);
        }
        menu.Items.Add(flip);
        if(a.Kind is "line" or "arrow" or "elbow" or "wave")
        {
            Item(menu,"交换端点",()=>TransformGroup("swap"));Item(menu,"水平放置",()=>TransformGroup("horizontal"));Item(menu,"垂直放置",()=>TransformGroup("vertical"));
        }
        Item(menu,"选中所有标注",()=>{groupSelection.Clear();for(int i=0;i<marks.Count;i++)if(i!=picked)groupSelection.Add(i);view.InvalidateVisual();});
        Item(menu,"与底图合并选中对象",()=>TransformGroup("merge"));
    }
    private void MoveGroup(Mark moved)
    {
        if(Active is not {} origin)return;
        if(groupSelection.Count==0){Edit(moved);return;}
        Vector delta=moved.A-origin.A;SavePoint();
        foreach(var i in groupSelection)marks[i]=marks[i].Translate(delta);
        marks[picked]=moved;Notify();
    }
    private Func<OpenFileDialog,bool>? CloneSourcePath;
    private void CloneSettings()
    {
        var panel=new StackPanel();var sheet=Sheet("仿制图章",panel,Window.GetWindow(this),505);
        BitmapSource? external=cloneImage;
        var strength=Numeric(panel,"笔刷硬度  %",(int)(cloneHardness*100));
        var diameter=Numeric(panel,"笔刷直径  px",Math.Max(1,(int)Math.Round(line*4)));
        var picture=new Image{Source=external??Render(),Stretch=Stretch.Uniform,Cursor=Cursors.Cross};
        var scroll=new ScrollViewer{Content=picture,Height=Math.Max(110,Math.Min(238,SystemParameters.WorkArea.Height-420)),Background=Checker(),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        double scale=0;
        void ZoomSample(double value){
            scale=value==0?0:Math.Clamp(value,.05,16);
            var src=(BitmapSource)picture.Source;
            double k=scale==0?Math.Min(430.0/src.PixelWidth,scroll.Height/src.PixelHeight):scale/VisualTreeHelper.GetDpi(picture).DpiScaleX;
            picture.Width=src.PixelWidth*k;picture.Height=src.PixelHeight*k;
        }
        picture.PreviewMouseWheel+=(_,args)=>{
            if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;ZoomSample((scale==0?1:scale)*(args.Delta>0?1.2:1/1.2));args.Handled=true;
        };ZoomSample(0);
        var label=Label("单击预览图选取采样位置，或在画布上按 Ctrl 并单击。",12);
        Point? sample=clonePoint;
        picture.MouseLeftButtonDown+=(_,e)=>{
            var b=(BitmapSource)picture.Source;var point=ReadPoint(e,picture);
            double factor=Math.Min(picture.ActualWidth/b.PixelWidth,picture.ActualHeight/b.PixelHeight);
            double x=(point.X-(picture.ActualWidth-b.PixelWidth*factor)/2)/factor;
            double y=(point.Y-(picture.ActualHeight-b.PixelHeight*factor)/2)/factor;
            if(x>=0&&y>=0&&x<b.PixelWidth&&y<b.PixelHeight){sample=new Point((int)x,(int)y);label.Text=$"已采样  X = {(int)x}   Y = {(int)y}";}
        };
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        actions.Children.Add(Btn("本图采样",()=>{external=null;sample=null;picture.Source=Render();ZoomSample(0);label.Text="已选择当前图片";}));
        actions.Children.Add(Btn("选择外部源图…",()=>{
            var d=new OpenFileDialog{Filter=Images.OpenFilter};
            if(!(CloneSourcePath?.Invoke(d)??d.ShowDialog(sheet)==true))return;
            try{
                external=d.FileName.EndsWith(".prism",StringComparison.OrdinalIgnoreCase)?LoadProject(d.FileName).Render():Images.Load(d.FileName);
                picture.Source=external;ZoomSample(0);sample=null;label.Text="单击上方的图片指定采样位置";
            }catch(Exception ex){label.Text=ex.GetBaseException().Message;}
        }));
        actions.Children.Add(Btn("适应",()=>ZoomSample(0)));
        actions.Children.Add(Btn("1∶1",()=>ZoomSample(1)));
        actions.Children.Add(Btn("−",()=>ZoomSample((scale==0?1:scale)/1.25)));
        actions.Children.Add(Btn("+",()=>ZoomSample((scale==0?1:scale)*1.25)));
        actions.Children.Add(Btn("全屏",()=>EffectViewer(sheet,Render(),(BitmapSource)picture.Source)));
        panel.Children.Add(actions);panel.Children.Add(scroll);panel.Children.Add(label);
        Buttons(sheet,panel,"开始仿制",()=>int.TryParse(strength.Text,out int v)&&v>=0&&v<=100&&int.TryParse(diameter.Text,out int d)&&d>0&&d<=2048&&(external==null||sample!=null));
        if(sheet.ShowDialog()!=true)return;
        PickTool("clone");cloneImage=external;clonePoint=sample;cloneHardness=int.Parse(strength.Text)/100d;line=int.Parse(diameter.Text)/4d;
        syncing=true;strokeBox.SelectedItem=(int)line;syncing=false;
    }
    private void AddShape(Rect rect,Geometry? shape)
    {
        if(selectMore&&initialMask!=null)
        {
            var combine=new CombinedGeometry(GeometryCombineMode.Union,initialMask,shape??new RectangleGeometry(rect));
            mask=combine;area=combine.Bounds;
        }
        else{area=rect;mask=shape;}
    }
    private void MarkDiagnostics(string folder)
    {
        using var wr=new StreamWriter(Path.Combine(folder,"drawing.tsv")){AutoFlush=true};
        void Test(string name,bool pass,string note){
            wr.WriteLine($"draw.{name}\t{(pass?"PASS":"FAIL")}\t{note}");
            AssertImage(pass,name+" "+note);
        }
        var b=new Artboard(SampleImage()){testing=true};int index=0;
        foreach(var id in new[]{"boxtext","ovaltext","marker","wave","polyline","line","step","pointer","magnify","rect","callout","pen"})
        {
            var p=new Point(40+index%4*220,60+index/4*158);
            var s=new Appearance{Dash=index%5,Ends=index%3,Italic=true,Underline=true,Strike=index==1,Align=1,Head=3,Badge=3,Cursor=16,Click=1,Smooth=true,
                Shadow=true,Depth=3,Outline=1,Radius=8,Rotation=index==9?12:0,Magnification=2.5};
            string content=id=="step"?"A":id is "boxtext" or "ovaltext" or "callout"?"示例 Aa":"";
            var m=Relayout(new Mark{A=p,B=p+new Vector(123,76),Text=content,Kind=id,Size=19,Style=s,Line=3,Ink="#146856",Path=id is "polyline" or "pen" or "marker"?new(){p,p+new Vector(35,44),p+new Vector(70,14),p+new Vector(131,54)}:null});
            var pixels=Pixels(b.Render());b.Add(m);
            Test(id,!pixels.SequenceEqual(Pixels(b.Render())),"新增样式可见");
            index++;
        }
        var path=Path.Combine(folder,"styles.prism");
        b.SaveProject(path);var copy=LoadProject(path);
        SavePreview(copy.Render(),Path.Combine(folder,"styles.png"));
        Test("roundtrip",Pixels(b.Render()).SequenceEqual(Pixels(copy.Render())),"含 12 个对象的工程重开逐像素一致");
        Test("letters",StepText(1,1)=="A"&&StepText(26,1)=="Z"&&StepText(27,1)=="AA"&&StepText(28,2)=="ab","大小写字母及跨 Z 编号");
        b.SelectMark(9);b.ToggleMark(5);var old=b.marks[5];b.TransformGroup("left");
        // The reference rectangle is rotated 12 degrees. Compute the silhouette
        // independently, so aligning the unrotated x coordinates fails this test.
        var rectangle=b.marks[9].Box;var theta=12*Math.PI/180;
        double expectedLeft=rectangle.X+rectangle.Width*.5-(rectangle.Width*Math.Cos(theta)+rectangle.Height*Math.Sin(theta))*.5;
        Test("left",Math.Abs(b.marks[5].Box.Left-expectedLeft)<.00001&&Math.Abs(expectedLeft-rectangle.Left)>5,"多选以 12° 旋转后的左边缘对齐");b.Run("undo");Test("undo",b.marks[5]==old,"多选撤销");
        b.SelectMark(9);b.ToggleMark(5);b.TransformGroup("size");
        Test("size",Math.Abs(b.marks[5].Box.Width-b.marks[9].Box.Width)<.01,"统一宽高");
        b.TransformGroup("merge");Test("merge",b.marks.Count==10,"只合并选中对象");
        b.selectMore=true;b.initialMask=new RectangleGeometry(new Rect(0,0,5,5));b.AddShape(new Rect(20,20,5,5),null);
        Test("islands",b.Region.FillContains(new Point(3,3))&&b.Region.FillContains(new Point(22,22))&&!b.Region.FillContains(new Point(9,9)),"多个不连续选区");
        var c=new Artboard(Raster(100,100,dc=>dc.DrawRectangle(Brushes.Blue,null,new Rect(0,0,100,100)))) {testing=true};
        c.cloneImage=Raster(30,30,dc=>dc.DrawRectangle(Brushes.Red,null,new Rect(0,0,30,30)));
        c.start=new Point(50,50);c.clonePoint=new Point(15,15);c.cloneHardness=.5;
        c.Dab(new Mark{Kind="clone",Line=6,Path=new(){c.start}});
        var px=Pixels(c.Render());Test("externalClone",px[(50*100+50)*4+2]==255&&px[(50*100+60)*4+2] is >0 and <255&&px[(50*100+70)*4+2]==0,"外部图源与软边");
    }
}
