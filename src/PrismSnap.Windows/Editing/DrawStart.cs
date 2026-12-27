using System;
using System.Linq;

namespace PrismSnap;

internal sealed partial class Preferences
{
    public string DrawingTool {get;set;}="arrow";
    public string LastDrawingTool {get;set;}="arrow";
}

public partial class Artboard
{
    internal static readonly (string Key,string Label)[] DrawingStarts={
        ("last","上次使用的工具"),("move","选择对象"),("selectrect","选择画布"),("boxtext","矩形文字框"),
        ("ovaltext","椭圆文字框"),("text","文字"),("step","步骤序号"),("line","直线"),("wave","花样线条"),
        ("pen","画笔"),("eraser","橡皮擦"),("polyline","折线"),("solid.polygon","实心多边形"),("rect","矩形"),
        ("solid.rect","实心矩形"),("ellipse","椭圆"),("solid.ellipse","实心椭圆"),("marker","手绘荧光笔"),
        ("highlight","区域高亮"),("fill","油漆桶"),("blur","模糊"),("elbow","直角折线"),("bracket","括号"),
        ("magnify","局部放大镜"),("arrow","箭头"),("callout","对话框"),("mosaic","马赛克"),("crop","裁剪"),
        ("polygon","多边形"),("spotlight","聚光灯"),("pointer","鼠标指针"),("curved","弧形文字"),("clone","仿制图章"),
        ("selectoval","椭圆选区"),("selectround","圆角选区"),("selectpoly","多边形选区"),("lasso","自由选区"),
        ("pan","平移"),("picker","吸管取色"),("transparent","设置透明色"),("emoji","表情符号")
    };
    internal void StartDrawing(Preferences preferences)
    {
        string code=preferences.DrawingTool=="last"?preferences.LastDrawingTool:preferences.DrawingTool;
        if(code=="last"||!DrawingStarts.Any(d=>d.Key==code))code="arrow";
        bool solid=code.StartsWith("solid.",StringComparison.Ordinal);
        PickTool(solid?code[6..]:code);
        if(tool is "rect" or "ellipse" or "polygon")solidBox.IsChecked=filled=solid;
    }
    internal string LastDrawingCode()
    {
        var code=filled&&tool is "rect" or "ellipse" or "polygon"?"solid."+tool:tool;
        return DrawingStarts.Any(p=>p.Key==code)?code:"arrow";
    }
    static void StartProof(Artboard board,Action<bool,string> check)
    {
        var prefs=new Preferences();
        foreach(var (id,label) in DrawingStarts.Skip(1)){
            prefs.DrawingTool=id;board.StartDrawing(prefs);
            check(board.LastDrawingCode()==id&&label!=""&&board.tool==id.Replace("solid.",""),"start."+id);
        }
        prefs.DrawingTool="last";prefs.LastDrawingTool="solid.ellipse";
        board.StartDrawing(prefs);check(board.filled&&board.tool=="ellipse","start.last");
        prefs.LastDrawingTool="bad-name";board.StartDrawing(prefs);
        check(board.tool=="arrow","start.invalid");
    }
}
