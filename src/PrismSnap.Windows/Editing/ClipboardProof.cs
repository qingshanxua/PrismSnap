using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;

namespace PrismSnap;
public partial class Artboard
{
    internal static void ProveClipboard(string root)
    {
        if(Images.LocalClipboard==null)throw new InvalidOperationException();
        using var log=new StreamWriter(Path.Combine(root,"clipboard.tsv")){AutoFlush=true};
        void Check(string id,bool pass,string info){
            log.WriteLine($"clip.{id}\t{(pass?"PASS":"FAIL")}\t{info}");
            if(!pass)throw new InvalidDataException(info);
        }
        var old=Images.PrepareClipboard;
        try{
            var b=Raster(184,108,d=>{d.DrawRectangle(Brushes.Teal,null,new Rect(0,0,164,100));d.DrawRectangle(Brushes.Tomato,null,new Rect(48,16,92,52));});
            var stats=PixelFacts(b);
            Check("count",stats.count==2&&stats.clear==184*108-164*100,"统计两种可见颜色与透明像素数量");
            Images.Copy(b);
            Check("formats",Images.LocalClipboard.ContainsImage()&&Images.Data("PNG") is Stream,"写入标准图像和 PNG 数据");
            Check("png",Pixels(Images.Paste()!).SequenceEqual(Pixels(b)),"透明图像 PNG 逐像素回读");
            Check("repeat",Pixels(Images.Paste()!).SequenceEqual(Pixels(b)),"再次粘贴时归零数据流");
            var board=new Artboard(b){testing=true};
            board.Run("select");Check("all",board.HasSelection&&board.Selected.Width==184&&board.Selected.Height==108,"全选画面");
            board.Run("copy");
            Check("allPixels",Pixels(Images.Paste()!).SequenceEqual(Pixels(b)),"复制全选区");
            var r=new Rect(24,16,100,80);board.SetArea(r,new EllipseGeometry(r));
            var a=board.SelectionOrAll();board.Run("cut");
            Check("mask",Pixels(Images.Paste()!).SequenceEqual(Pixels(a))&&Images.Paste()!.PixelWidth==100&&Images.Paste()!.PixelHeight==80,"椭圆遮罩剪切按包围框复制透明图");
            Check("hole",Pixels(board.Render())[4*(50*184+65)+3]==0,"剪切后对应区域清空");
            board.Run("undo");Check("undo",Pixels(board.Render()).SequenceEqual(Pixels(b)),"撤销剪切恢复原图");
            board.Run("paste");Check("paste",board.marks.Count==1&&board.marks[0].Picture!=null,"图片粘贴为可移动对象");
            var m=new Artboard(b){testing=true};
            m.Add(new Mark{Kind="arrow",A=new Point(25,23),B=new Point(120,80),Line=4});m.SelectMark(0);
            m.Run("copy");Check("token",Images.Data(MarkFormat) is string&&Images.LocalClipboard.ContainsImage(),"可编辑标注带本进程标识和位图");
            var second=new Artboard(b){testing=true};second.Run("paste");
            Check("mark",second.marks.Count==1&&second.marks[0].Kind=="arrow"&&second.marks[0].A==new Point(39,37),"标签间粘贴保留类型并产生偏移");
            m.Run("cut");Check("objectCut",m.marks.Count==0,"剪切标注移除源对象");
            m.Run("undo");Check("objectUndo",m.marks.Count==1,"撤销标注剪切");
            Images.LocalClipboard=new DataObject();Images.LocalClipboard.SetText("示例 · Prism 42");
            Check("stale",!m.PasteMark(),"文本替换剪贴板后旧标注不会重现");
            second.Run("paste");Check("text",second.marks[^1].Kind=="text"&&second.marks[^1].Text=="示例 · Prism 42","中英文剪贴板转为可编辑文字");
            Images.LocalClipboard=new DataObject();Images.LocalClipboard.SetFileDropList(new System.Collections.Specialized.StringCollection{Path.Combine(root,"a.png"),Path.Combine(root,"b.jpg")});
            Check("files",Images.FileData().Length==2&&Path.GetFileName(Images.FileData()[1])=="b.jpg","文件列表保留顺序");
            var chart=Raster(300,20,d=>d.DrawRectangle(new LinearGradientBrush(Colors.Red,Colors.Blue,0),null,new Rect(0,0,300,20)));
            Images.PrepareClipboard=src=>Reduce(src,8,true);var u=new Artboard(chart){testing=true};u.Run("copy");
            Check("indexed",PixelFacts(chart).count>8&&PixelFacts(Images.Paste()!).count<=8,"编辑器复制遵循调色板转换选项");
        }finally{
            Images.LocalClipboard=new DataObject();Images.PrepareClipboard=old;localCopy=null;clipboardMark=null;
        }
    }
}
