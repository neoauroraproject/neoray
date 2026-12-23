using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Neoray.App.Services;

/// <summary>A program's own icon, read from its .exe.</summary>
internal static class AppIcons
{
    private const int Size = 32;

    public static Bitmap? Load(string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path))
            return null;
        var icons = new IntPtr[1];
        if (PrivateExtractIcons(path, 0, Size, Size, icons, null, 1, 0) is 0 or uint.MaxValue || icons[0] == IntPtr.Zero)
            return null;

        IntPtr dc = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            dc = CreateCompatibleDC(IntPtr.Zero);
            var info = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = Size, Height = -Size, Planes = 1, BitCount = 32,
            };
            dib = CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero)
                return null;
            old = SelectObject(dc, dib);
            if (!DrawIconEx(dc, 0, 0, icons[0], Size, Size, 0, IntPtr.Zero, 3))
                return null;
            GdiFlush();
            var pixels = new byte[Size * Size * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            // Very old icons carry no transparency at all: show them as solid pictures.
            var solid = true;
            for (var i = 3; i < pixels.Length && solid; i += 4)
                solid = pixels[i] == 0;
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                return new Bitmap(PixelFormat.Bgra8888, solid ? AlphaFormat.Opaque : AlphaFormat.Premul, handle.AddrOfPinnedObject(),
                    new PixelSize(Size, Size), new Vector(96, 96), Size * 4);
            }
            finally
            {
                handle.Free();
            }
        }
        catch (Exception e) when (e is ExternalException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(dc, old);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            DestroyIcon(icons[0]);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, [Out] IntPtr[] icons, [Out] uint[]? ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int cx, int cy, uint step, IntPtr brush, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
