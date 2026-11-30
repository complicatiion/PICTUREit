using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PICTUREit.App.Controls;

/// <summary>256 bins per channel (red, green, blue, luminance).</summary>
public sealed record HistogramData(int[] Red, int[] Green, int[] Blue, int[] Luma)
{
    public static unsafe HistogramData From(SkiaSharp.SKBitmap bitmap)
    {
        var r = new int[256];
        var g = new int[256];
        var b = new int[256];
        var l = new int[256];
        var p = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var step = Math.Max(1, (int)Math.Sqrt(bitmap.Width * (double)bitmap.Height / 400_000));
        for (var y = 0; y < bitmap.Height; y += step)
        {
            var row = p + (long)y * rowBytes;
            for (var x = 0; x < bitmap.Width; x += step)
            {
                var px = row + x * 4;
                if (px[3] == 0)
                {
                    continue;
                }

                b[px[0]]++;
                g[px[1]]++;
                r[px[2]]++;
                l[(px[2] * 54 + px[1] * 183 + px[0] * 19) >> 8]++;
            }
        }

        return new HistogramData(r, g, b, l);
    }
}

/// <summary>Histogram of the edited preview: channels as translucent areas, luminance as a line.</summary>
public sealed class HistogramView : Control
{
    public static readonly StyledProperty<HistogramData?> DataProperty = AvaloniaProperty.Register<HistogramView, HistogramData?>(nameof(Data));

    static HistogramView() => AffectsRender<HistogramView>(DataProperty);

    public HistogramData? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), rect, 6);
        if (Data is not { } d || rect.Width < 4)
        {
            return;
        }

        // Scale by the 99th highest bin so a single clipped spike does not flatten the rest.
        var all = d.Red.Concat(d.Green).Concat(d.Blue).OrderDescending().ToArray();
        var max = Math.Max(1, all[Math.Min(all.Length - 1, 6)]);
        Area(context, d.Red, Color.FromArgb(110, 255, 80, 80), rect, max);
        Area(context, d.Green, Color.FromArgb(110, 80, 220, 110), rect, max);
        Area(context, d.Blue, Color.FromArgb(110, 90, 140, 255), rect, max);
        Area(context, d.Luma, Color.FromArgb(60, 255, 255, 255), rect, max, line: true);
    }

    private static void Area(DrawingContext context, int[] bins, Color color, Rect rect, int max, bool line = false)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(rect.X, rect.Bottom), true);
            for (var i = 0; i < 256; i++)
            {
                var x = rect.X + rect.Width * i / 255.0;
                var y = rect.Bottom - Math.Min(1, bins[i] / (double)max) * (rect.Height - 4);
                g.LineTo(new Point(x, y));
            }

            g.LineTo(new Point(rect.Right, rect.Bottom));
            g.EndFigure(true);
        }

        context.DrawGeometry(line ? null : new SolidColorBrush(color), line ? new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1) : null, geometry);
    }
}
