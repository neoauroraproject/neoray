using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Neoray.App.Controls;

/// <summary>One day in a usage chart: download and upload bytes.</summary>
public sealed record UsageBar(DateOnly Day, long Down, long Up, string Label)
{
    public long Total => Down + Up;
}

/// <summary>One point of a subscription's quota history.</summary>
public sealed record UsagePoint(DateTimeOffset At, long Used);

internal static class ChartText
{
    public static readonly Typeface Face = new(new FontFamily("fonts:Inter#Inter"));

    public static FormattedText Make(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Face.FontFamily, FontStyle.Normal, weight), size, brush);

    public static string Bytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var u = 0;
        while (bytes >= 1024 && u < units.Length - 1)
        {
            bytes /= 1024;
            u++;
        }

        return bytes >= 100 || u == 0 ? $"{bytes:0} {units[u]}" : $"{bytes:0.#} {units[u]}";
    }

    /// <summary>A round axis maximum (1, 2, 5 × 1024ⁿ) at or above <paramref name="max"/>.</summary>
    public static double NiceMax(double max)
    {
        if (max <= 0)
            return 1024 * 1024;
        var scale = 1.0;
        while (max / scale >= 1024)
            scale *= 1024;
        var v = max / scale;
        double[] steps = [1, 2, 4, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 1024];
        var nice = steps.First(s => s >= v);
        return nice * scale;
    }
}

