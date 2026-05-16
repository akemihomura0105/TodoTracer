using TodoTracer.Core;
using TodoTracer.Core.Settings;

namespace TodoTracer.Tests;

public sealed class HotkeyBindingHelpersTests
{
    [Fact]
    public void TimerStop_binding_is_never_registerable_even_with_valid_key()
    {
        var b = new HotkeyBindingDto(
            Guid.NewGuid(),
            HotkeyAction.TimerStop,
            HotkeyModifiers.Control,
            0x53,
            null,
            null);
        /* 遗留配置中可能仍存在 TimerStop：不得注册全局热键。 */
        Assert.False(HotkeyBindingHelpers.IsRegisterable(b));
    }

    [Fact]
    public void TimerStartPause_with_key_is_registerable()
    {
        var b = new HotkeyBindingDto(
            Guid.NewGuid(),
            HotkeyAction.TimerStartPause,
            HotkeyModifiers.Control,
            0x53,
            null,
            null);
        Assert.True(HotkeyBindingHelpers.IsRegisterable(b));
    }
}
