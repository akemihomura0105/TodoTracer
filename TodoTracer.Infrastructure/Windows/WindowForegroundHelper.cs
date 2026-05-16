using TodoTracer.Infrastructure.Interop;

namespace TodoTracer.Infrastructure.Windows;

/// <summary>
/// 与 <see cref="GlobalHotkeyManager"/> 一致的前台判定：前台 HWND 为主窗口或其子窗口时视为该主窗口处于交互前台。
/// </summary>
public static class WindowForegroundHelper
{
    public static bool IsWindowOrChildForeground(nint mainHwnd)
    {
        if (mainHwnd == 0)
            return false;

        var fg = User32.GetForegroundWindow();
        return fg != 0 && (fg == mainHwnd || User32.IsChild(mainHwnd, fg));
    }
}
