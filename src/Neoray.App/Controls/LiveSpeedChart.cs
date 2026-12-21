using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Neoray.App.Controls;

/// <summary>
/// Rolling record of upload/download speed (one sample a second, the last 30 minutes) that the
/// Home chart draws. It lives for the whole session, so the line survives a disconnect.
/// </summary>
public sealed class SpeedHistory
{
    public const int Capacity = 30 * 60;

    private readonly double[] _up = new double[Capacity];
    private readonly double[] _down = new double[Capacity];
    private int _start;

    public int Count { get; private set; }

    public event EventHandler? Changed;

    public void Add(double upBytesPerSec, double downBytesPerSec)
    {
        var i = (_start + Count) % Capacity;
        if (Count == Capacity)
            _start = (_start + 1) % Capacity;
        else
            Count++;
        _up[i] = Math.Max(0, upBytesPerSec);
        _down[i] = Math.Max(0, downBytesPerSec);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public double Up(int index) => _up[(_start + index) % Capacity];

    public double Down(int index) => _down[(_start + index) % Capacity];

    public double Peak()
    {
        double p = 0;
        for (var i = 0; i < Count; i++)
            p = Math.Max(p, Math.Max(Up(i), Down(i)));
        return p;
    }

    public (double Up, double Down) Average()
    {
        if (Count == 0)
            return (0, 0);
        double u = 0, d = 0;
        for (var i = 0; i < Count; i++)
        {
            u += Up(i);
            d += Down(i);
        }
        return (u / Count, d / Count);
    }
}

/// <summary>
/// Two smooth lines over the last 30 minutes: download (soft ink, filled) behind upload (accent,
/// filled), with faint guide lines and a dotted average for each.
/// </summary>
public sealed class LiveSpeedChart : Control
{
    public static readonly StyledProperty<SpeedHistory?> HistoryProperty =
        AvaloniaProperty.Register<LiveSpeedChart, SpeedHistory?>(nameof(History));

    public static readonly StyledProperty<IBrush?> UpBrushProperty =
        AvaloniaProperty.Register<LiveSpeedChart, IBrush?>(nameof(UpBrush));

    public static readonly StyledProperty<IBrush?> DownBrushProperty =
        AvaloniaProperty.Register<LiveSpeedChart, IBrush?>(nameof(DownBrush));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<LiveSpeedChart, IBrush?>(nameof(GridBrush));

    public SpeedHistory? History { get => GetValue(HistoryProperty); set => SetValue(HistoryProperty, value); }
    public IBrush? UpBrush { get => GetValue(UpBrushProperty); set => SetValue(UpBrushProperty, value); }
    public IBrush? DownBrush { get => GetValue(DownBrushProperty); set => SetValue(DownBrushProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    static LiveSpeedChart()
    {
        AffectsRender<LiveSpeedChart>(UpBrushProperty, DownBrushProperty, GridBrushProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HistoryProperty)
        {
            if (change.OldValue is SpeedHistory old)
                old.Changed -= OnHistoryChanged;
            if (change.NewValue is SpeedHistory now)
                now.Changed += OnHistoryChanged;
            InvalidateVisual();
        }
    }

    private void OnHistoryChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4)
            return;

        var grid = GridBrush ?? Brushes.Gray;
        var gridPen = new Pen(grid, 1, new DashStyle(new double[] { 4, 4 }, 0));
        for (var i = 0; i <= 3; i++)
        {
            var y = Math.Round(h * i / 3.0) + 0.5;
            ctx.DrawLine(gridPen, new Point(0, Math.Min(y, h - 0.5)), new Point(w, Math.Min(y, h - 0.5)));
        }

        var history = History;
        if (history is null || history.Count < 2)
            return;

        var max = history.Peak() * 1.15;
        if (max <= 0)
            max = 1;

        // At most one point per pixel: the line stays smooth however many samples there are.
        var n = history.Count;
        var points = Math.Clamp((int)w, 2, n);
        Point[] Series(Func<int, double> value)
        {
            var pts = new Point[points];
            for (var p = 0; p < points; p++)
            {
                var from = (int)((long)p * n / points);
                var to = Math.Max(from + 1, (int)((long)(p + 1) * n / points));
                double v = 0;
                for (var i = from; i < to; i++)
                    v = Math.Max(v, value(i));
                var x = points == 1 ? w : w * p / (points - 1);
                pts[p] = new Point(x, h - 2 - (h - 6) * (v / max));
            }
            return pts;
        }

        var (avgUp, avgDown) = history.Average();
        Draw(ctx, Series(history.Down), DownBrush ?? Brushes.Gray, h, avgDown / max);
        Draw(ctx, Series(history.Up), UpBrush ?? Brushes.DodgerBlue, h, avgUp / max);
    }

    private static void Draw(DrawingContext ctx, Point[] pts, IBrush brush, double h, double avgFraction)
    {
        var line = Smooth(pts, close: false, h);
        var area = Smooth(pts, close: true, h);

        var color = brush is ISolidColorBrush s ? s.Color : Colors.Gray;
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(70, color.R, color.G, color.B), 0),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
            },
        };
        ctx.DrawGeometry(fill, null, area);
        ctx.DrawGeometry(null, new Pen(brush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);

        var y = Math.Round(h - 2 - (h - 6) * avgFraction) + 0.5;
        ctx.DrawLine(new Pen(brush, 1.5, new DashStyle(new double[] { 1, 3 }, 0)) { }, new Point(0, y), new Point(pts[^1].X, y));
    }

    /// <summary>Catmull-Rom through the points as cubic Béziers; closed down to the baseline for the fill.</summary>
    private static StreamGeometry Smooth(Point[] pts, bool close, double h)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(close ? new Point(pts[0].X, h) : pts[0], close);
        if (close)
            c.LineTo(pts[0]);
        for (var i = 0; i < pts.Length - 1; i++)
        {
            var p0 = pts[Math.Max(0, i - 1)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(pts.Length - 1, i + 2)];
            var c1 = new Point(p1.X + (p2.X - p0.X) / 6, Math.Min(h, p1.Y + (p2.Y - p0.Y) / 6));
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6, Math.Min(h, p2.Y - (p3.Y - p1.Y) / 6));
            c.CubicBezierTo(c1, c2, p2);
        }
        if (close)
            c.LineTo(new Point(pts[^1].X, h));
        c.EndFigure(close);
        return g;
    }
}
