using System;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PrismSnap;
public partial class Artboard
{
    ScrollViewer? railHost;
    string? railLanguage;
    internal void FitTools(string locale)
    {
        if(railHost==null||railLanguage==locale)return;
        railLanguage=locale;
        double widest=tools.Max(t=>UiLanguage.WidthOf(UiLanguage.Text(t.title),11.5));
        double width=Math.Clamp(Math.Ceiling(widest)+4,47,104);
        railHost.Width=width*2+38;
        foreach(var (button,icon,label) in rail.Values){
            button.Width=width;
            if(button.Content is StackPanel panel&&panel.Children[1] is Viewbox holder)holder.MaxWidth=width-2;
        }
    }
}

internal static partial class UiLanguage
{
    static readonly Typeface toolFace=new(new FontFamily("Segoe UI, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
    internal static double WidthOf(string word,double size)=>new FormattedText(word,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
        toolFace,size,Brushes.Black,1).WidthIncludingTrailingWhitespace;
    internal static void FitQuickActions(UniformGrid grid)
    {
        double width=grid.Children.OfType<CheckBox>().Select(c=>WidthOf(Text(c.Content.ToString()??""),c.FontSize)
            +c.Margin.Left+c.Margin.Right+30).DefaultIfEmpty(135).Max();
        int count=Math.Clamp((int)((grid.ActualWidth>125?grid.ActualWidth:540)/Math.Max(1,width)),1,4);
        if(grid.Columns!=count)grid.Columns=count;
    }
    static string SpaceCaption(string original)
    {
        if(Current=="zh-CN")return original;
        var match=System.Text.RegularExpressions.Regex.Match(original,@"^(默认工作区|工作区 ([0-9]+))(  ·  [0-9]+)?(  ●)?$");
        if(!match.Success)return original;
        string head=Text(match.Groups[1].Value),tail=match.Groups[3].Value+match.Groups[4].Value;
        if(match.Groups[2].Success&&WidthOf(head+tail,12)>112)head="№ "+match.Groups[2].Value;
        return head+tail;
    }
}
