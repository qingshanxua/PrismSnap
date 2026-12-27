using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;

namespace PrismSnap.Mac;

public partial class PinWindow : Window
{
    private readonly double _baseWidth;
    private readonly double _baseHeight;
    private double _zoom = 1.0;

    public PinWindow()
    {
        InitializeComponent();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public PinWindow(byte[] pngBytes, int pixelWidth, int pixelHeight) : this()
    {
        using var ms = new MemoryStream(pngBytes);
        PinImage.Source = new Bitmap(ms);
        _baseWidth = Math.Clamp(pixelWidth, 240, 960);
        _baseHeight = Math.Clamp(pixelHeight + 32, 180, 720);
        Width = _baseWidth;
        Height = _baseHeight;
        UpdateLabel();
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnImageWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            OpacitySlider.Value = Math.Clamp(OpacitySlider.Value + (e.Delta.Y > 0 ? 0.08 : -0.08), 0.25, 1.0);
            return;
        }
        _zoom = Math.Clamp(_zoom + (e.Delta.Y > 0 ? 0.1 : -0.1), 0.35, 3.0);
        Width = Math.Max(220, _baseWidth * _zoom);
        Height = Math.Max(160, _baseHeight * _zoom);
        UpdateLabel();
    }

    private void OnOpacityChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        Opacity = e.NewValue;
        UpdateLabel();
    }

    private void UpdateLabel()
    {
        InfoLabel.Text = Lang.T(
            $"置顶贴图 · {Math.Round(_zoom * 100)}% · 透明度 {Math.Round(Opacity * 100)}% · Esc 关闭",
            $"Pinned · {Math.Round(_zoom * 100)}% · Opacity {Math.Round(Opacity * 100)}% · Esc to Close");
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
