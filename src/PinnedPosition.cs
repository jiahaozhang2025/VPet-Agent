using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Forms;

namespace VPetCompanion;

// Use desktop pixels for positions so the saved point works across monitors with different DPI.
internal sealed record PinnedPosition(int X, int Y)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out WindowRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    public static PinnedPosition? Capture(Window? window)
    {
        if (window?.WindowState != WindowState.Normal) return null;
        return GetWindowRect(new WindowInteropHelper(window).Handle, out var rect)
            ? new PinnedPosition(rect.Left, rect.Top) : null;
    }

    public static PinnedPosition? Restore(string path, Window? window)
    {
        if (window == null || !File.Exists(path)) return null;
        try
        {
            var saved = JsonSerializer.Deserialize<PinnedPosition>(File.ReadAllText(path));
            var handle = new WindowInteropHelper(window).Handle;
            if (saved == null || !GetWindowRect(handle, out var rect)) return null;
            var bounds = new Rectangle(saved.X, saved.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
            if (!Screen.AllScreens.Any(screen =>
            {
                var visible = Rectangle.Intersect(bounds, screen.WorkingArea);
                return visible.Width >= Math.Min(48, bounds.Width) && visible.Height >= Math.Min(48, bounds.Height);
            })) return null;
            const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
            return SetWindowPos(handle, IntPtr.Zero, saved.X, saved.Y, 0, 0, keepSizeOrderAndFocus) ? saved : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(string path, PinnedPosition? spot)
    {
        string pending = path + ".tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(spot));
        File.Move(pending, path, true);
    }
}
