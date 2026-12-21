using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;

namespace Neoray.App.Views;

/// <summary>
/// Neoray runs as administrator, and Windows blocks drag and drop from Explorer (a normal-rights
/// program) into an administrator window, so Avalonia's drop events never fire. The old
/// WM_DROPFILES path can be let through: stop the OLE drop target, accept files the classic way
/// and allow the three messages that carry a drop across the privilege boundary.
/// </summary>
internal static class ElevatedFileDrop
{
    private const uint WM_DROPFILES = 0x0233;
    private const uint WM_COPYDATA = 0x004A;
    private const uint WM_COPYGLOBALDATA = 0x0049;
    private const uint MSGFLT_ALLOW = 1;

    private static bool _hooked;

    /// <summary>
    /// Turns the classic file drop on for <paramref name="window"/> when this process is elevated.
    /// Safe to call again: Avalonia can register its own (blocked) OLE drop target after the window
    /// shows, so the window calls this once it opens and once more a moment later.
    /// </summary>
    public static bool TryEnable(Window window, Action<IReadOnlyList<string>> onFiles)
    {
        if (!OperatingSystem.IsWindows() || !Environment.IsPrivilegedProcess)
            return false; // Not elevated: Avalonia's own drag and drop works.
        if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == IntPtr.Zero)
            return false;

        try
        {
            var revoked = RevokeDragDrop(hwnd);
            var allowed = 0;
            foreach (var msg in new[] { WM_DROPFILES, WM_COPYDATA, WM_COPYGLOBALDATA })
                if (ChangeWindowMessageFilterEx(hwnd, msg, MSGFLT_ALLOW, IntPtr.Zero)) allowed++;
            DragAcceptFiles(hwnd, true);

            if (!_hooked)
            {
                _hooked = true;
                Win32Properties.AddWndProcHookCallback(window, (IntPtr _, uint msg, IntPtr wParam, IntPtr _, ref bool handled) =>
                {
                    if (msg != WM_DROPFILES)
                        return IntPtr.Zero;
                    handled = true;
                    var files = Read(wParam);
                    if (files.Count > 0)
                        onFiles(files);
                    return IntPtr.Zero;
                });
            }
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static List<string> Read(IntPtr hDrop)
    {
        var files = new List<string>();
        try
        {
            var count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count && i < 50; i++)
            {
                var length = DragQueryFile(hDrop, i, null, 0);
                var sb = new StringBuilder((int)length + 1);
                if (DragQueryFile(hDrop, i, sb, (uint)sb.Capacity) > 0)
                    files.Add(sb.ToString());
            }
        }
        finally
        {
            DragFinish(hDrop);
        }
        return files;
    }

    [DllImport("ole32.dll")]
    private static extern int RevokeDragDrop(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeFilterStruct);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint index, StringBuilder? file, uint size);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);
}
