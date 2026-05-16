using System.Text;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;

namespace TodoTracer.Core;

public static class HotkeyFormatter
{
    public static string Format(HotkeyModifiers modifiers, uint virtualKey) =>
        Format((uint)modifiers & 0x000Fu, virtualKey);

    public static string Format(uint modifierBits, uint virtualKey)
    {
        var sb = new StringBuilder();
        if ((modifierBits & 0x0008) != 0)
            _ = sb.Append("Win + ");
        if ((modifierBits & 0x0002) != 0)
            _ = sb.Append("Ctrl + ");
        if ((modifierBits & 0x0004) != 0)
            _ = sb.Append("Shift + ");
        if ((modifierBits & 0x0001) != 0)
            _ = sb.Append("Alt + ");

        sb.Append(VirtualKeyToDisplay(virtualKey));
        return sb.ToString().TrimEnd();
    }

    private static string VirtualKeyToDisplay(uint vk)
    {
        // 常见键的友好名称（其余退回 VK 十六进制）
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x1B => "Esc",
            0x20 => "Space",
            >= 0x30 and <= 0x39 => ((char)vk).ToString(),
            >= 0x41 and <= 0x5A => ((char)vk).ToString(),
            >= 0x60 and <= 0x69 => $"小键盘 {vk - 0x60}",
            0x6A => "小键盘 *",
            0x6B => "小键盘 +",
            0x6D => "小键盘 -",
            0x6E => "小键盘 .",
            0x6F => "小键盘 /",
            0x70 => "F1",
            0x71 => "F2",
            0x72 => "F3",
            0x73 => "F4",
            0x74 => "F5",
            0x75 => "F6",
            0x76 => "F7",
            0x77 => "F8",
            0x78 => "F9",
            0x79 => "F10",
            0x7A => "F11",
            0x7B => "F12",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            _ => $"VK_0x{vk:X2}"
        };
    }

    /// <summary>用于注册失败提示：区分前台/后台槽位。</summary>
    public static string FormatRegistrationFailureLine(HotkeyRegistrationFailure f)
    {
        uint mods;
        uint vk;
        if (f.Slot == HotkeyRegistrationSlot.Background)
        {
            mods = (uint)(f.Binding.BackgroundModifiers ?? f.Binding.Modifiers) & 0x000Fu;
            vk = f.Binding.BackgroundVirtualKey ?? f.Binding.VirtualKey;
        }
        else
        {
            mods = (uint)f.Binding.Modifiers & 0x000Fu;
            vk = f.Binding.VirtualKey;
        }

        var slotLabel = f.Slot == HotkeyRegistrationSlot.Background ? "后台" : "前台";
        return $"• {HotkeyLocalization.ActionDisplayName(f.Binding.Action)}（{slotLabel}）：" +
               $"{Format(mods, vk)} — {HotkeyWin32Error.Describe(f.Win32ErrorCode)}";
    }
}
