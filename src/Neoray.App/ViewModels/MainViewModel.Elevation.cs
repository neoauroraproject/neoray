using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;

namespace Neoray.App.ViewModels;

public partial class MainViewModel
{
    /// <summary>Shows "Restart as Administrator" on the current notice.</summary>
    [ObservableProperty] private bool _noticeCanElevate;

    // Every status line and notice goes to the log file too (see FileLog).
    partial void OnStatusMessageChanged(string value) => FileLog.Write("status", value);
    partial void OnNoticeBodyChanged(string value) => FileLog.Write("notice", $"{NoticeTitle}: {value}");

    [RelayCommand]
    private async Task RestartAsAdminAsync()
    {
        ClearNotice();
        StatusMessage = "Waiting for the Windows Administrator prompt…";
        // Mode and server are already saved, so the elevated copy picks up exactly where this one is.
        // ShellExecute blocks until the UAC prompt is answered: keep it off the UI thread.
        if (!await Task.Run(() => Elevator.RelaunchElevated(App.ResumeTunArg)))
        {
            ShowNotice("Still not Administrator", "The Windows prompt was cancelled. Try again, or switch to Proxy mode.", canDownload: false);
            NoticeCanElevate = true;
            return;
        }
        App.Quit();
    }

    /// <summary>
    /// A new language is read at startup: start a fresh copy (it waits for this one to exit) and
    /// quit. A live connection is resumed by the new copy.
    /// </summary>
    private void RestartForLanguage()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
            return;
        var args = App.RestartArg + (IsConnected ? " " + App.ResumeTunArg : "");
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
        }
        catch (Exception ex)
        {
            FileLog.Write("restart", ex.Message);
            SettingsApplyStatus = Loc.T("Applies after Neoray restarts.");
            return;
        }
        App.Quit();
    }
}
