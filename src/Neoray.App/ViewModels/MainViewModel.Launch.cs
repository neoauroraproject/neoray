using Neoray.App.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// Opening Neoray with something to add: double-clicking a <c>.neoray</c> locked config (or an
/// .ovpn / .conf), or a <c>neoray://</c> / <c>hmray://</c> link. Works on first start and, through
/// <see cref="LaunchInbox"/>, while Neoray is already running.
/// </summary>
public partial class MainViewModel
{
    private readonly SemaphoreSlim _launchGate = new(1, 1);

    /// <summary>Imports files and links Neoray was opened with.</summary>
    public async Task ImportLaunchItemsAsync(IReadOnlyList<string> items)
    {
        if (items.Count == 0) return;
        await _launchGate.WaitAsync();
        try
        {
            var files = items.Where(File.Exists).ToList();
            if (files.Count > 0)
                await ImportFilesAsync(files);
            foreach (var link in items.Where(i => !File.Exists(i)))
                await ImportFromTextAsync(link);
        }
        catch (Exception ex)
        {
            Toast("Couldn't open that", ex.Message);
            FileLog.Write("launch", ex.ToString());
        }
        finally
        {
            _launchGate.Release();
        }
    }

    /// <summary>Takes what other launches left in the inbox (see <see cref="LaunchInbox"/>).</summary>
    public async Task ProcessInboxAsync()
    {
        List<string> items;
        try
        {
            items = LaunchInbox.Take(_engine.Paths.Root);
        }
        catch (Exception ex)
        {
            FileLog.Write("launch", "inbox: " + ex.Message);
            return;
        }
        await ImportLaunchItemsAsync(LaunchInbox.Normalize(items));
    }
}
