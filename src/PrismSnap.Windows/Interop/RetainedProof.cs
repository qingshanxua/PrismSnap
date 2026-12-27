using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;
namespace PrismSnap;

public partial class Artboard
{
    internal static async Task RetainedProof(App app,string folder,Action<string,bool,string> check,Action<Window,string,int,int> view)
    {
        void Test(string key,bool ok,string note)=>check("retained."+key,ok,note);
        var art=new Artboard(SampleImage()){testing=true};
        var disk=Raster(54,54,dc=>{
            dc.DrawEllipse(Brush("#173E54"),null,new Point(27,27),25,25);
            dc.DrawLine(Stroke(Brush("#C2FBDD"),4.5),new(14,26),new(24,36));
            dc.DrawLine(Stroke(Brush("#C2FBDD"),4.5),new(24,36),new(40,18));
        });
        art.Add(new Mark{Kind="arrow",Ink="#CE543C",A=new(701,180),B=new(645,239),Line=4});
        art.Add(Relayout(new Mark{Kind="curved",Text="九月 · 重点回访",Size=24,A=new(584,102),Ink="#0F5C5F",Style=new(){Arc=65,Outline=1,OutlineColor="#D8F1E7"}}));
        art.Add(new Mark{Kind="rect",A=new(610,251),B=new(672,442),Ink="#CE543C",Line=2.5,Style=new(){Rotation=2,Radius=15,Dash=1}});
        art.Add(Relayout(new Mark{Kind="callout",A=new(312,122),Text="全年累计",Size=18,Ink="#137B6F",Style=new(){Shadow=true,Depth=3,ShadowBlur=5}}));
        art.Add(new Mark{Kind="polyline",Path=new(){new(350,321),new(420,285),new(499,302),new(565,260)},
            A=new(350,260),B=new(565,321),Line=3,Ink="#2C626C",Style=new(){Smooth=true,Join=1}});
        art.Add(Relayout(new Mark{Kind="step",A=new(602,229),B=new(602,229),Text="3",Size=17,Ink="#CE543C"}));
        art.Add(new Mark{Kind="image",Picture=disk,A=new(32,74),B=new(61,103)});
        art.Add(new Mark{Kind="image",Picture=disk,A=new(770,135),B=new(824,189),Style=new(){Rotation=14,Shadow=true,ShadowBlur=4}});
        var premul=new byte[4*256*256];
        for(int a=0;a<256;a++)for(int p=0;p<256;p++){
            int i=4*(a*256+p);
            premul[i]=(byte)Math.Min(a,p);
            premul[i+1]=(byte)(a-Math.Min(p,a));
            premul[i+2]=(byte)a;
            premul[i+3]=(byte)a;
        }
        var ramp=BitmapSource.Create(256,256,96,96,PixelFormats.Pbgra32,null,premul,1024);
        var back=Bytes(Normalize(ramp));
        var changedChannels=premul.Zip(back,(a,b)=>Math.Abs(a-b)).ToArray();
        Test("alpha",changedChannels.Max()==0,$"核对 32,896 种有效的预乘通道及透明度组合，误差 {changedChannels.Max()}，差异通道 {changedChannels.Count(z=>z!=0)}");
        var repeated=new byte[256*2129*4];
        for(int y=0;y<2129;y++)Array.Copy(premul,y%256*1024,repeated,y*1024,1024);
        var tall=BitmapSource.Create(256,2129,144,144,PixelFormats.Pbgra32,null,repeated,1024);
        tall.Freeze();
        var png=Path.Combine(folder,"alpha-grid.png");
        await Task.Run(()=>Images.Save(png,tall));
        var decoded=Images.Load(png);
        Test("blocks",Math.Abs(decoded.DpiX-144)<.1&&Math.Abs(decoded.DpiY-144)<.1&&Bytes(decoded).SequenceEqual(repeated),
            "后台编码 256 × 2129 长图，跨分块核对每个半透明像素和双向 144 DPI");
        var rendered=art.Render();
        SavePreview(rendered,Path.Combine(folder,"retained-before.png"));
        var plain=art.Exchange();byte[] usual=plain.Bytes();
        static CaptureFile Parse(byte[] data)=>CaptureFile.Read(new MemoryStream(data,false));
        var classic=FromCapture(Parse(usual));
        Test("standard",!classic.RestoredEdits&&classic.marks.Count==8&&classic.marks.Count(m=>m.Kind=="image")==6,"普通交换副本不含棱镜扩展，常规读取为八个独立对象");
        File.WriteAllBytes(Path.Combine(folder,"plain-objects.fsc"),usual);
        var kept=art.Exchange(true);
        string path=Path.Combine(folder,"retained.fscx");
        kept.Save(path);
        var bytes=File.ReadAllBytes(path);var obj=Parse(bytes);
        var restored=FromCapture(obj);var loaded=restored.Render();
        SavePreview(loaded,Path.Combine(folder,"retained-after.png"));
        Test("types",restored.RestoredEdits&&!restored.IgnoredEdits&&restored.marks.Select(x=>x.Kind).SequenceEqual(art.marks.Select(x=>x.Kind)),
            "恢复八个原始对象的类型与顺序，保留独立可编辑的弧形文字、旋转框、气泡、平滑折线和变形图片");
        Test("properties",JsonSerializer.Serialize(art.marks)==JsonSerializer.Serialize(restored.marks)&&restored.serial==4,
            "核对全部文字、角度、边缘、点列、阴影、编号、亚像素线宽和其他序列化属性");
        Test("pixels",Same(rendered,loaded)&&Same(Images.Load(path),loaded),"两种打开路径的结果和保存前的画布逐像素相等");
        var origin=Bytes(disk);
        var imported=Bytes(art.marks[6].Picture!);
        var drift=origin.Zip(imported,(x,y)=>Math.Abs(x-y)).ToArray();
        Test("layers",drift.Max()==0&&new[]{6,7}.All(i=>restored.marks[i].Picture is {PixelWidth:54,PixelHeight:54} copy &&
             Pixels(copy).SequenceEqual(Pixels(art.marks[i].Picture!))&&Pixels(copy).SequenceEqual(Pixels(disk))),
             $"两个原始图片层各 54 × 54。逐字节核对直通 BGRA。导入预乘输入的最大往返误差 {drift.Max()}，差异通道 {drift.Count(x=>x!=0)}");
        restored.SelectMark(1);restored.Edit(Relayout(restored.Active! with{Text="复查 · 可编辑"}));
        var changed=Path.Combine(folder,"retained-edited.fsc");
        restored.Exchange(true).Save(changed);
        var revision=FromCapture(CaptureFile.Open(changed));
        Test("edit",revision.RestoredEdits&&revision.marks[1].Text=="复查 · 可编辑"&&Same(revision.Render(),restored.Render())&&!Same(loaded,revision.Render()),
            "修改弧形文字并另存为 FSC，再读回文字与全部像素");
        restored.Run("undo");
        Test("undo",Same(loaded,restored.Render())&&File.ReadAllBytes(path).SequenceEqual(bytes),"撤销后恢复原图，保留来源文件字节");
        static int Offset(byte[] b)=>BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(b.Length-12));
        int offset=Offset(usual);
        int length=bytes.Length-usual.Length;
        byte[] embedded=bytes.AsSpan(offset-12,length).ToArray();
        byte[] Reattach(byte[] changedPlain){
            int at=Offset(changedPlain);
            var stale=EditableBlock.Add(changedPlain,at,kept.EditPacket!);
            embedded.CopyTo(stale,at-12);return stale;
        }
        var changedBase=Images.Draw(960,540,_=>{},Brushes.FloralWhite);
        var attempt=FromCapture(Parse(Reattach(new CaptureFile(changedBase,plain.Objects).Bytes())));
        Test("changedBase",attempt.IgnoredEdits&&!attempt.RestoredEdits&&Same(attempt.source,changedBase)&&attempt.marks[1].Kind=="image",
             "底图由外部替换后使用新底图和普通对象，不套用旧参数");
        var moved=art.Exchange();moved.Objects[0].A=new(210,153);
        attempt=FromCapture(Parse(Reattach(moved.Bytes())));
        Test("changedObject",attempt.IgnoredEdits&&!attempt.RestoredEdits&&attempt.marks[0].A==new Point(210,153)&&attempt.marks[1].Kind=="image",
            "移动普通对象后，旧的棱镜信息失效，保留外部移动结果");
        void Fallback(string id,byte[] sample,string text){
            var a=FromCapture(Parse(sample));
            Test(id,!a.RestoredEdits&&a.IgnoredEdits&&Same(a.Render(),classic.Render()),text+"，保留普通交换图层");
        }
        var corrupt=bytes.ToArray();corrupt[offset+33]^=1;
        Fallback("checksum",corrupt,"私有信息校验失败");
        Fallback("packed",EditableBlock.Add(usual,offset,new byte[]{3,20,1,2}),"压缩包损坏");
        static byte[] Make(byte[] json){
            using var outer=new MemoryStream();
            using(var compressed=new ZLibStream(outer,CompressionLevel.Optimal,true))
            using(var bw=new BinaryWriter(compressed,Encoding.UTF8,true)){
                bw.Write(json.Length);bw.Write(json);bw.Write(0);
            }
            return outer.ToArray();
        }
        Fallback("count",EditableBlock.Add(usual,offset,Make("[]"u8.ToArray())),"扩展对象数量不对应");
        var wrong=art.marks.ToArray();wrong[1]=wrong[1] with{Style=new(){Arc=721}};
        Fallback("range",EditableBlock.Add(usual,offset,Make(JsonSerializer.SerializeToUtf8Bytes(wrong))),"弧度超限");
        wrong[1]=art.marks[1] with{Font=@"..\other"};
        Fallback("path",EditableBlock.Add(usual,offset,Make(JsonSerializer.SerializeToUtf8Bytes(wrong))),"字体含路径字符");
        Test("baseOnly",CaptureFile.Read(new MemoryStream(bytes,false),true) is {Objects.Count:0,EditPacket:null},"仅取底图时不恢复任何标注");
        var win=new ExportStudio(null,app.P,art.Render(),"fscx",path,false,null,art);
        try{
            win.Show();await win.Pending;win.UpdateLayout();
            var flag=win.Field<CheckBox>("KeepPrismMarks");
            Test("optIn",!flag.IsChecked.GetValueOrDefault()&&win.Result!=null&&!Parse(win.Result.Bytes).HadPacket,"格式预览默认关闭编辑信息");
            flag.IsChecked=true;flag.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,flag));await win.Pending;
            Test("preview",win.Result!=null&&FromCapture(Parse(win.Result.Bytes)).RestoredEdits&&Same(win.Result.Preview,rendered),"勾选后重新编码并用完整对象重建预览");
            win.Record("retained-preview",view);
            flag.IsChecked=false;flag.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,flag));await win.Pending;
            Test("remove",win.Result!=null&&!Parse(win.Result.Bytes).HadPacket,"关闭开关后新输出彻底移除额外数据");
        }finally{win.Close();}
    }
}
