using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;

namespace Neoray.App.ViewModels;

public enum ToastKind { Info, Good, Warn, Bad }

/// <summary>One notification card: slides in, counts down (paused while the pointer is on it), fades out.</summary>
public sealed partial class ToastItem : ObservableObject
{
    public required string Title { get; init; }
    public required string Body { get; init; }
    public required ToastKind Kind { get; init; }
    public required TimeSpan Life { get; init; }

    /// <summary>A notice the app itself clears once the problem is gone (missing core, needs Administrator…).</summary>
    public bool IsNotice { get; init; }

    public bool HasBody => Body.Length > 0;
    public bool IsGood => Kind == ToastKind.Good;
    public bool IsWarn => Kind == ToastKind.Warn;
    public bool IsBad => Kind == ToastKind.Bad;
    public string IconKey => Kind switch
    {
        ToastKind.Good => "IcCheck",
        ToastKind.Warn => "IcShield",
        ToastKind.Bad => "IcClose",
        _ => "IcInfo",
    };

    [ObservableProperty] private bool _isShown;
    [ObservableProperty] private double _percentLeft = 100;
    [ObservableProperty] private bool _canDownload;
    [ObservableProperty] private bool _canElevate;

    public bool IsHeld { get; set; }
    internal TimeSpan Left { get; set; }

    /// <summary>With a button on it, the card waits for the user.</summary>
    public bool Stays => CanDownload || CanElevate;

    /// <summary>One optional button ("Change routing"); the card still leaves on its own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction))]
    private string _actionText = "";
    public bool HasAction => ActionText.Length > 0;
    internal Action? Action { get; set; }

    partial void OnCanDownloadChanged(bool value) => OnPropertyChanged(nameof(Stays));
    partial void OnCanElevateChanged(bool value) => OnPropertyChanged(nameof(Stays));
}

/// <summary>In-app notifications, stacked in the corner of the window.</summary>
public partial class MainViewModel
{
    private const int MaxToasts = 3;
    private static readonly TimeSpan ToastTick = TimeSpan.FromMilliseconds(50);
    private DispatcherTimer? _toastTimer;

    public ObservableCollection<ToastItem> Toasts { get; } = new();

    /// <summary>Short message that hides itself.</summary>
    public void Toast(string title, string body, ToastKind? kind = null) =>
        PushToast(title, body, kind ?? KindOf(title), notice: false);

    private ToastItem PushToast(string title, string body, ToastKind kind, bool notice, TimeSpan? life = null)
    {
        title = Loc.Message(title);
        body = Loc.Message(body);
        FileLog.Write("toast", body.Length > 0 ? $"{title}: {body}" : title);

        // The same message again just starts its countdown over.
        if (Toasts.FirstOrDefault(t => t.IsShown && t.Title == title && t.Body == body) is { } same)
        {
            same.Left = same.Life;
            return same;
        }

        var stay = life ?? TimeSpan.FromSeconds(kind == ToastKind.Bad ? 8 : kind == ToastKind.Warn ? 6.5 : 4.5);
        var item = new ToastItem { Title = title, Body = body, Kind = kind, Life = stay, IsNotice = notice, Left = stay };
        Toasts.Insert(0, item);
        foreach (var old in Toasts.Where(t => t.IsShown && !t.Stays).Skip(MaxToasts - 1).ToList())
            CloseToast(old);
        // Next frame, so the card is laid out hidden first and the slide-in has somewhere to start from.
        DispatcherTimer.RunOnce(() => item.IsShown = item.Left > TimeSpan.Zero, TimeSpan.FromMilliseconds(30));

        if (_toastTimer is null)
        {
            _toastTimer = new DispatcherTimer { Interval = ToastTick };
            _toastTimer.Tick += (_, _) => TickToasts();
        }
        _toastTimer.Start();
        return item;
    }

    private void TickToasts()
    {
        foreach (var t in Toasts.ToList())
        {
            if (!t.IsShown || t.IsHeld || t.Stays)
                continue;
            t.Left -= ToastTick;
            t.PercentLeft = Math.Max(0, t.Left / t.Life * 100);
            if (t.Left <= TimeSpan.Zero)
                CloseToast(t);
        }
        if (Toasts.Count == 0)
            _toastTimer?.Stop();
    }

    [RelayCommand]
    private void RunToastAction(ToastItem? item)
    {
        item?.Action?.Invoke();
        CloseToast(item);
    }

    [RelayCommand]
    private void CloseToast(ToastItem? item)
    {
        if (item is null)
            return;
        item.Left = TimeSpan.Zero;
        item.IsShown = false;
        DispatcherTimer.RunOnce(() => Toasts.Remove(item), TimeSpan.FromMilliseconds(260));
    }

    /// <summary>The colour and icon follow from the message: every "Couldn't…" is a problem, every "…added" is not.</summary>
    internal static ToastKind KindOf(string title)
    {
        string[] bad = ["Couldn't", "Can't", "Wrong", "Connection failed", "This config has expired", "Update not installed", "That code"];
        string[] warn = ["Nothing", "No servers", "Some files", "Clipboard is empty", "Server is in use", "Password needed", "Check your clock",
            "Local ports", "Administrator", "Still not", "Safeguard", "Core binary", "This server is", "This subscription is", "Update Neoray"];
        string[] info = ["Downloading", "Checking"];
        if (bad.Any(p => title.StartsWith(p, StringComparison.Ordinal))) return ToastKind.Bad;
        if (warn.Any(p => title.StartsWith(p, StringComparison.Ordinal))) return ToastKind.Warn;
        if (info.Any(p => title.StartsWith(p, StringComparison.Ordinal)) || title.EndsWith("profile", StringComparison.Ordinal)) return ToastKind.Info;
        return ToastKind.Good;
    }
}
