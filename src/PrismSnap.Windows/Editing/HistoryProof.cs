using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;

namespace PrismSnap;

public partial class Artboard
{
    internal static void HistoryProof(string root)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var path=Directory.CreateDirectory(Path.Combine(root,"history")).FullName;
        using var log=new StreamWriter(Path.Combine(path,"checks.tsv")){AutoFlush=true};
        void Check(string id,bool ok,string note){
            log.WriteLine($"history.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        var picture=Images.Draw(256,138,dc=>dc.DrawRectangle(Brushes.Cornsilk,null,new Rect(14,8,45,93)),Brushes.Teal);
        Mark Label(int id)=>new(){Kind="rect",A=new Point(12+id,15),B=new Point(41+id,70),Ink="#CC3153",Solid=true};
        var board=new Artboard(picture){testing=true};
        var changes=new List<bool>();
        board.Changed+=()=>changes.Add(board.Dirty);
        board.Add(Label(1));board.Run("undo");board.Run("redo");
        Check("opened",changes.SequenceEqual(new[]{true,false,true}),"新打开底图，新增标注、撤销、重做按序触发已改动、已还原、已改动");
        string first=Path.Combine(path,"saved.prism");
        board.SaveProject(first);
        var saved=board.Render();
        Check("save",!board.Dirty&&DialogProof.Same(saved,LoadProject(first).Render()),"实际保存工程，重新载入后所有像素相同");
        board.Add(Label(25));board.Add(Label(50));board.Run("undo");
        Check("partial",board.Dirty&&board.marks.Count==2,"撤销一步，仍有一次改动未保存");
        board.Run("undo");
        Check("exact",!board.Dirty&&DialogProof.Same(board.Render(),saved)&&changes.Last()==false,"精确返回保存点时标签恢复已保存状态");
        board.Run("undo");Check("older",board.Dirty&&board.marks.Count==0,"撤销到保存点以前，同样需要保存");
        board.Run("redo");Check("redo",!board.Dirty&&DialogProof.Same(saved,board.Render()),"重做到保存点，标记与图像一致");
        board.Run("undo");board.Add(Label(100));board.Run("redo");
        Check("branch",board.Dirty&&board.future.Count==0&&board.marks.Count==1&&!DialogProof.Same(saved,board.Render()),"撤销后在同样深度新建分支，旧重做记录失效");
        board.SaveProject(first);
        board.Add(Label(15));
        string other=Path.Combine(path,"copy.prism");
        board.WriteProjectCopy(other);
        Check("copy",board.Dirty&&LoadProject(other).marks.Count==2&&LoadProject(first).marks.Count==1,"只导出工程副本，未保存状态不变，原件与副本各自保留内容");
        board.Run("undo");Check("copyUndo",!board.Dirty,"导出副本没有移动保存点");
        var fork=board.Duplicate();
        fork.Add(Label(32));fork.Run("undo");
        Check("new",fork.Dirty&&DialogProof.Same(board.Render(),fork.Render()),"未命名的复制标签撤销到起点后仍需保存");
        board.Dirty=true;board.Add(Label(55));board.Run("undo");
        Check("detach",board.Dirty,"与磁盘原文件解绑后，撤销不清除未保存标记");
        board.Dirty=false;board.Add(Label(67));
        var collision=Directory.CreateDirectory(Path.Combine(path,"collision.prism")).FullName;
        bool failed=false;
        try{board.SaveProject(collision);}
        catch(IOException){failed=true;}
        catch(UnauthorizedAccessException){failed=true;}
        Check("failure",failed&&board.Dirty&&!Directory.EnumerateFiles(path,"*.tmp").Any(),"保存目标是文件夹时提交失败，保留未保存提示并清理临时工程");
        board.Run("undo");Check("failureUndo",!board.Dirty,"保存失败没有改变先前保存点");
        board.Add(Label(57));board.SaveProject(first);board.Run("undo");board.Run("redo");
        Check("resave",!board.Dirty&&DialogProof.Same(LoadProject(first).Render(),board.Render()),"在新位置保存后往返撤销和重做，编辑状态与磁盘一致");

        var transient=new WriteableBitmap(2,1,96,96,PixelFormats.Pbgra32,null);
        void Mutate(byte color)=>transient.WritePixels(new Int32Rect(0,0,2,1),new byte[]{0,color,0,255,15,0,33,255},8,0);
        Mutate(71);var v1=Normalize(transient);Mutate(91);var v2=Normalize(transient);
        var green=new byte[8];v1.CopyPixels(green,8,0);int start=green[1];v2.CopyPixels(green,8,0);
        Check("mutable",start==71&&green[1]==91&&v1!=v2,"同一可变图像连续提交，源像素改变后不复用旧内容");
        Check("cache",ReferenceEquals(Normalize(picture),board.source)&&picture.IsFrozen,"冻结的预乘透明度图像重复转换后共享直通透明度副本");
        var shared=new Artboard(picture){testing=true};
        var same=new Mark{Kind="image",A=new(10,10),B=new(35,25),Picture=picture};
        for(int i=0;i<101;i++)shared.Add(same.Translate(new Vector(i,0)));
        var meter=new HistoryMeter();
        foreach(var s in shared.past)meter.Count(s);
        Check("shared",shared.past.Count==80&&meter.Bitmaps==1,"101 次图层编辑保留 80 步，重复贴图与底图计入 "+meter.Bitmaps+" 个位图");
        for(int i=0;i<90;i++)shared.Run("undo");
        Check("limit",shared.future.Count==80&&shared.past.Count==0&&shared.marks.Count==21,"连续触发 90 次撤销，找到最早保留状态，剩余 21 个对象");
        for(int i=0;i<90;i++)shared.Run("redo");
        Check("back",shared.future.Count==0&&shared.marks.Count==101,"重复重做后恢复全部 101 个对象");
        string layers=Path.Combine(path,"repeated.prism");
        shared.SaveProject(layers);
        using(var archive=System.IO.Compression.ZipFile.OpenRead(layers)){
            Check("version",archive.Entries.Count==103&&Enumerable.Range(0,101).All(i=>archive.GetEntry($"layers/{i}.png")!=null),"工程仍含 101 个独立的 v1 图片层入口、底图和标注 JSON");
        }
        var opened=LoadProject(layers);
        Check("layers",opened.marks.Count==101&&opened.marks.All(m=>ReferenceEquals(m.Picture,opened.source))&&DialogProof.Same(shared.Render(),opened.Render()),
            "重读 101 张相同图片层时仅解码成一个位图，合成画面逐像素相同");
        var at=opened.marks[3];var at4=opened.marks[4];opened.picked=3;opened.Edit(at.Translate(new Vector(125,58)));
        Check("move",opened.marks[3].A.X==at.A.X+125&&opened.marks[4]==at4&&opened.Dirty,
            "共享图层图像后单独平移第 4 个对象，未改变相邻图层");
        opened.Run("undo");Check("moveUndo",!opened.Dirty&&DialogProof.Same(opened.Render(),shared.Render()),"撤销图层平移还原保存点和全部像素");
        var variant=Images.Draw(256,138,dc=>dc.DrawRectangle(Brushes.Cornsilk,null,new Rect(14,8,46,93)),Brushes.Teal);
        opened.Add(same with{Picture=variant});
        var alt=Path.Combine(path,"changed.prism");
        opened.WriteProjectCopy(alt);
        var otherLayer=LoadProject(alt);
        Check("different",!ReferenceEquals(otherLayer.source,otherLayer.marks[^1].Picture)&&DialogProof.Same(variant,otherLayer.marks[^1].Picture!),
            "同尺寸而相差一列的图层不共享像素数据");
        var pts=Enumerable.Range(0,8192).Select(n=>new Point(n%192,n%128)).ToList();
        var curve=new Mark{Kind="pen",Text=new string('字',1000),Path=pts};
        var vectors=new HistoryMeter();
        vectors.Count(new Snapshot(shared.source,new(){curve},1));long initial=vectors.Bytes;
        vectors.Count(new Snapshot(shared.source,new(){curve with {Line=8}},2));
        Check("vectors",initial>=shared.W*shared.H*4+16*8192+2000&&vectors.Bytes-initial<1500,"8192 个路径点及文字按引用去重，修改线宽的新增估计 "+(vectors.Bytes-initial)+" 字节");
        Pressure(Check);
    }

    static void Pressure(Action<string,bool,string> check)
    {
        const int width=3840,height=2160,step=width*4;
        var pixels=new byte[step*height];
        using var self=Process.GetCurrentProcess();
        long Working(){self.Refresh();return self.WorkingSet64;}
        long before=Working();
        BitmapSource Make(byte index){
            pixels[0]=pixels[^4]=index;pixels[1]=pixels[^3]=135;
            pixels[2]=pixels[^2]=(byte)(255-index);pixels[3]=pixels[^1]=255;
            var img=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,step);
            img.Freeze();return img;
        }
        var board=new Artboard(Make(0)){testing=true};
        bool Same(int index)
        {
            var a=new byte[4];var b=new byte[4];
            board.source.CopyPixels(new Int32Rect(0,0,1,1),a,4,0);
            board.source.CopyPixels(new Int32Rect(width-1,height-1,1,1),b,4,0);
            return a.SequenceEqual(b)&&a[0]==index&&a[1]==135&&a[2]==255-index&&a[3]==255;
        }
        long max=before;
        for(byte k=1;k<=12;k++){
            board.Replace(Make(k));
            if(k==8)board.Dirty=false;
            max=Math.Max(max,Working());
        }
        var m=new HistoryMeter();
        foreach(var item in board.past)m.Count(item);
        check("4k",board.past.Count==8&&m.Bitmaps==8&&m.Bytes<=HistoryBytes&&Same(12),
            $"12 次替换独立 3840 × 2160 位图，保留 {board.past.Count} 条历史，估算 {m.Bytes/1048576d:F2} MiB");
        check("rss",before>0&&max>=before,$"自检进程 4K 测试开始时工作集 {before/1048576d:F1} MiB，逐次采样最大 {max/1048576d:F1} MiB。包含当前画面、测试源和先前自检的内存");
        for(int i=11;i>=4;i--){
            board.Run("undo");
            check("undo"+i,Same(i)&&board.past.Count+board.future.Count==8&&board.Dirty==(i!=8),
                "撤销到第 "+i+" 版，核对两个对角像素、记录条数和保存状态");
        }
        board.Run("undo");check("oldest",Same(4)&&board.past.Count==0,"撤销到最早可用的 4K 画面后继续撤销，保持像素不变");
        for(int i=5;i<=12;i++){
            board.Run("redo");
            check("redo"+i,Same(i)&&board.past.Count+board.future.Count==8&&board.Dirty==(i!=8),
                "重做到第 "+i+" 版，核对两个对角像素、记录条数和保存状态");
        }
        board.Run("undo");board.Run("undo");
        board.Add(new Mark{Kind="rect",A=new(1,1),B=new(10,10)});
        check("fork4k",board.future.Count==0&&Same(10)&&board.Dirty,"4K 分支操作清空未来两张历史底图");
    }
}
