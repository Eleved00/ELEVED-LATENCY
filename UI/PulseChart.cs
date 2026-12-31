using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ElevedLatency.Core;

namespace ElevedLatency.UI;

/// <summary>The last 60 seconds: DPC and ISR peaks as bars, wake-up latency as a line.</summary>
public sealed class PulseChart : FrameworkElement
{
    private const int Capacity = 240;
    private readonly List<TimelinePoint> _points = new(Capacity);
    private static readonly Brush DpcBrush = Frozen("#A06BE0"), IsrBrush = Frozen("#5B3FA6"), TextBrush = Frozen("#8F86A4");
    private static readonly Pen WakePen = FrozenPen("#F3EEFB", 1.6), GridPen = FrozenPen("#1FD6BEFF", 1), LimitPen = FrozenPen("#80E5484D", 1);

    private static Brush Frozen(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    private static Pen FrozenPen(string c, double w) { var p = new Pen(Frozen(c), w) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

    public IReadOnlyList<TimelinePoint> Points => _points;

    public void Load(double[][] points)
    {
        _points.Clear();
        _points.AddRange(points.Where(p => p is { Length: 4 }).Select(p => new TimelinePoint(p[0], p[1], p[2], (int)p[3])));
        InvalidateVisual();
    }

    public void Clear() { _points.Clear(); InvalidateVisual(); }

    public void Add(TimelinePoint p)
    {
        if (_points.Count == Capacity) _points.RemoveAt(0);
        _points.Add(p);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const double left = 52, bottom = 8, top = 8;
        double w = ActualWidth - left, h = ActualHeight - top - bottom;
        if (w < 40 || h < 40) return;
        double highest = 100;
        foreach (TimelinePoint p in _points) highest = Math.Max(highest, Math.Max(p.Wake, Math.Max(p.Dpc, p.Isr)));
        double scale = Nice(highest * 1.1);
        double Y(double v) => top + h - h * v / scale;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (int i = 0; i <= 4; i++)
        {
            double v = scale * i / 4, y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(GridPen, new Point(left, y), new Point(left + w, y));
            var label = new FormattedText(v >= 1000 ? (v / 1000).ToString("0.##") + " ms" : v.ToString("0") + " µs", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, TextBrush, dpi);
            dc.DrawText(label, new Point(left - 8 - label.Width, y - label.Height / 2));
        }
        if (scale >= 1000) dc.DrawLine(LimitPen, new Point(left, Y(1000)), new Point(left + w, Y(1000)));
        if (_points.Count == 0) return;

        double step = w / Capacity, first = left + w - _points.Count * step, bar = Math.Max(1, step - 1);
        var line = new StreamGeometry();
        using (StreamGeometryContext g = line.Open())
            for (int i = 0; i < _points.Count; i++)
            {
                TimelinePoint p = _points[i];
                double x = first + i * step;
                bool dpcTaller = p.Dpc >= p.Isr; // the taller bar goes behind
                Bar(dc, dpcTaller ? DpcBrush : IsrBrush, x, bar, Y(Math.Max(p.Dpc, p.Isr)), top + h);
                Bar(dc, dpcTaller ? IsrBrush : DpcBrush, x, bar, Y(Math.Min(p.Dpc, p.Isr)), top + h);
                var at = new Point(x + step / 2, Y(p.Wake));
                if (i == 0) g.BeginFigure(at, false, false); else g.LineTo(at, true, true);
            }
        line.Freeze();
        dc.DrawGeometry(null, WakePen, line);
    }

    private static void Bar(DrawingContext dc, Brush brush, double x, double w, double y, double floor)
    {
        if (floor - y > 0.5) dc.DrawRectangle(brush, null, new Rect(x, y, w, floor - y));
    }

    private static double Nice(double v)
    {
        double unit = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (double m in new[] { 1, 2, 4, 6, 8, 10.0 }) if (v <= m * unit) return m * unit;
        return 10 * unit;
    }
}
