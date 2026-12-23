using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Neoray.App.ViewModels;

/// <summary>
/// The Servers page: clicking a server only opens it in the details panel (to test, edit, share
/// it…); the power button on each row, or Connect in the panel, is what connects. The server
/// Connect uses (and the live connection) don't change until then.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Server open in the details panel; null means the one Connect uses.</summary>
    [ObservableProperty] private string? _viewedProfileId;

    partial void OnViewedProfileIdChanged(string? value) => SyncRowStates();

    /// <summary>The server in the Servers page's details panel.</summary>
    public ProfileRow? ViewedRow =>
        (ViewedProfileId is { } id ? Profiles.FirstOrDefault(r => r.Id == id) : null) ?? SelectedRow;

    public bool HasViewedRow => ViewedRow is not null;

    /// <summary>The connection runs on the viewed server.</summary>
    public bool ViewedIsLive => ViewedRow?.IsLive == true;

    public bool ViewedIsDialing => ViewedRow?.IsDialing == true;

    public string ViewedStatusText => ViewedIsLive ? "Connected" : ViewedIsDialing ? "Connecting…" : "Ready";

    public string ViewedConnectText =>
        ViewedIsLive ? "Disconnect"
        : ViewedIsDialing ? "Connecting…"
        : IsConnected ? "Switch to this server"
        : "Connect";

    /// <summary>Copies the open server's address or port. Locked servers have neither here.</summary>
    [RelayCommand]
    private async Task CopyViewed(string? what)
    {
        if (ViewedRow is not { HasAddress: true } row)
            return;
        var text = what == "port" ? row.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) : row.Address;
        await CopyAsync(text, "Copied", text);
    }

    /// <summary>Server the connection is on (or being made to); null when disconnected.</summary>
    private string? LiveProfileId =>
        ConnectionState is Neoray.Engine.Models.ConnectionState.Connected or Neoray.Engine.Models.ConnectionState.Connecting
            ? _engine.Connection.ActiveProfileId ?? SelectedProfileId
            : null;

    /// <summary>Row flags (open, connected, connecting) and the details panel, after any change.</summary>
    private void SyncRowStates()
    {
        if (ViewedProfileId is { } viewed && Profiles.All(r => r.Id != viewed))
        {
            ViewedProfileId = null; // removed or filtered out: fall back to the server Connect uses (syncs again)
            return;
        }
        var shown = ViewedRow?.Id;
        var live = LiveProfileId;
        foreach (var row in Profiles)
        {
            row.IsViewed = row.Id == shown;
            row.IsLive = IsConnected && row.Id == live;
            row.IsDialing = IsBusy && row.Id == live;
            row.IsAutoPicked = UsesAutoServer && row.Id == _autoPickedId;
        }
        NotifyAutoPick();
        OnPropertyChanged(nameof(ViewedProfileId));
        OnPropertyChanged(nameof(ViewedRow));
        OnPropertyChanged(nameof(HasViewedRow));
        OnPropertyChanged(nameof(ViewedIsLive));
        OnPropertyChanged(nameof(ViewedIsDialing));
        OnPropertyChanged(nameof(ViewedStatusText));
        OnPropertyChanged(nameof(ViewedConnectText));
    }

    /// <summary>
    /// Opens a server in the details panel. While disconnected it also becomes the server Connect
    /// uses (Home's button then connects to it); a live connection is never switched by a click.
    /// </summary>
    [RelayCommand]
    private async Task ViewProfile(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return;
        if (ViewedProfileId == id)
            SyncRowStates();
        else
            ViewedProfileId = id;
        if (!IsConnected && !IsBusy && id != SelectedProfileId)
            await UseProfileAsync(id, goHome: false);
    }

    /// <summary>
    /// The row's power button and the panel's Connect: connects to this server, switches the live
    /// connection to it, or disconnects when it is the one already connected. Stays on the page.
    /// </summary>
    [RelayCommand]
    private async Task ConnectProfileAsync(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return;
        ViewedProfileId = id;
        var live = LiveProfileId;
        if (IsConnected || IsBusy)
        {
            if (live == id)
            {
                await ConnectToggleAsync(); // disconnect, or cancel the dial
                return;
            }
            if (IsBusy)
                return; // another server is still dialing: let it finish or be cancelled first
        }

        await UseProfileAsync(id, goHome: false); // switches a live connection over by itself
        if (!IsConnected && !IsBusy)
            await ConnectToggleAsync();
        SyncRowStates();
    }
}
