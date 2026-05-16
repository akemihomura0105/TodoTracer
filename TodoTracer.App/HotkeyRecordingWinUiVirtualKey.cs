using Windows.System;

namespace TodoTracer.App;

/// <summary>将 WinUI <see cref="VirtualKey"/> 转为与 user32 <c>RegisterHotKey</c> 一致的 VK（主键盘区数字与常用键显式映射）。</summary>
internal static class HotkeyRecordingWinUiVirtualKey
{
    internal static uint ToRegisterVirtualKey(VirtualKey key) =>
        key switch
        {
            VirtualKey.Number0 => 0x30,
            VirtualKey.Number1 => 0x31,
            VirtualKey.Number2 => 0x32,
            VirtualKey.Number3 => 0x33,
            VirtualKey.Number4 => 0x34,
            VirtualKey.Number5 => 0x35,
            VirtualKey.Number6 => 0x36,
            VirtualKey.Number7 => 0x37,
            VirtualKey.Number8 => 0x38,
            VirtualKey.Number9 => 0x39,
            VirtualKey.NumberPad0 => 0x60,
            VirtualKey.NumberPad1 => 0x61,
            VirtualKey.NumberPad2 => 0x62,
            VirtualKey.NumberPad3 => 0x63,
            VirtualKey.NumberPad4 => 0x64,
            VirtualKey.NumberPad5 => 0x65,
            VirtualKey.NumberPad6 => 0x66,
            VirtualKey.NumberPad7 => 0x67,
            VirtualKey.NumberPad8 => 0x68,
            VirtualKey.NumberPad9 => 0x69,
            _ => (uint)key
        };
}
