using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Platform;

namespace Neoray.App.Services;

public enum NotifyKind { Info, Warning }

/// <summary>
/// The icon next to the clock, straight on Shell_NotifyIcon: Avalonia's own tray icon can only show a
/// plain Windows menu and has no notifications. This one says where it was right-clicked, so the app
/// opens a menu of its own, and shows Windows notifications that arrive even with the window hidden.
/// Works elevated too (the newer toast API doesn't). Create and use it on the UI thread.
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    public event Action? Clicked;
    /// <summary>Right click, with the pointer's screen position in pixels.</summary>
    public event Action<PixelPoint>? MenuRequested;
    public event Action? NotificationClicked;

    private const string WindowClass = "Neoray.Tray";
    private const uint CallbackMessage = 0x0400 + 71;
    private readonly WndProc _proc; // kept alive for as long as Windows can call it
    private readonly uint _taskbarCreated;
    private IntPtr _hwnd;
    private IntPtr _icon;
    private IntPtr _largeIcon;
    private string _tip = "Neoray";
    private bool _added;

    public TrayIconHost()
    {
        _proc = OnMessage;
        var instance = GetModuleHandleW(null);
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = instance,
            lpszClassName = WindowClass,
        };
        RegisterClassExW(ref wc);
        // A normal hidden window, not a message-only one: those never hear "TaskbarCreated".
        _hwnd = CreateWindowExW(0, WindowClass, "Neoray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
            throw new InvalidOperationException("tray window: error " + Marshal.GetLastWin32Error());
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        // Running as Administrator, Windows drops messages from Explorer unless they are allowed.
        ChangeWindowMessageFilterEx(_hwnd, _taskbarCreated, 1, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_hwnd, CallbackMessage, 1, IntPtr.Zero);

        var ico = ReadIcon();
        _icon = LoadIconImage(ico, GetSystemMetrics(49));
        _largeIcon = LoadIconImage(ico, GetSystemMetrics(11));
        Add();
    }

    public void SetTip(string text)
    {
        _tip = text;
        if (!_added)
            return;
        var data = NewData(NIF_TIP | NIF_SHOWTIP);
        data.szTip = Cut(text, 127);
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    /// <summary>A Windows notification with the app's name and icon.</summary>
    public void Notify(string title, string body, NotifyKind kind = NotifyKind.Info)
    {
        if (!_added)
            return;
        var data = NewData(NIF_INFO);
        data.szInfoTitle = Cut(title, 63);
        // Windows drops a notification without text.
        data.szInfo = Cut(string.IsNullOrWhiteSpace(body) ? "Neoray" : body, 255);
        data.dwInfoFlags = kind == NotifyKind.Warning ? NIIF_WARNING : NIIF_USER | NIIF_LARGE_ICON;
        data.hBalloonIcon = _largeIcon;
        if (!Shell_NotifyIconW(NIM_MODIFY, ref data))
            FileLog.Write("tray", "notification not shown");
    }

    private void Add()
    {
        var data = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.szTip = Cut(_tip, 127);
        _added = Shell_NotifyIconW(NIM_ADD, ref data);
        if (!_added)
        {
            FileLog.Write("tray", "icon not added; waiting for the taskbar");
            return;
        }
        data.uVersion = 4;
        Shell_NotifyIconW(NIM_SETVERSION, ref data);
    }

    private NOTIFYICONDATAW NewData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = flags,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr OnMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == CallbackMessage)
            {
                switch ((uint)(lParam.ToInt64() & 0xFFFF))
                {
                    case 0x0400: // NIN_SELECT: click
                    case 0x0401: // NIN_KEYSELECT: Enter / Space
                        Clicked?.Invoke();
                        break;
                    case 0x007B: // WM_CONTEXTMENU
                        var at = wParam.ToInt64();
                        MenuRequested?.Invoke(new PixelPoint((short)(at & 0xFFFF), (short)((at >> 16) & 0xFFFF)));
                        break;
                    case 0x0405: // NIN_BALLOONUSERCLICK
                        NotificationClicked?.Invoke();
                        break;
                }
                return IntPtr.Zero;
            }
            if (msg == _taskbarCreated && _taskbarCreated != 0)
                Add(); // Explorer restarted and forgot every icon
        }
        catch (Exception ex)
        {
            FileLog.Write("tray", ex.Message); // never let an exception cross into Windows
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private static byte[] ReadIcon()
    {
        using var s = AssetLoader.Open(new Uri("avares://Neoray/Assets/app.ico"));
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>The image in the .ico closest to (and not below, if there is one) the wanted size.</summary>
    private static IntPtr LoadIconImage(byte[] ico, int size)
    {
        int count = BitConverter.ToUInt16(ico, 4);
        var images = Enumerable.Range(0, count).Select(i => 6 + 16 * i)
            .Select(o => (Width: ico[o] == 0 ? 256 : ico[o], Length: BitConverter.ToInt32(ico, o + 8), Offset: BitConverter.ToInt32(ico, o + 12)))
            .OrderBy(e => e.Width).ToList();
        var pick = images.Any(e => e.Width >= size) ? images.First(e => e.Width >= size) : images[^1];
        var bits = ico.AsSpan(pick.Offset, pick.Length).ToArray();
        return CreateIconFromResourceEx(bits, (uint)bits.Length, true, 0x00030000, size, size, 0);
    }

    public void Dispose()
    {
        if (_hwnd == IntPtr.Zero)
            return;
        var data = NewData(0);
        Shell_NotifyIconW(NIM_DELETE, ref data);
        _added = false;
        DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        if (_largeIcon != IntPtr.Zero) DestroyIcon(_largeIcon);
        _icon = _largeIcon = IntPtr.Zero;
    }

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NIIF_WARNING = 2, NIIF_USER = 4, NIIF_LARGE_ICON = 0x20;

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconFromResourceEx(byte[] bits, uint size, bool icon, uint version, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
}
