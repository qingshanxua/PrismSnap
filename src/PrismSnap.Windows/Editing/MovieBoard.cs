using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PrismSnap;
public partial class Artboard
{
    // Only the transparent annotation plane is embedded in a movie project.
    // The source frame is used behind the editing surface for positioning.
    BitmapSource? videoPlate;
    void PaintMovieMask(DrawingContext dc,Mark m)
    {
        if(videoPlate==null)return;
        var rect=Rect.Intersect(m.Box,Page);if(rect.IsEmpty||rect.Width<2||rect.Height<2)return;
        var pos=PixelBox(rect);int w=pos.Width,h=pos.Height;
        var snippet=new CroppedBitmap(videoPlate,pos);
        int r=Math.Clamp((int)m.Line*3,3,128);
        if(m.Kind=="softtrack"){
            var data=Pixels(snippet);BoxBlur(data,w,h,r);dc.DrawImage(Pixels(data,w,h),rect);
        }else{
            int bw=Math.Max(1,w/r),bh=Math.Max(1,h/r);
            var tile=Images.Draw(bw,bh,d=>d.DrawImage(snippet,new Rect(0,0,bw,bh)));
            var group=new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group,BitmapScalingMode.NearestNeighbor);
            using(var g=group.Open())g.DrawImage(tile,rect);dc.DrawDrawing(group);
        }
        dc.DrawRectangle(null,new Pen(Brush("#B6107565"),1/zoom){DashStyle=DashStyles.Dash},rect);
    }
    static Artboard NewMovieBoard(BitmapSource frame,MovieOverlay? previous)
    {
        Artboard art;
        if(previous==null)art=new Artboard(Images.Draw(frame.PixelWidth,frame.PixelHeight,_=>{}));
        else{
            string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".prism");
            try{File.WriteAllBytes(path,previous.Project);art=LoadProject(path);}
            finally{if(File.Exists(path))File.Delete(path);}
        }
        art.videoPlate=frame;art.PickTool("arrow");
        art.rail["crop"].button.IsEnabled=false;
        art.rail["crop"].button.ToolTip="视频绘图层需要保持原始尺寸";
        return art;
    }
    MovieOverlay PackMovie()
    {
        if(videoPlate==null||W!=videoPlate.PixelWidth||H!=videoPlate.PixelHeight)throw new InvalidOperationException("视频图层尺寸已改变，请撤销尺寸更改。");
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".prism");
        try{
            SaveProject(path);
            var masks=marks.Where(m=>m.Kind is "pixeltrack" or "softtrack").Select(m=>{
                var r=Rect.Intersect(m.Box,Page);
                if(r.IsEmpty||r.Width<2||r.Height<2)return null;
                var rect=PixelBox(r);
                return new MovieMask(rect.X,rect.Y,rect.Width,rect.Height,Math.Clamp((int)m.Line*3,3,128),m.Kind=="pixeltrack");
            }).OfType<MovieMask>().ToList();
            return new(Images.Bytes(Render()),File.ReadAllBytes(path),masks);
        }finally{if(File.Exists(path))File.Delete(path);}
    }
    internal static MovieOverlay? DrawingDialog(Window owner,BitmapSource frame,MovieOverlay? previous)
    {
        var art=NewMovieBoard(frame,previous);
        var box=new DockPanel();
        var win=new Window{Content=box,Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title="视频绘图层   ·   棱镜截图",
            Background=Brushes.White,FontSize=13,FontFamily=owner.FontFamily,Width=Math.Min(1220,SystemParameters.WorkArea.Width),Height=Math.Min(766,SystemParameters.WorkArea.Height)};
        if(App.Testing){win.ShowActivated=false;win.ShowInTaskbar=false;win.Opacity=0;}
        MovieOverlay? result=null;
        var prompt=Kit.T("在当前帧上标注。模糊与马赛克按每一帧的实际内容处理。",12,Kit.Muted);
        void Apply(){
            try{result=art.PackMovie();win.DialogResult=true;}
            catch(Exception ex){prompt.Text=ex.GetBaseException().Message;}
        }
        var bar=new DockPanel{Margin=new Thickness(13,10,13,10)};
        var apply=Kit.Btn("应用绘图层",Apply,"primary");
        var right=Kit.Row(Kit.Btn("取消",win.Close),apply);
        DockPanel.SetDock(right,Dock.Right);bar.Children.Add(right);
        var left=Kit.Row(Kit.Btn("撤销",()=>art.Run("undo")),Kit.Btn("重做",()=>art.Run("redo")),Kit.Btn("样式…",()=>art.Run("style")),Kit.Rule());
        DockPanel.SetDock(left,Dock.Left);bar.Children.Add(left);bar.Children.Add(prompt);DockPanel.SetDock(bar,Dock.Top);box.Children.Add(bar);box.Children.Add(art);
        art.UseDrawingKeys(win,Apply,null);
        return win.ShowDialog()==true?result:null;
    }
    internal static void VerifyMovieBoard(BitmapSource img,string folder)
    {
        var board=NewMovieBoard(img,null);
        board.LocalFilter("blur",new Rect(30,20,138,46));
        board.LocalFilter("mosaic",new Rect(191,102,104,60));
        board.Add(new(){Kind="arrow",A=new Point(20,23),B=new Point(155,98)});
        board.Add(new(){Kind="step",A=new Point(18,112),B=new Point(65,159),Text="2"});
        board.Add(new(){Kind="boxtext",A=new Point(286,52),B=new Point(458,141),Text="说明",Solid=true});
        var stored=board.PackMovie();
        var roundtrip=NewMovieBoard(img,stored);
        if(roundtrip.marks.Count!=5||stored.Masks.Count!=2||stored.Masks[0].Mosaic||!stored.Masks[1].Mosaic||Pixels(roundtrip.source).Any(x=>x!=0)||
            !Pixels(board.Render()).SequenceEqual(Pixels(roundtrip.Render())))throw new InvalidDataException("视频绘图工程回读失败。");
        File.WriteAllBytes(Path.Combine(folder,"video-overlay.png"),stored.Png);
        if(stored.Display(img.PixelWidth,img.PixelHeight).Source==null)throw new InvalidDataException("合成图层为空。");
        for(int i=1;i<=12;i++)if(!board.DrawingKeys((Key)((int)Key.F1+i-1),ModifierKeys.None))throw new InvalidDataException("绘图键 F"+i);
    }
    internal bool DrawingKeys(Key key,ModifierKeys mods)
    {
        if(mods==ModifierKeys.Alt){
            if(key==Key.C){Run("swatches");return true;}
            if(key==Key.K&&videoPlate==null){Run("extend");return true;}
            return false;
        }
        if(mods!=ModifierKeys.None&&mods!=ModifierKeys.Control)return false;
        bool ctrl=mods==ModifierKeys.Control;
        string? code=(ctrl,key) switch{
            (false,Key.F1)=>"move",(false,Key.F2)=>"selectrect",(false,Key.F3)=>"boxtext",(false,Key.F4)=>"text",
            (false,Key.F5)=>"step",(false,Key.F6)=>"line",(false,Key.F7)=>"pen",(false,Key.F8)=>"polyline",
            (_,Key.F9)=>"rect",(_,Key.F10)=>"ellipse",(false,Key.F11)=>"marker",(false,Key.F12)=>"highlight",
            (true,Key.F3)=>"ovaltext",(true,Key.F6)=>"wave",(true,Key.F7)=>"eraser",(true,Key.F8)=>"polygon",_=>null
        };
        if(code==null)return false;
        PickTool(code);
        if(key is Key.F9 or Key.F10 || ctrl&&key==Key.F8)solidBox.IsChecked=filled=ctrl;
        return true;
    }
}