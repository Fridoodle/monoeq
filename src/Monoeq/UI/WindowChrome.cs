// Ported from MonoClip, UI/WindowChrome.cs (GPL-2.0-or-later).
using System.Runtime.InteropServices;
namespace Monoeq.UI;

// Rounded corners, border and dark scroll bars. Cosmetic only, so errors are ignored.
internal static class WindowChrome
{
    const int CornerPreference = 33, BorderColor = 34, Round = 2;
    public const int DropShadow = 0x00020000; // class style CS_DROPSHADOW
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string? subAppName, string? subIdList);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    static void Set(IntPtr window, int attribute, int value) => DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
    public static void RoundedFrame(IntPtr window) { Set(window, CornerPreference, Round); Set(window, BorderColor, ColorTranslator.ToWin32(Look.Line)); }
    public static void DarkScrollbars(IntPtr window) => SetWindowTheme(window, "DarkMode_Explorer", null);
    // Without the foreground the popup would not get the focus, and so never close by itself.
    public static void TakeForeground(IntPtr window) => SetForegroundWindow(window);
}
