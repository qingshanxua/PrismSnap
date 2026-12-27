using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static PrismSnap.DialogProof;
namespace PrismSnap;
public partial class Artboard
{
    internal static void SourceProof(string folder,Action<string,bool,string> check)
    {
        string PathOf(string name)=>Path.Combine(folder,name);
        void Test(string id,bool pass,string note)=>check("source."+id,pass,note);
        var path=PathOf("independent.fsc");if(!File.Exists(path))return;
        SectionProof(folder,check);
        var bytes=File.ReadAllBytes(path);
        var input=CaptureFile.Open(path);
        var board=FromCapture(input);board.testing=true;
        void Save(Artboard b,string name)=>b.Exchange(keepSource:true).Save(PathOf(name));
        bool Exact(CaptureFile obj)=>input.Objects.Count==obj.Objects.Count&&input.Objects.Zip(obj.Objects)
            .All(x=>x.First.Parsed!.Bytes.SequenceEqual(x.Second.Parsed!.Bytes));
        Test("count",board.OriginalObjectCount==11&&board.ReusableObjectCount==11&&board.RebuiltSubstitutions==0,
            "IEVB 十一类对象均可沿用，原始图片、顶点与样式一并核对");
        Save(board,"native-roundtrip.fscx");
        var round=CaptureFile.Open(PathOf("native-roundtrip.fscx"));
        Test("fields",Exact(round)&&!round.HadPacket&&round.Objects[4].Picture!=null,
            "重新解压比对所有对象的每个字段，包含特殊类型和富文本区，没有棱镜扩展段");
        var checkedImage=FromCapture(round).Render();
        Images.Save(PathOf("native-reread.png"),checkedImage);
        Test("picture",Pixels(board.Render()).SequenceEqual(Pixels(checkedImage)),
            "自有读写路径中，十一层画面重开后的逐像素结果一致");
        board.picked=9;board.Edit(board.marks[9] with{Text="更新 Δ 甲"});
        Test("changed",board.ReusableObjectCount==10,"更改第十个文字对象，仅该对象需要重建");
        Save(board,"native-edited.fsc");
        var mixed=CaptureFile.Open(PathOf("native-edited.fsc"));
        Test("mixed",mixed.Objects.Count==11&&mixed.Objects[9].Text=="更新 Δ 甲"&&mixed.Objects[9].Kind==6&&
            input.Objects.Zip(mixed.Objects).Where((e,i)=>i!=9).All(e=>e.First.Parsed!.Bytes.SequenceEqual(e.Second.Parsed!.Bytes)),
            "修改过的富文本按普通文字重建，其他十个对象仍逐字节一致");
        board.Run("undo");Test("undo",board.ReusableObjectCount==11,"撤销改字后，原始文字对象恢复为可沿用");
        board.Run("redo");Test("redo",board.ReusableObjectCount==10,"重做再次只重建一个对象");
        board.Run("undo");
        board.picked=7;
        var point=board.marks[7];
        var reshaped=point with{Path=point.Path!.ToList()};reshaped.Path![1]+=new Vector(0,1);
        board.Edit(reshaped);
        Test("path",board.ReusableObjectCount==10,"只调整内部一点，边界不变时仍能识别路径改动");
        board.Run("undo");
        var displaced=FromCapture(input);
        for(int i=0;i<displaced.marks.Count;i++)displaced.marks[i]=displaced.marks[i].Translate(new Vector(i+1,-(i+2)));
        Test("translation",displaced.ReusableObjectCount==11,"含折线与三点对象的整像素平移保留原始字段");
        Save(displaced,"native-moved.fscx");
        var moved=FromCapture(CaptureFile.Open(PathOf("native-moved.fscx")));
        Test("newxy",moved.marks.Zip(displaced.marks).All(x=>x.First.A==x.Second.A&&x.First.B==x.Second.B&&
            (x.First.Path==null&&x.Second.Path==null||x.First.Path!.SequenceEqual(x.Second.Path!)))&&
            Pixels(moved.Render()).SequenceEqual(Pixels(displaced.Render())),"另存后边界、全部顶点和画布像素匹配");
        var rejected=FromCapture(input);
        rejected.marks[1]=rejected.marks[1].Translate(new Vector(.5,.5));
        rejected.marks[2]=rejected.marks[2] with{Line=18.5};
        rejected.marks[3]=rejected.marks[3] with{Style=rejected.marks[3].Style with{Rotation=30}};
        rejected.marks[4]=rejected.marks[4] with{Picture=Images.Draw(13,7,dc=>{},Brushes.Green)};
        rejected.marks[9]=rejected.marks[9] with{B=rejected.marks[9].B+new Vector(10,0)};
        Test("invalidate",rejected.ReusableObjectCount==6&&rejected.RebuiltSubstitutions>=1,
            "亚像素位移、非整数线宽、旋转、替换图片和更改大小均改为重建");
        var styles=FromCapture(input);styles.testing=true;
        styles.SelectMark(1);
        var oldImage=styles.Render();
        styles.SetInk("#DA3F24");
        Test("swatch",styles.marks[1].Style.Border=="#DA3F24"&&!Pixels(styles.Render()).SequenceEqual(Pixels(oldImage)),
            "在编辑区直接点色块，独立边框颜色变更且渲染像素改变");
        styles.Run("undo");
        Test("swatchUndo",Pixels(styles.Render()).SequenceEqual(Pixels(oldImage))&&styles.AdjustedObjectCount==0,
            "撤销后图像和可直接沿用的原始记录均恢复");
        styles.Run("redo");
        var shape=styles.marks[1];
        styles.marks[1]=(shape with{Line=7,Solid=true,Style=shape.Style with{Background="#FFCF98",Dash=3}}).Translate(new Vector(-2,9));
        var label=styles.marks[5];
        styles.marks[5]=label with{Ink="#38348F",Font="Arial",Bold=false,Size=19,Style=label.Style with{Italic=true,Underline=true,Strike=true}};
        var badge=styles.marks[10];
        styles.SelectMark(10);styles.SetInk("#29B99F");
        Test("badge",styles.marks[10].Style.Background=="#29B99F"&&styles.marks[10].Style.Fore==badge.Style.Fore,"步骤标记只改变背景，保留独立文字颜色");
        for(int i=0;i<11;i++){
            var layer=styles.marks[i];
            styles.marks[i]=layer with{Alpha=(133+i)/255d,Style=layer.Style with{Shadow=true,ShadowBlur=2,ShadowStrength=56,ShadeX=-3,Depth=6}};
        }
        Test("styles",styles.ReusableObjectCount==11&&styles.AdjustedObjectCount==11&&styles.RebuiltSubstitutions==0,
            "十一层统一修改透明度和阴影，另改配色、字体及线型，保留每个原始类别");
        Save(styles,"native-restyled.fscx");
        var reread=CaptureFile.Open(PathOf("native-restyled.fscx"));
        var back=FromCapture(reread);
        Test("checkStyles",reread.Objects.Select((m,i)=>m.Alpha==133+i&&m.Shadow&&m.ShadowOpacity==56&&m.ShadowX==-3&&
            m.ShadowY==6&&m.ShadowBlur==2).All(x=>x)&&back.marks[1].A==shape.A+new Vector(-2,9)&&back.marks[1].Line==7&&
            back.marks[1].Style is {Border:"#DA3F24",Background:"#FFCF98",Dash:3}&&back.marks[1].Solid&&
            back.marks[5] is {Text:"标注 Δ",Font:"Arial",Ink:"#38348F",Size:19,Bold:false,Style:{Italic:true,Underline:true,Strike:true}}&&
            back.marks[10].Style.Background=="#29B99F"&&back.AdjustedObjectCount==0,"重开后逐项检查位置、描边和中文文字属性");
        var firstPaint=styles.Render();var secondPaint=back.Render();
        Images.Save(PathOf("restyled.png"),firstPaint);Images.Save(PathOf("restyled-back.png"),secondPaint);
        Test("styledPixels",Pixels(firstPaint).SequenceEqual(Pixels(secondPaint)),"重新导入后全部 184,704 个像素一致");
        var oldLabel=styles.marks[5];
        styles.marks[5]=oldLabel with{Font=new string('x',40)};
        styles.marks[9]=styles.marks[9] with{Bold=!styles.marks[9].Bold};
        styles.marks[8]=styles.marks[8] with{Style=styles.marks[8].Style with{Gradient=true}};
        Test("styleFallback",styles.AdjustedObjectCount==8&&styles.ReusableObjectCount==8,
            "长字体名、富文本样式变更或渐变仍走重建，不静默丢弃编辑");
        var order=FromCapture(input);
        order.marks.RemoveAt(2);
        order.marks.Reverse();
        order.marks.Insert(0,new Mark{Kind="image",A=new(5,6),B=new(18,13),Picture=Images.Draw(13,7,dc=>{},Brushes.Green)});
        order.marks.Add(order.marks[7].Translate(new Vector(21,10)));
        Save(order,"native-sorted.fsc");
        var arranged=CaptureFile.Open(PathOf("native-sorted.fsc"));
        Test("table",arranged.Objects.Count==12&&arranged.Objects[0].Picture?.PixelWidth==13&&arranged.Objects[7].Picture?.PixelWidth==18&&
            arranged.Objects[11].Picture?.PixelWidth==18&&arranged.Objects[7].A+new Vector(21,10)==arranged.Objects[11].A,
            "删除、倒序、插入新图片和复制原图层后重新编排对象号与图片索引");
        board.Exchange().Save(PathOf("native-clean.fsc"));
        board.Exchange(true).Save(PathOf("native-local.fscx"));
        Test("clean",board.Exchange().Objects.All(x=>x.Reuse==null)&&board.Exchange(true).Objects.All(x=>x.Reuse==null)&&
            LoadProject(PathOf("independent.prism")).OriginalObjectCount==0,
            "普通导出、棱镜编辑扩展和本地工程不携带原始记录");
        bool exclusive=false;try{board.Exchange(true,true);}catch(InvalidDataException){exclusive=true;}
        Test("exclusive",exclusive,"禁止同时写入两套互斥的编辑记录");
        var resize=CaptureFile.Open(path);resize.Objects[4].Scale(1.5,1.5);
        Test("scale",FromCapture(resize).ReusableObjectCount==10,"图片尺寸已经换算时不回填缩放前的原始字段");
        Test("ieva",FromCapture(CaptureFile.Open(PathOf("ieva.fsc"))).OriginalObjectCount==0,"不将旧版 IEVA 记录直接套入 IEVB");
        Test("safe",bytes.SequenceEqual(File.ReadAllBytes(path)),"全部导出和重建操作保留测试原件");
    }
}

