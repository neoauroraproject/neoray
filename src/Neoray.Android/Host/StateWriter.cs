using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.Json;
using Dev.Neoproject.Neoray.Bridge;
using Neoray.Android.ViewModels;

namespace Neoray.Android.Host;

/// <summary>
/// Sends the view-model to the screens: a full JSON snapshot (MobileViewModel.WriteState) after
/// anything changes, at most every 50 ms, and messages as "notice" events.
/// </summary>
public static class StateWriter
{
    private static MobileViewModel? _vm;
    private static bool _pending;

    public static void Attach(MobileViewModel vm)
    {
        _vm = vm;
        vm.PropertyChanged += OnChanged;
        vm.SafeguardChecks.CollectionChanged += OnCollection;
        vm.UsageCards.CollectionChanged += OnCollection;
        vm.GroupTabs.CollectionChanged += OnCollection;
        vm.SmartLocations.CollectionChanged += OnCollection;
        vm.Profiles.CollectionChanged += (s, e) =>
        {
            // Rows are rebuilt on every reload; the old ones are dropped with their handler.
            foreach (var row in e.NewItems?.OfType<ProfileRow>() ?? []) row.PropertyChanged += OnChanged;
            Schedule();
        };
        foreach (var row in vm.Profiles) row.PropertyChanged += OnChanged;
        foreach (var ai in vm.AiServices) ai.PropertyChanged += OnChanged;
        Schedule();
    }

    private static void OnChanged(object? sender, PropertyChangedEventArgs e) => Schedule();

    private static void OnCollection(object? sender, NotifyCollectionChangedEventArgs e) => Schedule();

    public static void Schedule()
    {
        if (_pending) return;
        _pending = true;
        Ui.PostDelayed(Push, 50);
    }

    private static void Push()
    {
        _pending = false;
        if (_vm is null) return;
        try
        {
            Bridge.PushState(_vm.WriteState());
            if (_vm.WriteGlance() is { } glance) Bridge.PushGlance(glance);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("Neoray", "State snapshot failed: " + ex);
        }
    }

    public static void Notice(string title, string body)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, string> { ["title"] = title, ["body"] = body });
        if (Ui.IsMain) Bridge.PushEvent("notice", json);
        else Ui.Post(() => Bridge.PushEvent("notice", json));
    }
}
