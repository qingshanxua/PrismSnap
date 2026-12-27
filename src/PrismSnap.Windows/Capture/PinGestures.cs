using System;
using System.Windows;
using System.Windows.Input;

namespace PrismSnap;
public sealed partial class Pinned
{
    // A tap runs the configured command on release. Holding the key while
    // dragging lets any tool move the window without also running the command.
    bool spaceDown, spaceConsumed;
    bool StartSpace(bool repeat)
    {
        if (repeat) return spaceDown;
        if (!spaceDown)
        {
            spaceDown = true;
            spaceConsumed = drawing != null || selectStart != null || movingMark != null || resizeEdges != 0;
        }
        return true;
    }
    bool TakePan()
    {
        if (!spaceDown) return false;
        spaceConsumed = true;
        return true;
    }
    void CancelSpace() { spaceDown = false; spaceConsumed = false; }
    bool EndSpace()
    {
        if (!spaceDown) return false;
        bool tap = !spaceConsumed;
        CancelSpace();
        if (tap) ActionFor(Defaults.Space);
        return true;
    }
    bool WheelStep(int delta, ModifierKeys modifiers, Point anchor)
    {
        if (delta == 0 || drawing != null || resizeEdges != 0 || selectStart != null || movingMark != null) return false;
        if (spaceDown) spaceConsumed = true;
        if (modifiers == ModifierKeys.Control) SetAlpha(Opacity + Math.Sign(delta) * .1);
        else if (modifiers != ModifierKeys.None) return false;
        else if (!lockZoom) Zoom(zoom * (delta > 0 ? 1.12 : 1 / 1.12), anchor);
        return true;
    }
    void PrepareDrawing(ModifierKeys mod)
    {
        if (tool == Tool.Drag && mod == ModifierKeys.Control)
        {
            Choose(Tool.Pen);
            ctrlPen = true;
        }
    }
}
