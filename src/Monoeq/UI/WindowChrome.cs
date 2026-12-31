// Ported from MonoClip, UI/WindowChrome.cs (GPL-2.0-or-later).
using System.Runtime.InteropServices;
namespace Monoeq.UI;

// Rounded corners, border and dark scroll bars. Cosmetic only, so errors are ignored.
internal static class WindowChrome
{
    const int CornerPreference = 33, BorderColor = 34, Round = 2;
    public const int DropShadow = 0x00020000; // class style CS_DROPSHADOW
    public const int MinimizeBox = 0x00020000, SystemMenu = 0x00080000; // window styles that let the taskbar button minimize
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string? subAppName, string? subIdList);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    static void Set(IntPtr window, int attribute, int value) => DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
    public static void RoundedFrame(IntPtr window) { Set(window, CornerPreference, Round); Set(window, BorderColor, ColorTranslator.ToWin32(Look.Line)); }
    public static void DarkScrollbars(IntPtr window) => SetWindowTheme(window, "DarkMode_Explorer", null);
    public static void TakeForeground(IntPtr window) => SetForegroundWindow(window);
    public static void Restore(IntPtr window) { const int Command = 9; if (IsIconic(window)) ShowWindow(window, Command); SetForegroundWindow(window); }

    // Moves the window with the mouse, as if its title bar had been pressed.
    public static void Drag(IntPtr window) { const int TitleBarDown = 0x00A1, Caption = 2; ReleaseCapture(); SendMessage(window, TitleBarDown, Caption, 0); }
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
}
