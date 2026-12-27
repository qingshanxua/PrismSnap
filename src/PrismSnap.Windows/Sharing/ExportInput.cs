using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace PrismSnap;
internal sealed partial class ExportStudio
{
    bool ExportKey(Key key, ModifierKeys mod, IInputElement? target, bool repeat = false)
    {
        if (key is Key.LeftAlt or Key.RightAlt)
        {
            if (prefs.AltPeek && (mod & ~ModifierKeys.Alt) == 0)
            {
                priorOpacity ??= Opacity;
                Opacity = .09;
            }
            return false;
        }
        if (mod != ModifierKeys.None) return false;
        if (key == Key.Escape)
        {
            if (target is ComboBox { IsDropDownOpen: true }) return false;
            if (!repeat)
            {
                if (WindowStyle == WindowStyle.None) ToggleFull();
                else Close();
            }
            return true;
        }
        if (key == Key.F11)
        {
            if (!repeat) ToggleFull();
            return true;
        }
        if (target is TextBoxBase or ComboBox or RangeBase or PasswordBox) return false;
        if (sourceFile != null && key is Key.Space or Key.Left or Key.Right)
        {
            if (key == Key.Space)
            {
                if (target is ButtonBase) return false;
                if (!repeat) Play();
            }
            else Step(key == Key.Left ? -1 : 1);
            return true;
        }
        int digit = key switch
        {
            >= Key.D0 and <= Key.D9 => key-Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => key-Key.NumPad0,
            _ => -1
        };
        if (digit < 0) return false;
        SetZoom(digit, digit==0);
        return true;
    }
    bool WheelZoom(ScrollViewer scroll, Image picture, int delta, Point inImage, Point inView)
    {
        if (delta == 0) return false;
        double x = inImage.X / Math.Max(1, picture.ActualWidth);
        double y = inImage.Y / Math.Max(1, picture.ActualHeight);
        SetZoom(zoom * (delta > 0 ? 1.25 : .8));
        scroll.ScrollToHorizontalOffset(x * picture.Width - inView.X);
        scroll.ScrollToVerticalOffset(y * picture.Height - inView.Y);
        return true;
    }
}
