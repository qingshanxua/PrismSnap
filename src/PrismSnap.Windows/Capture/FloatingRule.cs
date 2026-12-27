using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace PrismSnap;

// Native, independent of the frozen-screen measurement modes. All lengths are
// measured in physical pixels. The DPI calibration converts only physical units.
internal sealed class FloatingRule:Form
{
    readonly Instruments prefs;
    readonly ToolTip tip=new(){InitialDelay=650,ReshowDelay=200};
    readonly ContextMenuStrip options=new();
    bool upright,dragging,resize,locked,span,reading;
    (int zero,int mark,bool locked,bool span,int down) prior;
    Point pressed;
    Rectangle start;
    int mark,zero;
    readonly Color background=Color.FromArgb(26,44,60);
    int S(double value)=>Math.Max(1,(int)Math.Round(value*Math.Max(1,DeviceDpi/96d)));
    int Extent=>upright?ClientSize.Height:ClientSize.Width;
    int Thick=>upright?ClientSize.Width:ClientSize.Height;
    int Along(Point p)=>upright?p.Y:p.X;
    int Across(Point p)=>upright?ClientSize.Width-1-p.X:p.Y;
    internal double Ppi=>prefs.RulerPpi>0?prefs.RulerPpi:DeviceDpi;
    internal int Marker=>mark;
    internal int Origin=>zero;
    internal bool Upright=>upright;
    internal string Readout=>Label(span?Math.Abs(mark-zero):mark-zero);
    internal string Label(double px)=>prefs.DistanceUnit(px,Ppi,prefs.RulerUnit).ToString("0.##",CultureInfo.InvariantCulture)+(prefs.RulerUnit switch{1=>" cm",2=>" in",_=>" px"});
    internal static double CalibratedPpi(Size display,double inches)=>Math.Sqrt(Math.Pow(display.Width,2)+Math.Pow(display.Height,2))/inches;
    internal static (double Step,int Major) Scale(int unit,double ppi,double scale)
    {
        if(unit==0)return (5*Math.Ceiling(scale),10);
        var step=unit==1?ppi/25.4:ppi/16;
        int count=unit==1?10:16;
        if(!double.IsFinite(step)||step<=0)return (5,10);
        while(step<3*scale)step*=2;
        while(step>15*scale)step/=2;
        return (step,count);
    }
    internal FloatingRule(Instruments settings)
    {
        prefs=settings;
        Text=Snip.Caption("屏幕标尺")+"  ·  PrismSnap";TopMost=true;DoubleBuffered=true;KeyPreview=true;
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=true;
        StartPosition=FormStartPosition.Manual;
        BackColor=background;ForeColor=Color.White;
        Opacity=Math.Clamp(prefs.RulerOpacity,40,100)/100d;
        if(prefs.ShowHints)tip.SetToolTip(this,Snip.Caption("拖过刻度测量两点距离，双击设置零点。下方拖动，右端调整长度。"));
        ResetSurface();
        options.ShowImageMargin=false;options.ShowCheckMargin=true;
        options.Opening+=(_,_)=>BuildMenu();ContextMenuStrip=options;
    }
    void ResetSurface()
    {
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        int w=Math.Min(S(692),work.Width),h=Math.Min(S(66),work.Height);
        upright=false;Bounds=new Rectangle(work.Left+(work.Width-w)/2,work.Top+(work.Height-h)/2,w,h);
        mark=w/2;zero=0;locked=span=reading=false;Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){tip.Dispose();options.Dispose();}base.Dispose(disposing);
    }
    internal void Rotate()
    {
        var screen=Screen.FromRectangle(Bounds).WorkingArea;
        int w=Math.Min(screen.Width,Height),h=Math.Min(screen.Height,Width);
        int x=Math.Clamp(Left+(Width-w)/2,screen.Left,screen.Right-w);
        int y=Math.Clamp(Top+(Height-h)/2,screen.Top,screen.Bottom-h);
        upright=!upright;Bounds=new Rectangle(x,y,w,h);
        zero=Math.Min(zero,Extent-1);mark=Math.Min(mark,Extent-1);Invalidate();
    }
    void SetUnit(int unit){prefs.RulerUnit=unit;Invalidate();}
    void Alpha(int percent){Opacity=(prefs.RulerOpacity=Math.Clamp(percent,40,100))/100d;Invalidate();}
    void CopyNow(){
        prefs.CopyResult(Readout);
    }
    void Measure(string mode)
    {
        Hide();
        try{Snip.MeasureOverlay(mode);}
        finally{if(!IsDisposed){Show();Activate();Invalidate();}}
    }
    void Calibrate(bool useDiagonal)
    {
        using var box=new Form{Text=Snip.Caption("屏幕标尺校准"),FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,
            StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,TopMost=true,ClientSize=new Size(S(362),S(155)),AutoScaleMode=AutoScaleMode.None};
        var field=new NumericUpDown{DecimalPlaces=2,Increment=.1m,Minimum=0,Maximum=useDiagonal?300:5000,
            Bounds=new Rectangle(S(18),S(60),S(158),S(28))};
        var work=Screen.FromRectangle(Bounds).Bounds.Size;
        field.Value=(decimal)Math.Clamp(useDiagonal?CalibratedPpi(work,Ppi):prefs.RulerPpi,0,(double)field.Maximum);
        var ok=new Button{Text=Snip.Caption("确定"),Bounds=new Rectangle(S(249),S(103),S(92),S(32)),DialogResult=DialogResult.OK};
        var cancel=new Button{Text=Snip.Caption("取消"),Bounds=new Rectangle(S(150),S(103),S(92),S(32)),DialogResult=DialogResult.Cancel};
        box.Controls.Add(new Label{Text=Snip.Caption(useDiagonal?"此显示器的对角线长度（英寸）":"每英寸的像素数（PPI）")+Snip.Caption("，0 恢复默认值"),AutoSize=true,Location=new Point(S(16),S(21))});
        box.Controls.AddRange(new Control[]{field,ok,cancel});box.AcceptButton=ok;box.CancelButton=cancel;
        if(box.ShowDialog(this)!=DialogResult.OK)return;
        double n=(double)field.Value;
        prefs.RulerPpi=n==0?0:Math.Clamp(useDiagonal?CalibratedPpi(work,n):n,1,5000);
        Invalidate();
    }
    void ColorChoice()
    {
        using var dlg=new ColorDialog {Color=Accent(),FullOpen=true};
        if(dlg.ShowDialog(this)==DialogResult.OK){var c=dlg.Color;prefs.LineColor=$"#{c.R:X2}{c.G:X2}{c.B:X2}";Invalidate();}
    }
    Color Accent(){try{return ColorTranslator.FromHtml(prefs.LineColor);}catch{return Color.Aquamarine;}}
    void BuildMenu()
    {
        while(options.Items.Count>0)options.Items[0].Dispose();
        ToolStripMenuItem Add(string name,Action action,string shortcut="",bool on=false)
        {
            var m=new ToolStripMenuItem(Snip.Caption(name)){Checked=on,ShortcutKeyDisplayString=shortcut};
            m.Click+=(_,_)=>action();options.Items.Add(m);return m;
        }
        Add("水平",()=>{if(upright)Rotate();},"Tab",!upright);Add("垂直",()=>{if(!upright)Rotate();},"Tab",upright);
        Add("重置位置和零点",ResetSurface,"Home");
        options.Items.Add(new ToolStripSeparator());
        foreach(int i in new[]{0,1,2})Add(new[]{"像素","厘米","英寸"}[i],()=>SetUnit(i),"U",i==prefs.RulerUnit);
        var calibration=Add($"校准标尺   {Ppi:0.##} PPI",()=>{});
        calibration.DropDownItems.Add(Snip.Caption("输入每英寸像素数…"),null,(_,_)=>Calibrate(false));
        calibration.DropDownItems.Add(Snip.Caption("输入屏幕对角线…"),null,(_,_)=>Calibrate(true));
        options.Items.Add(new ToolStripSeparator());
        Add("点到点距离",()=>Measure("ruler"),"M");
        Add("矩形面积",()=>Measure("area"),"R");
        Add("量角器",()=>Measure("angle"),"A");
        Add("测量时显示放大镜",()=>prefs.LensOnMeasure=!prefs.LensOnMeasure,"L",prefs.LensOnMeasure);
        Add("测量后自动复制",()=>prefs.CopyMeasure=!prefs.CopyMeasure,"",prefs.CopyMeasure);
        Add("复制当前读数",CopyNow,"Ctrl+C");
        options.Items.Add(new ToolStripSeparator());
        Add("标线颜色…",ColorChoice);
        var alpha=Add("不透明度",()=>{},"+ / −");
        for(int i=100;i>=40;i-=5){
            int k=i;var item=new ToolStripMenuItem($"{k}%"){Checked=prefs.RulerOpacity==k};item.Click+=(_,_)=>Alpha(k);alpha.DropDownItems.Add(item);
        }
        Add("最小化",()=>WindowState=FormWindowState.Minimized);
        Add("关闭",Close,"Esc");
    }
    void ReadTicks(int pos)
    {
        mark=Math.Clamp(pos,0,Extent-1);
        span=mark!=prior.down;
        zero=span?prior.down:prior.zero;
        Invalidate();
    }
    void RestoreTicks()
    {
        if(!reading)return;
        reading=false;
        (zero,mark,locked,span)=(prior.zero,prior.mark,prior.locked,prior.span);
        Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
        int p=Along(e.Location),v=Across(e.Location);
        if(e.Clicks>=2){zero=mark=Math.Clamp(p,0,Extent-1);reading=span=locked=false;Invalidate();return;}
        if(v>S(35)&&p>Extent-S(28)){Close();return;}
        if(v>S(35)&&p>Extent-S(56)){WindowState=FormWindowState.Minimized;return;}
        resize=p>Extent-S(12)&&v<=S(35);
        if(resize||v>S(35)){start=Bounds;pressed=PointToScreen(e.Location);dragging=true;Capture=true;return;}
        prior=(zero,mark,locked,span,Math.Clamp(p,0,Extent-1));
        reading=true;locked=true;
        ReadTicks(p);
        if(IsHandleCreated&&Visible)Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(reading){ReadTicks(Along(e.Location));return;}
        if(dragging){
            var p=PointToScreen(e.Location);var delta=new Size(p.X-pressed.X,p.Y-pressed.Y);
            if(resize){
                int count=Math.Clamp((upright?start.Height+delta.Height:start.Width+delta.Width),S(238),Math.Max(S(238),upright?SystemInformation.VirtualScreen.Height:SystemInformation.VirtualScreen.Width));
                if(upright)Height=count;else Width=count;
                zero=Math.Min(zero,Extent-1);mark=Math.Min(mark,Extent-1);
            }else Location=start.Location+delta;
            Invalidate();return;
        }
        bool baseRow=Across(e.Location)>S(35);int pos=Along(e.Location);
        Cursor=baseRow?(pos>Extent-S(56)?Cursors.Hand:Cursors.SizeAll):pos>Extent-S(12)?(upright?Cursors.SizeNS:Cursors.SizeWE):Cursors.Cross;
        if(!locked&&!baseRow){mark=Math.Clamp(pos,0,Extent-1);Invalidate();}
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if(e.Button!=MouseButtons.Left)return;
        if(reading){
            ReadTicks(Along(e.Location));
            reading=false;
            if(prefs.CopyMeasure)CopyNow();
        }
        dragging=resize=false;Capture=false;
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if(!Capture){dragging=resize=false;RestoreTicks();}
    }
    protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);Alpha(prefs.RulerOpacity+Math.Sign(e.Delta)*5);}
    protected override bool IsInputKey(Keys k)=>(k&Keys.KeyCode) is Keys.Tab or Keys.Left or Keys.Right or Keys.Up or Keys.Down||base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch(e.KeyCode){
            case Keys.Escape:Close();break;
            case Keys.Tab:Rotate();break;
            case Keys.Home:ResetSurface();break;
            case Keys.Space:locked=!locked;if(!locked)span=false;break;
            case Keys.U:SetUnit((prefs.RulerUnit+1)%3);break;
            case Keys.L:prefs.LensOnMeasure=!prefs.LensOnMeasure;break;
            case Keys.P:Calibrate(false);break;
            case Keys.D:Calibrate(true);break;
            case Keys.M:Measure("ruler");break;
            case Keys.R:Measure("area");break;
            case Keys.A:Measure("angle");break;
            case Keys.Add:case Keys.Oemplus:Alpha(prefs.RulerOpacity+5);break;
            case Keys.Subtract:case Keys.OemMinus:Alpha(prefs.RulerOpacity-5);break;
            case Keys.Left:case Keys.Up:case Keys.Right:case Keys.Down:
                mark=Math.Clamp(mark+(e.KeyCode is Keys.Left or Keys.Up?-1:1)*(e.Control?10:1),0,Extent-1);locked=true;break;
            case Keys.C when e.Control:CopyNow();break;
            default:return;
        }
        e.Handled=e.SuppressKeyPress=true;Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);var g=e.Graphics;g.Clear(background);g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        if(upright){g.TranslateTransform(ClientSize.Width,0);g.RotateTransform(90);}
        using var pen=new Pen(Color.FromArgb(197,219,234));using var accent=new Pen(Accent(),2);
        using var normal=new Font("Microsoft YaHei UI",S(11),FontStyle.Regular,GraphicsUnit.Pixel);
        using var strong=new Font("Segoe UI",S(13),FontStyle.Bold,GraphicsUnit.Pixel);
        using var text=new SolidBrush(Accent());
        using var dim=new SolidBrush(Color.FromArgb(192,211,226));
        using var fill=new SolidBrush(Color.FromArgb(16,31,47));
        g.FillRectangle(fill,0,S(36),Extent,Thick-S(36));
        if(span){
            using var range=new SolidBrush(Color.FromArgb(62,Accent()));
            g.FillRectangle(range,Math.Min(zero,mark),0,Math.Abs(zero-mark)+1,S(35));
            g.DrawLine(accent,zero,0,zero,S(34));
        }
        var tick=Scale(prefs.RulerUnit,Ppi,DeviceDpi/96d);
        for(int i=(int)Math.Ceiling(-zero/tick.Step);i*tick.Step+zero<Extent;i++){
            int loc=(int)Math.Round(zero+i*tick.Step);bool major=i%tick.Major==0;
            g.DrawLine(pen,loc,0,loc,major?S(15):i%(tick.Major/2)==0?S(10):S(5));
            if(major){
                string value=prefs.DistanceUnit(i*tick.Step,Ppi,prefs.RulerUnit).ToString("0.##",CultureInfo.InvariantCulture);
                g.DrawString(value,normal,dim,loc+S(2),S(16));
            }
        }
        g.DrawLine(accent,mark,0,mark,S(34));g.FillPolygon(text,new[]{new Point(mark,S(26)),new Point(mark-S(5),S(35)),new Point(mark+S(5),S(35))});
        int top=S(42);g.DrawString(Readout,strong,text,S(12),top);
        string tipText=Snip.Caption(locked?"已锁定   空格释放":"双击设零点   ·   右键更多");
        int room=Extent-S(126)-(Extent>S(488)?S(162):S(65));
        if(room>0&&g.MeasureString(tipText,normal).Width<=room)g.DrawString(tipText,normal,dim,S(126),top+S(1));
        if(Extent>S(488))g.DrawString($"{Ppi:0.##} PPI",normal,dim,Extent-S(152),top+S(1));
        g.DrawString("–",strong,Brushes.White,Extent-S(48),top-S(1));g.DrawString("×",strong,Brushes.White,Extent-S(22),top-S(1));
        g.DrawLine(pen,Extent-S(4),S(10),Extent-S(4),S(28));
    }
}
