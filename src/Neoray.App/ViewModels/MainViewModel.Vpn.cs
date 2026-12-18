using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Carriers;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>OpenVPN on this PC: found, or one click to get the official installer.</summary>
public partial class MainViewModel
{
    [ObservableProperty] private bool _hasOpenVpn;
    [ObservableProperty] private bool _isOpenVpnBusy;

    public string OpenVpnStatusText => HasOpenVpn
        ? "OpenVPN is installed: .ovpn servers are ready to use."
        : "OpenVPN servers need OpenVPN 2.6 (free, from openvpn.org). L2TP, IKEv2, SSTP and PPTP need nothing extra.";

    partial void OnHasOpenVpnChanged(bool value) => OnPropertyChanged(nameof(OpenVpnStatusText));

    private void RefreshOpenVpnStatus() => HasOpenVpn = OpenVpnCarrier.Locate(_engine.Paths) is not null;

    [RelayCommand]
    private async Task GetOpenVpnAsync()
    {
        RefreshOpenVpnStatus();
        if (HasOpenVpn || IsOpenVpnBusy)
            return;
        IsOpenVpnBusy = true;
        try
        {
            AssetStatus = "Downloading OpenVPN…";
            var progress = new Progress<AssetDownloadProgress>(p => AssetStatus = $"OpenVPN: {p.Percent:0}%");
            var msi = await _engine.Assets.DownloadOpenVpnInstallerAsync(progress);
            AssetStatus = "Finish the OpenVPN installer, then come back.";
            using var installer = Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{msi}\"") { UseShellExecute = true });
            if (installer is not null)
                await installer.WaitForExitAsync();
            RefreshOpenVpnStatus();
            AssetStatus = HasOpenVpn ? "OpenVPN installed." : "OpenVPN wasn't installed.";
            if (HasOpenVpn)
                Toast("OpenVPN is ready", "Your .ovpn servers can connect now.");
        }
        catch (Exception ex)
        {
            AssetStatus = ex.Message;
        }
        finally
        {
            IsOpenVpnBusy = false;
        }
    }
}
