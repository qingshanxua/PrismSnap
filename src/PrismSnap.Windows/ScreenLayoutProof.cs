using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using D=System.Drawing;
using Box=System.Drawing.Rectangle;
using Forms=System.Windows.Forms;
namespace PrismSnap;

internal sealed partial class App
{
    sealed class CaptureTestCard:Forms.Form
    {
        readonly D.Bitmap card;
        protected override bool ShowWithoutActivation=>true;
        protected override Forms.CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}
        }
        internal CaptureTestCard(D.Bitmap image,Box work){
            card=image;AutoScaleMode=Forms.AutoScaleMode.None;
            StartPosition=Forms.FormStartPosition.Manual;FormBorderStyle=Forms.FormBorderStyle.None;
            ShowInTaskbar=false;TopMost=true;DoubleBuffered=true;
            Location=new D.Point(work.Left+(work.Width-image.Width)/2,work.Top+(work.Height-image.Height)/2);ClientSize=image.Size;
        }
        protected override void OnPaint(Forms.PaintEventArgs e)=>e.Graphics.DrawImageUnscaled(card,0,0);
    }

    async Task CheckCaptureAreas(string root,bool live,Action<Window,string,int,int> view)
    {
        if(!Testing)throw new InvalidOperationException();
        string folder=Directory.CreateDirectory(Path.Combine(root,"areas")).FullName;
        void Check(string id,bool ok,string detail){
            File.AppendAllText(Path.Combine(folder,"areas.tsv"),$"area.{id}\t{(ok?"PASS":"FAIL")}\t{detail}\n");
            if(!ok)throw new InvalidDataException(id+" "+detail);
        }
        var primary=new CaptureDisplay(new(0,0,540,332),new(0,21,540,311),true);
        var other=new CaptureDisplay(new(-410,-142,410,240),new(-388,-142,388,240));
        var layout=new ScreenLayout(new(-410,-142,950,474),new[]{primary,other},new D.Point(-54,-37));
        var current=ScreenLayout.Current();
        Check("native",current.All==Forms.SystemInformation.VirtualScreen&&current.Displays.Length==Forms.Screen.AllScreens.Length&&
            current.Displays.Any(d=>d.Primary&&d.Work==Forms.Screen.PrimaryScreen!.WorkingArea)&&current.Active.Bounds==Forms.Screen.FromPoint(current.Pointer).Bounds,
            "核对 Windows 虚拟桌面、指针所在屏幕和主屏工作区域，显示器数量 "+current.Displays.Length);
        Check("layout",layout.Active==other&&layout.Direct("workarea").Left==-388&&layout.Direct("full").Left==-410,"副屏在左上，排除左侧任务栏的 22 像素");
        var top=layout with{Pointer=new D.Point(120,61)};
        Check("top",top.Direct("workarea")==primary.Work&&top.Direct("workarea").Top==21,"主屏上方任务栏高度 21 像素");
        bool rejected=false;
        try{layout.Clip(new Box(-320,121,42,48));}catch(InvalidOperationException){rejected=true;}
        Check("gap",rejected,"屏幕外接矩形之内、任何单屏之外的空洞不接受为截取范围");
        D.Bitmap Paint(Box rect){
            var bmp=new D.Bitmap(rect.Width,rect.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using var g=D.Graphics.FromImage(bmp);
            g.TranslateTransform(-rect.X,-rect.Y);g.Clear(D.Color.Black);
            g.FillRectangle(D.Brushes.SeaGreen,primary.Bounds);g.FillRectangle(D.Brushes.CornflowerBlue,other.Bounds);
            g.FillRectangle(D.Brushes.MediumPurple,new Box(0,0,540,21));g.FillRectangle(D.Brushes.Goldenrod,new Box(-410,-142,22,240));
            g.FillRectangle(D.Brushes.OrangeRed,new Box(-127,-82,19,13));
            return bmp;
        }
        using var screen=Paint(layout.All);
        foreach(var (mode,expected) in new[]{("full",layout.All),("monitor",other.Bounds),("workarea",other.Work)}){
            Box read=default;bool cursor=false;
            var image=await Snip.TakeOn(layout,(area,mouse)=>{read=area;cursor=mouse;return Paint(area);},mode,true);
            var exact=Snip.Extract(screen,layout.All,new Snip.Selection(expected));
            Check(mode,cursor&&read==expected&&image!=null&&DialogProof.Same(exact,image),"双屏合成桌面，截取并逐像素检查 "+expected);
        }
        foreach(var (mode,expected) in new[]{("full",layout.All),("workarea",other.Work),("monitor",other.Bounds),
            ("window",new Box(-225,-115,105,115)),("rect",new Box(-100,15,205,78)),("fixed",new Box(35,29,238,120)),("last",new Box(35,29,238,120))}){
            var plan=new SeriesPlan{Capture=mode,Folder=Path.Combine(folder,mode),Controls=false,Taskbar=false,Limit=1,
                Template="carton_#_{width}_{height}",Width=238,Height=120,IntervalMs=200};
            int picked=0;
            var area=Snip.PlanArea(layout,mode,plan.Width,plan.Height,(cmd,size)=>{
                if(cmd!=mode||size.Width!=238||size.Height!=120)throw new InvalidDataException("范围或尺寸参数错误");
                picked++;return new Snip.Selection(expected);
            });
            if(area!=expected)throw new InvalidDataException("范围选择偏差 "+mode);
            await RunPlan(plan,area.Value,series=new(),new((box,show)=>{using var data=Paint(box);return Snip.Convert(data);}));
            var decoded=Images.Load(Directory.GetFiles(plan.Folder,"*.png").Single());
            Check("timer."+mode,picked==(mode is "rect" or "fixed" or "window"?1:0)&&
                DialogProof.Same(decoded,Snip.Extract(screen,layout.All,new Snip.Selection(expected))),
                "定时截图写入 PNG，逐像素检查原点与内容 "+expected);
        }
        var last=Snip.LastBounds;
        Check("cancel",Snip.PlanArea(layout,"window",100,100,(_,_)=>null)==null&&Snip.LastBounds==last,"取消选择不会覆盖可重复使用的上次区域");
        var studio=new RecorderWindow(root,()=>Task.FromResult<Rect?>(null),null){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        try{studio.CheckDisplays(current,layout,Check);await CheckComposite(folder,studio,Check);await studio.CheckZoomView(folder,view,Check);}finally{studio.Close();}
        if(!live)return;
        using var pattern=new D.Bitmap(274,148,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using(var g=D.Graphics.FromImage(pattern)){
            g.Clear(D.Color.FromArgb(19,52,67));
            g.FillRectangle(D.Brushes.MediumAquamarine,13,17,21,114);
            g.FillRectangle(D.Brushes.Gold,221,91,38,36);
            g.DrawString("PrismSnap   /   01",D.SystemFonts.MessageBoxFont!,D.Brushes.White,60,52);
        }
        var reference=Snip.Convert(pattern);
        using var card=new CaptureTestCard(pattern,current.Displays.Single(d=>d.Primary).Work);
        card.Show();card.Refresh();await Task.Delay(260);
        var bounds=card.RectangleToScreen(card.ClientRectangle);
        var measured=await Snip.Take("active",target:card.Handle);
        Check("owned",measured!=null&&DialogProof.Same(reference,measured)&&Snip.LastBounds==bounds,"从自建无焦点测试卡窗口读取 274 × 148，全部像素吻合");
        var region=Snip.PlanArea(current,"last",0,0);
        if(region!=bounds)throw new InvalidDataException("测试卡边界发生变化");
        var livePlan=new SeriesPlan{Capture="last",Template="native_#_{width}_{height}",Folder=Path.Combine(folder,"native"),
            Controls=false,Taskbar=false,Limit=2,IntervalMs=250};
        int count=0;var times=new System.Collections.Generic.List<long>();var timer=System.Diagnostics.Stopwatch.StartNew();
        await RunPlan(livePlan,bounds,series=new(),new(null,Validate:bitmap=>{
            if(card.IsDisposed||!card.Visible||card.RectangleToScreen(card.ClientRectangle)!=bounds||!DialogProof.Same(reference,bitmap))
                throw new InvalidOperationException("窗口遮挡，未保存非测试图像。");
            count++;times.Add(timer.ElapsedMilliseconds);
        }));
        card.Hide();
        var files=Directory.GetFiles(livePlan.Folder,"*.png");
        Check("live",count==2&&files.Length==2&&files.All(f=>DialogProof.Same(Images.Load(f),reference)),
            "实际定时截图复用测试卡区域，设置间隔 250 ms，保存前两次核对相隔 "+(times[1]-times[0])+" ms，解码后再次核对所有像素");
    }
}

public partial class RecorderWindow
{
    internal void CheckDisplays(ScreenLayout actual,ScreenLayout dual,Action<string,bool,string> check)
    {
        static Rect W(Box b)=>new(b.X,b.Y,b.Width,b.Height);
        check("recording",screens[0]==W(actual.Displays[0].Bounds)&&screens[^1]==W(actual.Displays[^1].Work),
            "录屏菜单尺寸与当前 Windows 主屏和工作区域相符，无整屏采集");
        RefreshScreens(dual);
        var a=dual.Displays;
        check("movieAll",screens.SequenceEqual(new[]{a[0].Bounds,a[1].Bounds,dual.All,a[0].Work,a[1].Work}.Select(W))&&Screen.Items.Count==5,
            "双屏菜单依次列出主副屏、合并桌面及两块屏幕的工作区");
        var selected=new Rect(-250,-64,132,100);
        SetArea(selected,dual);ReloadScreens(dual);
        check("movieRefresh",custom==5&&Screen.SelectedIndex==custom&&screens[custom]==selected,"刷新后保留位于负坐标的有效自定义选区");
        var single=new ScreenLayout(a[0].Bounds,new[]{a[0]},new D.Point(20,35));
        ReloadScreens(single);
        check("unplug",Screen.SelectedIndex==-1&&custom==-1&&Info.Text.Contains("重新选择"),"拔掉所选屏幕后，原区域失效，禁止直接切换至其他显示内容");
        Screen.SelectedIndex=0;ReloadScreens(dual);
        check("keepPrimary",Screen.SelectedIndex==0&&screens[0]==W(a[0].Bounds),"接入副屏时保留仍有效的主屏选择");
    }
}