/// <summary>
/// Stacked daily bars (download under upload) with a light grid; hovering a bar shows its day.
/// </summary>
public sealed class DailyBarChart : Control
{
    public static readonly StyledProperty<IList?> ItemsProperty =
        AvaloniaProperty.Register<DailyBarChart, IList?>(nameof(Items));
    public static readonly StyledProperty<IBrush?> DownBrushProperty =
        AvaloniaProperty.Register<DailyBarChart, IBrush?>(nameof(DownBrush), Brushes.SlateBlue);
    public static readonly StyledProperty<IBrush?> UpBrushProperty =
        AvaloniaProperty.Register<DailyBarChart, IBrush?>(nameof(UpBrush), Brushes.LightSteelBlue);
    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<DailyBarChart, IBrush?>(nameof(GridBrush), Brushes.LightGray);
    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<DailyBarChart, IBrush?>(nameof(LabelBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush?> EmptyBrushProperty =
        AvaloniaProperty.Register<DailyBarChart, IBrush?>(nameof(EmptyBrush), Brushes.WhiteSmoke);

    private const double AxisWidth = 52;
    private const double LabelHeight = 20;
    private int _hover = -1;

    static DailyBarChart()
    {
        AffectsRender<DailyBarChart>(ItemsProperty, DownBrushProperty, UpBrushProperty, GridBrushProperty, LabelBrushProperty, EmptyBrushProperty);
    }

    public IList? Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public IBrush? DownBrush { get => GetValue(DownBrushProperty); set => SetValue(DownBrushProperty, value); }
    public IBrush? UpBrush { get => GetValue(UpBrushProperty); set => SetValue(UpBrushProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public IBrush? EmptyBrush { get => GetValue(EmptyBrushProperty); set => SetValue(EmptyBrushProperty, value); }

    private List<UsageBar> Bars => Items?.OfType<UsageBar>().ToList() ?? [];

    private Rect Plot => new(AxisWidth, 6, Math.Max(0, Bounds.Width - AxisWidth), Math.Max(0, Bounds.Height - LabelHeight - 6));

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // whole area hit-testable for hover
        var bars = Bars;
        var plot = Plot;
        if (bars.Count == 0 || plot.Width <= 0 || plot.Height <= 0)
            return;

        var max = ChartText.NiceMax(bars.Max(b => (double)b.Total));
        var grid = new Pen(GridBrush, 1, new DashStyle([3, 4], 0));
        var label = LabelBrush ?? Brushes.Gray;

        for (var i = 0; i <= 2; i++)
        {
            var y = Math.Round(plot.Bottom - plot.Height * i / 2) + 0.5;
            ctx.DrawLine(i == 0 ? new Pen(GridBrush, 1) : grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = ChartText.Make(ChartText.Bytes(max * i / 2), 10.5, label);
            ctx.DrawText(t, new Point(AxisWidth - 8 - t.Width, y - t.Height / 2));
        }

        var slot = plot.Width / bars.Count;
        var width = Math.Clamp(slot * 0.58, 3, 22);
        var radius = Math.Min(width / 2, 5);
        var labelEvery = bars.Count <= 10 ? 1 : bars.Count <= 16 ? 2 : bars.Count <= 31 ? 5 : 10;

        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var x = plot.Left + slot * i + (slot - width) / 2;
            var hovered = i == _hover;

            if (b.Total <= 0)
            {
                // Quiet stub so empty days still read as days.
                ctx.DrawRectangle(EmptyBrush, null, new RoundedRect(new Rect(x, plot.Bottom - 3, width, 3), 1.5));
            }
            else
            {
                var hDown = plot.Height * b.Down / max;
                var hUp = plot.Height * b.Up / max;
                var total = Math.Max(3, hDown + hUp);
                var scale = total / Math.Max(0.0001, hDown + hUp);
                hDown *= scale;
                hUp *= scale;
                var opacity = _hover < 0 || hovered ? 1.0 : 0.45;
                using (ctx.PushOpacity(opacity))
                {
                    // Draw the full bar in the upload colour, then download over its lower part.
                    ctx.DrawRectangle(UpBrush, null, new RoundedRect(new Rect(x, plot.Bottom - total, width, total), new CornerRadius(radius, radius, 1, 1)));
                    if (hDown > 0.5)
                    {
                        var topR = hUp < radius ? radius : 0;
                        ctx.DrawRectangle(DownBrush, null,
                            new RoundedRect(new Rect(x, plot.Bottom - hDown, width, hDown), new CornerRadius(topR, topR, 1, 1)));
                    }
                }
            }

            var last = i == bars.Count - 1;
            if (hovered || last || (bars.Count - 1 - i) % labelEvery == 0)
            {
                var t = ChartText.Make(b.Label, 10.5, hovered ? (DownBrush ?? label) : label, hovered ? FontWeight.SemiBold : FontWeight.Normal);
                var tx = Math.Clamp(x + width / 2 - t.Width / 2, plot.Left, Bounds.Width - t.Width);
                if (!hovered && _hover >= 0 && Math.Abs(i - _hover) * slot < t.Width + 6)
                    continue;
                ctx.DrawText(t, new Point(tx, plot.Bottom + 5));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var bars = Bars;
        var plot = Plot;
        var p = e.GetPosition(this);
        var i = bars.Count == 0 || p.X < plot.Left ? -1 : (int)((p.X - plot.Left) / (plot.Width / bars.Count));
        if (i >= bars.Count)
            i = -1;
        if (i == _hover)
            return;
        _hover = i;
        if (i >= 0)
        {
            var b = bars[i];
            ToolTip.SetTip(this, $"{b.Day.ToString("ddd, d MMM", CultureInfo.InvariantCulture)}\n" +
                                 $"Total {ChartText.Bytes(b.Total)}\n↓ {ChartText.Bytes(b.Down)}   ↑ {ChartText.Bytes(b.Up)}");
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetIsOpen(this, true);
        }
        else
        {
            ToolTip.SetIsOpen(this, false);
        }

        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }
}

/// <summary>
/// Used data over time as a filled line, with the plan's limit drawn as a dashed ceiling.
/// </summary>
public sealed class UsageTrendChart : Control
{
    public static readonly StyledProperty<IList?> PointsProperty =
        AvaloniaProperty.Register<UsageTrendChart, IList?>(nameof(Points));
    public static readonly StyledProperty<long> LimitProperty =
        AvaloniaProperty.Register<UsageTrendChart, long>(nameof(Limit));
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<UsageTrendChart, IBrush?>(nameof(LineBrush), Brushes.SlateBlue);
    public static readonly StyledProperty<IBrush?> LimitBrushProperty =
        AvaloniaProperty.Register<UsageTrendChart, IBrush?>(nameof(LimitBrush), Brushes.IndianRed);
    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<UsageTrendChart, IBrush?>(nameof(LabelBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<UsageTrendChart, IBrush?>(nameof(GridBrush), Brushes.LightGray);

    static UsageTrendChart()
    {
        AffectsRender<UsageTrendChart>(PointsProperty, LimitProperty, LineBrushProperty, LimitBrushProperty, LabelBrushProperty, GridBrushProperty);
    }

    public IList? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public long Limit { get => GetValue(LimitProperty); set => SetValue(LimitProperty, value); }
    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public IBrush? LimitBrush { get => GetValue(LimitBrushProperty); set => SetValue(LimitBrushProperty, value); }
    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var pts = Points?.OfType<UsagePoint>().OrderBy(p => p.At).ToList() ?? [];
        var plot = new Rect(4, 8, Math.Max(0, Bounds.Width - 8), Math.Max(0, Bounds.Height - 26));
        if (pts.Count == 0 || plot.Width <= 0 || plot.Height <= 0)
            return;

        var label = LabelBrush ?? Brushes.Gray;
        double max = Math.Max(Limit, pts.Max(p => p.Used));
        max = max <= 0 ? 1 : max * 1.06;
        var t0 = pts[0].At;
        var t1 = pts[^1].At;
        if (t1 <= t0)
            t1 = t0.AddHours(1);
        var span = (t1 - t0).TotalSeconds;

        Point Map(UsagePoint p) => new(
            plot.Left + plot.Width * (p.At - t0).TotalSeconds / span,
            plot.Bottom - plot.Height * p.Used / max);

        ctx.DrawLine(new Pen(GridBrush, 1), new Point(plot.Left, plot.Bottom + 0.5), new Point(plot.Right, plot.Bottom + 0.5));

        if (Limit > 0)
        {
            var y = plot.Bottom - plot.Height * Limit / max;
            ctx.DrawLine(new Pen(LimitBrush, 1.2, new DashStyle([4, 4], 0)), new Point(plot.Left, y), new Point(plot.Right, y));
            var t = ChartText.Make(Services.Loc.F("Limit {0}", ChartText.Bytes(Limit)), 10.5, LimitBrush ?? label, FontWeight.SemiBold);
            ctx.DrawText(t, new Point(plot.Right - t.Width, Math.Max(0, y - t.Height - 2)));
        }

        var mapped = pts.Count == 1
            ? [new Point(plot.Left, Map(pts[0]).Y), new Point(plot.Right, Map(pts[0]).Y)]
            : pts.Select(Map).ToList();

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(mapped[0], false);
            foreach (var p in mapped.Skip(1))
                g.LineTo(p);
            g.EndFigure(false);
        }

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(mapped[0].X, plot.Bottom), true);
            foreach (var p in mapped)
                g.LineTo(p);
            g.LineTo(new Point(mapped[^1].X, plot.Bottom));
            g.EndFigure(true);
        }

        var color = (LineBrush as ISolidColorBrush)?.Color ?? Colors.SlateBlue;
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
        ctx.DrawGeometry(null, new Pen(LineBrush, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        ctx.DrawEllipse(LineBrush, new Pen(Brushes.White, 2), mapped[^1], 4.5, 4.5);

        var first = ChartText.Make(t0.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture), 10.5, label);
        var lastT = ChartText.Make(pts.Count == 1 ? Neoray.App.Services.Loc.T("now") : t1.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture), 10.5, label);
        ctx.DrawText(first, new Point(plot.Left, plot.Bottom + 5));
        ctx.DrawText(lastT, new Point(plot.Right - lastT.Width, plot.Bottom + 5));
    }
}

/// <summary>
/// A few months of days as dots, one column per week: busier days are larger and stronger.
/// </summary>
public sealed class DotCalendar : Control
{
    public static readonly StyledProperty<IList?> DaysProperty =
        AvaloniaProperty.Register<DotCalendar, IList?>(nameof(Days));
    public static readonly StyledProperty<int> MonthsProperty =
        AvaloniaProperty.Register<DotCalendar, int>(nameof(Months), 3);
    public static readonly StyledProperty<IBrush?> DotBrushProperty =
        AvaloniaProperty.Register<DotCalendar, IBrush?>(nameof(DotBrush), Brushes.SlateBlue);
    public static readonly StyledProperty<IBrush?> IdleBrushProperty =
        AvaloniaProperty.Register<DotCalendar, IBrush?>(nameof(IdleBrush), Brushes.LightGray);
    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<DotCalendar, IBrush?>(nameof(LabelBrush), Brushes.Gray);

    private readonly List<(Rect Hit, DateOnly Day, long Bytes)> _cells = [];
    private DateOnly? _hover;

    static DotCalendar()
    {
        AffectsRender<DotCalendar>(DaysProperty, MonthsProperty, DotBrushProperty, IdleBrushProperty, LabelBrushProperty);
    }

    public IList? Days { get => GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public int Months { get => GetValue(MonthsProperty); set => SetValue(MonthsProperty, value); }
    public IBrush? DotBrush { get => GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }
    public IBrush? IdleBrush { get => GetValue(IdleBrushProperty); set => SetValue(IdleBrushProperty, value); }
    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        _cells.Clear();
        var months = Math.Clamp(Months, 1, 12);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var bytes = (Days?.OfType<UsageBar>() ?? []).GroupBy(d => d.Day).ToDictionary(g => g.Key, g => g.Sum(x => x.Total));
        var max = bytes.Count == 0 ? 0 : bytes.Values.Max();
        var label = LabelBrush ?? Brushes.Gray;

        const double labelH = 22;
        var colW = Bounds.Width / months;
        var cell = Math.Min((colW - 12) / 6, (Bounds.Height - labelH) / 7);
        if (cell <= 2)
            return;

        for (var m = 0; m < months; m++)
        {
            var first = new DateOnly(today.Year, today.Month, 1).AddMonths(m - months + 1);
            var name = ChartText.Make(first.ToString("MMM", CultureInfo.InvariantCulture), 11.5,
                m == months - 1 ? (DotBrush ?? label) : label, FontWeight.SemiBold);
            var left = colW * m + (colW - cell * 6) / 2;
            ctx.DrawText(name, new Point(left + cell * 3 - name.Width / 2, 0));

            var offset = ((int)first.DayOfWeek + 6) % 7; // Monday first
            var daysIn = DateTime.DaysInMonth(first.Year, first.Month);
            for (var d = 0; d < daysIn; d++)
            {
                var day = first.AddDays(d);
                var idx = d + offset;
                var col = idx / 7;
                var row = idx % 7;
                var c = new Point(left + col * cell + cell / 2, labelH + row * cell + cell / 2);
                bytes.TryGetValue(day, out var b);
                var future = day > today;
                double r;
                IBrush? brush;
                var opacity = 1.0;
                if (b > 0 && max > 0)
                {
                    var level = Math.Sqrt((double)b / max); // keep light days visible
                    r = cell * (0.17 + 0.17 * level);
                    brush = DotBrush;
                    opacity = 0.35 + 0.65 * level;
                }
                else
                {
                    r = cell * 0.11;
                    brush = IdleBrush;
                    opacity = future ? 0.45 : 1;
                }

                if (_hover == day)
                    r *= 1.25;
                using (ctx.PushOpacity(opacity))
                    ctx.DrawEllipse(brush, null, c, r, r);
                if (day == today)
                    ctx.DrawEllipse(null, new Pen(DotBrush, 1.3), c, cell * 0.42, cell * 0.42);
                _cells.Add((new Rect(c.X - cell / 2, c.Y - cell / 2, cell, cell), day, b));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var hit = _cells.FirstOrDefault(c => c.Hit.Contains(p));
        DateOnly? day = hit.Hit.Width > 0 ? hit.Day : null;
        if (day == _hover)
            return;
        _hover = day;
        if (day is { } d)
        {
            ToolTip.SetTip(this, $"{d.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture)}\n" +
                                 (hit.Bytes > 0 ? ChartText.Bytes(hit.Bytes) : "No traffic"));
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetIsOpen(this, true);
        }
        else
        {
            ToolTip.SetIsOpen(this, false);
        }

        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }
}
