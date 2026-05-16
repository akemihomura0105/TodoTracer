using TodoTracer.Core.Settings;

namespace TodoTracer.Core;

/// <summary>
/// 将快捷键录制时用到的修饰键检测结果映射为与 <see cref="RegisterHotKey"/> 对齐的 Flags。
/// 逻辑集中于此便于单元回归（与 UI 读取键状态的具体 API 无关）。
/// </summary>
public static class HotkeyRecordingModifiers
{
    /// <summary>
    /// Ctrl/Shift/Alt 使用 Win32 VK_* 组合语义（任一左/右都算按下）；Win 仅以左/右 Win 的真实 VK 判定。
    /// </summary>
    public static HotkeyModifiers FromPhysicalHints(
        bool controlDown,
        bool shiftDown,
        bool altDown,
        bool winDown)
    {
        var m = HotkeyModifiers.None;
        if (controlDown)
            m |= HotkeyModifiers.Control;
        if (shiftDown)
            m |= HotkeyModifiers.Shift;
        if (altDown)
            m |= HotkeyModifiers.Alt;
        if (winDown)
            m |= HotkeyModifiers.Win;
        return m;
    }
}
