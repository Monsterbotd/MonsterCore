using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MonsterCore.App;

// Each chart uses elapsed seconds so a delayed UI tick doesn't stretch older samples.
public sealed class HistoryChart : FrameworkElement
{
    private readonly record struct Sample(double Time, double Value, double Secondary);
    private readonly Queue<Sample> _history = new();
    public Brush Line { get; set; } = Brushes.YellowGreen;
    public Brush? SecondLine { get; set; }
    public string Unit { get; set; } = "";
    public int Seconds { get; set; } = 60;
    private static readonly Pen GridLine = new(new SolidColorBrush(Color.FromRgb(69, 65, 58)), 1);
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(189, 183, 171));
    private static readonly Brush TooltipSurface = new SolidColorBrush(Color.FromRgb(24, 23, 21));
    private static readonly Typeface Font = new("Segoe UI");

    public void Clear()
    {
        _history.Clear();
        InvalidateVisual();
    }

    public void Add(double time, double value, double secondary = 0)
    {
        _history.Enqueue(new(time, value, secondary));
        while (_history.Peek().Time < time - 600) _history.Dequeue();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    public static string Rate(double bytes)
    {
        string[] units = ["B/s", "KiB/s", "MiB/s", "GiB/s"];
        int index = 0;
        while (bytes >= 1024 && index < units.Length - 1) { bytes /= 1024; index++; }
        return $"{bytes:0.#} {units[index]}";
    }

    private string Format(double value) => Unit == "traffic" ? Rate(value) : $"{value:0.#}{Unit}";

    protected override void OnRender(DrawingContext dc)
    {
        double right = ActualWidth - 3, bottom = ActualHeight - 23;
        if (_history.Count == 0 || right < 160 || bottom < 32) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double now = _history.Last().Time;
        var points = _history.Where(p => now - p.Time <= Seconds).ToArray();
        double peak = points.Max(p => Math.Max(p.Value, p.Secondary));
        double top = Unit switch
        {
            "%" => 100,
            " MiB" => Math.Max(64, Math.Ceiling(peak / 64) * 64),
            _ => Math.Pow(2, Math.Ceiling(Math.Log2(Math.Max(32, peak))))
        };
        double left = Unit == "%" ? 40 : 82;
        double X(Sample p) => right - (now - p.Time) / Seconds * (right - left);
        double Y(double value) => bottom - value / top * (bottom - 9);
        FormattedText Label(string text, Brush brush) => new(text, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Font, 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        for (int i = 0; i <= 4; i++)
        {
            double value = top * i / 4;
            var y = Y(value);
            dc.DrawLine(GridLine, new(left, y), new(right, y));
            if (i % 2 == 0 && (i != 2 || bottom > 60))
                dc.DrawText(Label(i == 0 ? "0" : Format(value), Muted), new(0, y - 8));
            double x = left + (right - left) * i / 4;
            int ago = Seconds * (4 - i) / 4;
            string time = ago == 0 ? "Now" : ago >= 60 ? $"-{ago / 60}:{ago % 60:00}" : $"-{ago}s";
            var label = Label(time, Muted);
            dc.DrawText(label, new(x - label.Width * i / 4, bottom + 5));
        }

        void Plot(Brush brush, Func<Sample, double> read)
        {
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(new(X(points[0]), bottom), true, false);
                for (int i = 0; i < points.Length; i++)
                    ctx.LineTo(new(X(points[i]), Y(read(points[i]))), i > 0, true);
                ctx.LineTo(new(right, bottom), false, false);
            }
            dc.PushOpacity(0.18);
            dc.DrawGeometry(brush, null, path);
            dc.Pop();
            dc.DrawGeometry(null, new Pen(brush, 2.5) { LineJoin = PenLineJoin.Round }, path);
            dc.DrawEllipse(brush, null, new(right, Y(read(points[^1]))), 3, 3);
        }
        Plot(Line, p => p.Value);
        if (SecondLine != null) Plot(SecondLine, p => p.Secondary);
        if (!IsMouseOver) return;
        double cursor = Mouse.GetPosition(this).X;
        var sample = points.MinBy(p => Math.Abs(X(p) - cursor));
        var text = $"{now - sample.Time:0}s ago    {Format(sample.Value)}";
        if (SecondLine != null) text = $"{now - sample.Time:0}s ago    In {Rate(sample.Value)}    Out {Rate(sample.Secondary)}";
        double marker = X(sample);
        dc.DrawLine(new Pen(Muted, 1), new(marker, 8), new(marker, bottom));
        var tip = Label(text, Brushes.White);
        double start = Math.Max(0, Math.Min(marker + 8, right - tip.Width - 16));
        dc.DrawRoundedRectangle(TooltipSurface, GridLine,
            new(start, 2, tip.Width + 16, 25), 5, 5);
        dc.DrawText(tip, new(start + 8, 6));
    }
}
