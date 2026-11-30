using Avalonia.Input;

namespace PICTUREit.App.ViewModels;

public sealed partial class EditViewModel
{
    /// <summary>Photoshop-style brush keys for the mask and the paint blur. True = handled.</summary>
    public bool HandleBrushKey(Key key, bool shift)
    {
        var paint = IsPaintTab;
        switch (key)
        {
            case Key.O:
                if (paint) ShowPaint = !ShowPaint; else ShowMask = !ShowMask;
                return true;
            case Key.OemOpenBrackets or Key.OemCloseBrackets:
            {
                var up = key == Key.OemCloseBrackets;
                if (shift)
                {
                    // Shift+[ ]: hardness in steps of 10.
                    if (paint) PaintHardness = Math.Clamp(PaintHardness + (up ? 10 : -10), 0, 100);
                    else BrushHardness = Math.Clamp(BrushHardness + (up ? 10 : -10), 0, 100);
                    return true;
                }

                var size = paint ? PaintSize : BrushSize;
                var step = Math.Max(1, size / 10);
                size = Math.Clamp(size + (up ? step : -step), 1, 200);
                if (paint) PaintSize = size; else BrushSize = size;
                return true;
            }
            case Key.B:
                if (paint) PaintTool = MaskTool.Brush; else MaskTool = MaskTool.Brush;
                return true;
            case Key.E:
                if (paint) PaintTool = MaskTool.Eraser; else MaskTool = MaskTool.Eraser;
                return true;
            case Key.X:
                if (paint)
                {
                    PaintTool = PaintTool == MaskTool.Brush ? MaskTool.Eraser : MaskTool.Brush;
                }
                else if (MaskTool is MaskTool.Brush or MaskTool.Eraser)
                {
                    MaskTool = MaskTool == MaskTool.Brush ? MaskTool.Eraser : MaskTool.Brush;
                }
                else
                {
                    ShapeSubtract = !ShapeSubtract;
                }

                return true;
            default:
                return false;
        }
    }
}
