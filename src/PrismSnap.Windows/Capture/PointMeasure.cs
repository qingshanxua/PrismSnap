using System;
using System.Drawing;
using System.Windows.Forms;

namespace PrismSnap;
internal sealed partial class CaptureOverlay
{
    enum MeasurePhase { Idle, EndPoint, SecondArm }
    MeasurePhase measuring;
    bool choosingPoint => measuring != MeasurePhase.Idle;

    void BeginMeasurement()
    {
        // A click fixes a point. Dragging is the accelerated path through
        // the exact same states: start -> end, or centre -> first -> second.
        if (!choosingPoint)
        {
            origin=arm=tip=mouse;
            hasLine=twoArms=false;
            measuring=MeasurePhase.EndPoint;
        }
        dragging=true;
        TrackMeasurement();
    }

    void TrackMeasurement()
    {
        if (!IsMeasure || !choosingPoint) return;
        var candidate=mouse;
        if (!rectangularMeasure && (CtrlHeld || (ModifierKeys & Keys.Shift)!=0))
            candidate=Math.Abs(mouse.X-origin.X)>=Math.Abs(mouse.Y-origin.Y)
                ? new Point(mouse.X,origin.Y) : new Point(origin.X,mouse.Y);
        if(measuring==MeasurePhase.SecondArm)
        {
            tip=candidate;
            twoArms=tip!=origin;
        }
        else arm=candidate;
        hasLine=arm!=origin;
        Invalidate();
    }

    void EndMeasurement()
    {
        if (!hasLine || (rectangularMeasure && (origin.X==arm.X || origin.Y==arm.Y)))
        {
            Invalidate();
            return;
        }
        if (mode=="angle" && !twoArms)
        {
            measuring=MeasurePhase.SecondArm;
            tip=origin;
            Invalidate();
            return;
        }
        measuring=MeasurePhase.Idle;
        if(Settings.CopyMeasure)Settings.CopyResult(MeasureText());
        Invalidate();
    }

    void ClearMeasurement()
    {
        measuring=MeasurePhase.Idle;
        hasLine=twoArms=dragging=false;
        origin=arm=tip=mouse;
        Invalidate();
    }

    bool MeasureKey(KeyEventArgs e)
    {
        if(!IsMeasure) return false;
        if(e.KeyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey)
        {
            ctrlDown=true;TrackMeasurement();return true;
        }
        if(e.KeyCode is Keys.Home or Keys.Back || (e.Control && e.KeyCode==Keys.Z))
        {
            ClearMeasurement();return true;
        }
        if(e.KeyCode==Keys.Enter && choosingPoint)
        {
            TrackMeasurement();dragging=false;EndMeasurement();return true;
        }
        return false;
    }
}
