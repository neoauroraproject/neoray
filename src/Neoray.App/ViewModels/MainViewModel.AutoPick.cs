using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// With the Smart or Gaming profile Neoray picks the server itself. Which one it picked is named on
/// Home and marked in the server list, so it is never a guess what you are connected through.
/// </summary>
public partial class MainViewModel
{
    private string? _autoPickedId;

    public bool HasAutoPick => UsesAutoServer && _autoPickedId is not null && Profiles.Any(r => r.Id == _autoPickedId);

    /// <summary>"Gaming · Turkey" or "Smart".</summary>
    private string AutoPickSource => string.IsNullOrEmpty(SmartLocation)
        ? Loc.T(CurrentConnectProfile.Title)
        : $"{Loc.T(CurrentConnectProfile.Title)} · {Loc.T(SmartLocationLabel)}";

    /// <summary>The line under the server name on Home.</summary>
    public string ConnectTargetMeta => HasAutoPick
        ? (IsConnected ? Loc.F("Picked by {0}", AutoPickSource) : Loc.F("Last picked by {0}; Connect picks again", AutoPickSource))
        : UsesAutoServer
            ? Loc.F("{0} picks the fastest server when you connect", AutoPickSource)
            : SelectedServerMeta;

    /// <summary>The strip above the server list.</summary>
    public string AutoPickStripText => HasAutoPick
        ? Loc.F(IsConnected ? "{0} connected you to" : "{0} last picked", AutoPickSource)
        : "";

    public string AutoPickName => Profiles.FirstOrDefault(r => r.Id == _autoPickedId)?.DisplayName ?? "";

    private void NotifyAutoPick()
    {
        OnPropertyChanged(nameof(HasAutoPick));
        OnPropertyChanged(nameof(ConnectTargetText));
        OnPropertyChanged(nameof(ConnectTargetMeta));
        OnPropertyChanged(nameof(AutoPickStripText));
        OnPropertyChanged(nameof(AutoPickName));
    }

    partial void OnSelectedServerMetaChanged(string value) => OnPropertyChanged(nameof(ConnectTargetMeta));

    [RelayCommand]
    private void ShowAutoPick()
    {
        if (_autoPickedId is { } id)
            ViewedProfileId = id;
    }
}
