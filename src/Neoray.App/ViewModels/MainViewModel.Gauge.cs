using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Avalonia.Threading;

namespace Neoray.App.ViewModels;

/// <summary>One label around the speed gauge.</summary>
public sealed record GaugeTick(double X, double Y, string Text);

/// <summary>
/// The speed gauge eases toward each new reading instead of jumping to it: the number and the arc
/// follow the target smoothly on every frame, the way Speedtest's own app does. The scale is fixed
/// and non-linear (0 · 5 · 10 · 25 · 50 · 100 · 250 · 500 · 1000 Mbps), so it never rescales mid-test.
/// </summary>
public partial class MainViewModel
{
    private static readonly double[] GaugeSteps = [0, 5, 10, 25, 50, 100, 250, 500, 1000];
    private const double GaugeStart = 135, GaugeSweepAll = 270;

    /// <summary>Labels for a 260×260 gauge (14 px ring), placed just inside the ring.</summary>
    public static IReadOnlyList<GaugeTick> GaugeTicks { get; } = GaugeSteps.Select((v, i) =>
    {
        var a = (GaugeStart + GaugeSweepAll * i / (GaugeSteps.Length - 1)) * Math.PI / 180;
        const double c = 130, r = 96;
        return new GaugeTick(c + r * Math.Cos(a) - 16, c + r * Math.Sin(a) - 8, v.ToString("0", CultureInfo.InvariantCulture));
    }).ToList();

    private double _gaugeNumberTarget, _gaugeNumberShown;
    private int _gaugeDecimals;
    private double _gaugeSweepTarget, _gaugeSweepShown;
    private DispatcherTimer? _gaugeTimer;
    private readonly Stopwatch _gaugeClock = new();

    /// <summary>0..270° for the arc, following <see cref="SpeedMbps"/> smoothly.</summary>
    public double SpeedSweep => _gaugeSweepShown;

    private static double MbpsToSweep(double mbps)
    {
        if (mbps <= 0) return 0;
        var seg = GaugeSweepAll / (GaugeSteps.Length - 1);
        for (var i = 1; i < GaugeSteps.Length; i++)
            if (mbps <= GaugeSteps[i])
                return seg * (i - 1 + (mbps - GaugeSteps[i - 1]) / (GaugeSteps[i] - GaugeSteps[i - 1]));
        return GaugeSweepAll;
    }

    /// <summary>A new reading for the big number; it is reached smoothly, not jumped to.</summary>
    private void SetGauge(double value, int decimals, bool instant = false)
    {
        if (decimals != _gaugeDecimals) instant = true; // a new phase starts from its own value
        _gaugeDecimals = decimals;
        _gaugeNumberTarget = Math.Max(0, value);
        if (instant) _gaugeNumberShown = _gaugeNumberTarget;
        StartGaugeAnimation();
        RenderGauge();
    }

    private void SetGaugeSweepTarget(double mbps, bool instant = false)
    {
        _gaugeSweepTarget = MbpsToSweep(mbps);
        if (instant) _gaugeSweepShown = _gaugeSweepTarget;
        StartGaugeAnimation();
        RenderGauge();
    }

    private void StartGaugeAnimation()
    {
        if (_gaugeTimer is null)
        {
            _gaugeTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            _gaugeTimer.Tick += (_, _) => StepGauge();
        }
        if (!_gaugeTimer.IsEnabled)
        {
            _gaugeClock.Restart();
            _gaugeTimer.Start();
        }
    }

    private void StepGauge()
    {
        var dt = Math.Min(_gaugeClock.Elapsed.TotalSeconds, 0.1);
        _gaugeClock.Restart();
        // Exponential ease: about 90% of the way in half a second, the same at any frame rate.
        var k = 1 - Math.Exp(-dt / 0.22);
        _gaugeNumberShown += (_gaugeNumberTarget - _gaugeNumberShown) * k;
        _gaugeSweepShown += (_gaugeSweepTarget - _gaugeSweepShown) * k;
        var settled = Math.Abs(_gaugeNumberTarget - _gaugeNumberShown) < Math.Pow(10, -_gaugeDecimals) / 4
                      && Math.Abs(_gaugeSweepTarget - _gaugeSweepShown) < 0.05;
        if (settled)
        {
            _gaugeNumberShown = _gaugeNumberTarget;
            _gaugeSweepShown = _gaugeSweepTarget;
            _gaugeTimer?.Stop();
        }
        RenderGauge();
    }

    private void RenderGauge()
    {
        GaugeValueText = _gaugeNumberShown.ToString(_gaugeDecimals == 0 ? "0" : "0.0", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(SpeedSweep));
    }
}