internal sealed partial class Desk
{
    internal void ExerciseSourceExport(string folder,Action<string,bool,string> check,Action<Window,string,int,int> view)
    {
        var path=Path.Combine(folder,"independent.fsc");
        if(!App.Testing||!File.Exists(path))return;
        string target=Path.Combine(folder,"native-ui.fscx");
        OpenPaths(new[]{path});
        int picks=0;
        TestSaveTarget=dlg=>{
            if(dlg.DefaultExt?.TrimStart('.')!="fscx"||dlg.Filter!="FSCX|*.fscx"||Path.GetExtension(dlg.FileName)!=".fscx")
                throw new InvalidDataException("扩展名错误 "+dlg.DefaultExt+" "+dlg.Filter+" "+Path.GetExtension(dlg.FileName));
            check("source.ui.type",true,$"选择 FSCX 后保存框默认扩展名 {dlg.DefaultExt}，建议文件名和筛选器均匹配");
            picks++;dlg.FileName=target;return true;
        };
        void Open()=>FileItems().RunItem("兼容工程副本…");
        try{
            Modal(Open,w=>{
                var use=w.Field<CheckBox>("ReuseSourceRecords");
                var own=w.Field<CheckBox>("KeepPrismMarks");
                var count=w.Field<TextBlock>("NativeCount");
                check("source.ui.open",use.IsEnabled&&use.IsChecked==false&&own.IsChecked==false&&count.Text.Contains("11 / 11"),
                    "从文件菜单打开窗口，两种保留选项默认关闭并显示可沿用数量");
                use.IsChecked=true;own.IsChecked=true;
                check("source.ui.own",use.IsChecked==false,"勾选棱镜编辑信息时，自动取消原始记录");
                use.IsChecked=true;
                check("source.ui.original",own.IsChecked==false&&w.Field<TextBlock>("PictureCount").Text.EndsWith("  0"),
                    "沿用原始记录时更新图片层转换数量");
                w.Field<ComboBox>("ExchangeType").SelectedIndex=1;
                w.Record("native-layers",view);
                w.Press("导出工程副本…");
            });
            check("source.ui.write",picks==1&&CaptureFile.Open(target).Objects.Select(t=>(int)t.Kind).SequenceEqual(Enumerable.Range(1,11)),
                "菜单和窗口实际导出 FSCX，重新读取时 11 种对象仍保持顺序与类别");
            Modal(Open,w=>{
                check("source.ui.reset",w.Field<CheckBox>("ReuseSourceRecords").IsChecked==false,"敏感的原始记录选项仅对本次导出生效");
                w.Press("取消");
            });
            check("source.ui.cancel",picks==1,"取消导出未选择新文件");
        }finally{TestSaveTarget=null;CloseDoc(Current);}
        var richInput=Path.Combine(folder,"ranges.fsc");OpenPaths(new[]{richInput});
        string richSave=Path.Combine(folder,"ranges-ui.fsc");
        TestSaveTarget=dlg=>{dlg.FileName=richSave;return true;};
        try{
            Modal(Open,w=>{
                var rich=w.Field<CheckBox>("NativeText");
                var keepSource=w.Field<CheckBox>("ReuseSourceRecords");
                var count=w.Field<TextBlock>("PictureCount");
                check("source.text.default",rich.IsEnabled&&rich.IsChecked==false&&count.Text.EndsWith("  1"),"默认使用独立透明图层，未预选实验性写出");
                keepSource.IsChecked=true;
                check("source.text.same",!rich.IsEnabled&&count.Text.EndsWith("  0"),"沿用原始对象时无需重复生成分段字段");
                keepSource.IsChecked=false;rich.IsChecked=true;
                check("source.text.count",rich.IsEnabled&&count.Text.EndsWith("  0"),"选择写出兼容文字后显示转换为图片的对象为零");
                w.Field<ComboBox>("ExchangeType").SelectedIndex=0;
                w.Record("native-text",view);w.Press("导出工程副本…");
            });
            var written=CaptureFile.Open(richSave);
            check("source.text.ui",written.Objects.Single() is {Kind:10,Sections.Length:5}&&!written.HadPacket,
                "编辑器以菜单导出 FSC，按新的表项索引生成独立文字图层");
        }finally{TestSaveTarget=null;CloseDoc(Current);}
    }
}
