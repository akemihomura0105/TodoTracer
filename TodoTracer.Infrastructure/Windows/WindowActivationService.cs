using System.Runtime.InteropServices;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Interop;

namespace TodoTracer.Infrastructure.Windows;

public sealed class WindowActivationService : IWindowActivationService
{
    public void ActivateOrMinimizeIfForeground(nint hwnd)
    {
        if (hwnd == 0)
            return;

        if (User32.GetForegroundWindow() == hwnd && !User32.IsIconic(hwnd))
        {
            _ = User32.ShowWindow(hwnd, User32.SW_MINIMIZE);
            return;
        }

        Activate(hwnd);
    }

    public void Activate(nint hwnd)
    {
        if (hwnd == 0)
            return;

        _ = User32.ShowWindow(hwnd, User32.SW_RESTORE);

        if (!User32.SetForegroundWindow(hwnd))
        {
            var flash = new User32.FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<User32.FLASHWINFO>(),
                hwnd = hwnd,
                dwFlags = User32.FLASHW_TRAY | User32.FLASHW_TIMERNOFG,
                uCount = 5,
                dwTimeout = 0
            };
            _ = User32.FlashWindowEx(ref flash);
        }
    }
}
