using System.Runtime.InteropServices;
using TodoTracer.Core;
using TodoTracer.Core.Settings;

namespace TodoTracer.Infrastructure.Windows;

/// <summary>
/// WinUI / InputKeyboardSource 对部分修饰键的线程内状态不可靠（例如 Ctrl 误读、Win 误报），录制时用异步物理键状态更贴近 RegisterHotKey。
/// </summary>
public static class HotkeyRecordingPhysicalModifiers
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkLeftControl = 0xA2;
    private const int VkRightControl = 0xA3;
    private const int VkMenu = 0x12;
    private const int VkLeftWin = 0x5B;
    private const int VkRightWin = 0x5C;

    [DllImport("user32.dll", CharSet = CharSet.Auto, ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int vKey);

    private static bool AsyncIsDown(int virtualKeyCode) =>
        (GetAsyncKeyState(virtualKeyCode) & unchecked((short)0x8000)) != 0;

    /// <summary>
    /// 采样物理按键是否仍被按住（与全局热键、XAML 键盘路由解耦）。
    /// </summary>
    public static bool IsPhysicalKeyDown(int virtualKeyCode) => AsyncIsDown(virtualKeyCode);

    /// <summary>
    /// 任一 Ctrl（左/右/通用 VK）是否仍被物理按住。快速连按 Tab 时左/右 Ctrl 位可能瞬时误报松开，
    /// 与 VK_CONTROL 取并集可提高「按住 Ctrl 连切」时的稳定性。
    /// </summary>
    public static bool IsPhysicalControlDown() =>
        AsyncIsDown(VkLeftControl) || AsyncIsDown(VkRightControl) || AsyncIsDown(VkControl);

    /// <inheritdoc cref="HotkeyRecordingModifiers.FromPhysicalHints"/>
    public static HotkeyModifiers Snapshot()
    {
        var ctrl = IsPhysicalControlDown();
        var shift = AsyncIsDown(VkShift);
        var alt = AsyncIsDown(VkMenu);
        var win = AsyncIsDown(VkLeftWin) || AsyncIsDown(VkRightWin);
        return HotkeyRecordingModifiers.FromPhysicalHints(ctrl, shift, alt, win);
    }
}
