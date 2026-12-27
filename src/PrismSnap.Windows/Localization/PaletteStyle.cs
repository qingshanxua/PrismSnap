using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class Palette
{
    internal static readonly (string name,string color)[] Surfaces={
        ("默认","#FFFFFF"),("海盐蓝","#ECF5FF"),("银灰","#F0F1F3"),("暖黄","#FFF6DD"),("石墨黑","#182B37")
    };
    Func<string,string?> SelectColor=prior=>{
        using var cd=new System.Windows.Forms.ColorDialog{FullOpen=true};
        try{var v=(Color)ColorConverter.ConvertFromString(prior);cd.Color=System.Drawing.Color.FromArgb(v.R,v.G,v.B);}catch(FormatException){}
        return cd.ShowDialog()==System.Windows.Forms.DialogResult.OK?$"#{cd.Color.R:X2}{cd.Color.G:X2}{cd.Color.B:X2}":null;
    };
    static double Lightness(Color c)=>.2126*c.ScR+.7152*c.ScG+.0722*c.ScB;
    static double Ratio(double a,double b)=>(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
    static Color SurfaceColor(string color)
    {
        try{var c=(Color)ColorConverter.ConvertFromString(color);return Color.FromRgb(c.R,c.G,c.B);}
        catch(Exception e)when(e is FormatException or ArgumentException or NotSupportedException){return Colors.White;}
    }
    internal readonly struct BarInk
    {
        readonly double level;
        internal readonly string Surface;
        internal readonly bool Dark;
        internal BarInk(string color)
        {
            var c=SurfaceColor(color);
            level=Lightness(c);Dark=Ratio(level,1)>=Ratio(level,0);
            Surface=$"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
        internal string Choose(string day,string night,double minimum=4.5)
        {
            string tone=Dark?night:day;
            return Ratio(level,Lightness(SurfaceColor(tone)))>=minimum?tone:Dark?"#FFFFFF":"#000000";
        }
        internal string Label=>Choose(Ink,"#F4F9FC");
        internal string Auxiliary=>Choose("#4E6573","#BBD0DB");
        internal string Accent=>Choose(Teal,"#84E8D5");
        internal string Rule=>Choose("#CFDDE3","#455E6C",1.2);
        internal string Icon(string command)=>command switch{
            "rec"=>Choose("#CB4641","#FF9591",3.2),
            "ocr"=>Choose("#236882","#86DAF4",3.2),
            _=>Choose("#244451","#D0E2EC",3.2)
        };
    }

    // Balance rows without scaling down individual buttons or separating the main split button.
    static StackPanel ButtonRows(List<FrameworkElement> actions,double width)
    {
        int count=actions.Count;
        var size=new double[count];var sum=new double[count+1];
        for(int i=0;i<count;i++){
            actions[i].Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            size[i]=Math.Ceiling(actions[i].DesiredSize.Width);
            sum[i+1]=sum[i]+size[i];
        }
        width=Math.Max(size.Max(),Math.Min(865,width));
        double[] loss=new double[count+1];int[] previous=new int[count+1];
        for(int end=1;end<=count;end++){
            loss[end]=double.PositiveInfinity;
            for(int start=end-1;start>=0;start--){
                double gap=width-(sum[end]-sum[start]);
                if(gap<0)break;
                double score=loss[start]+gap*gap+width*width;
                if(score<loss[end]){loss[end]=score;previous[end]=start;}
            }
        }
        var rows=new StackPanel{Name="CaptureActions"};
        for(int end=count;end>0;end=previous[end]){
            var row=Row();row.HorizontalAlignment=HorizontalAlignment.Center;
            for(int i=previous[end];i<end;i++)row.Children.Add(actions[i]);
            rows.Children.Insert(0,row);
        }
        for(int i=1;i<rows.Children.Count;i++)((StackPanel)rows.Children[i]).Margin=new Thickness(0,4,0,0);
        return rows;
    }
}