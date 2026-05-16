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
    public void FocusQuickAdd_binding_is_never_registerable_even_with_valid_key()
    {
        var b = new HotkeyBindingDto(
            Guid.NewGuid(),
            HotkeyAction.FocusQuickAdd,
            HotkeyModifiers.Control,
            0x4E,
            null,
            null);
        Assert.False(HotkeyBindingHelpers.IsRegisterable(b));
    }

    [Fact]
    public void QuickCreateTodo_binding_is_never_registerable_even_with_valid_key()
    {
        var b = new HotkeyBindingDto(
            Guid.NewGuid(),
            HotkeyAction.QuickCreateTodo,
            HotkeyModifiers.Control | HotkeyModifiers.Shift,
            0x4E,
            null,
            null);
        Assert.False(HotkeyBindingHelpers.IsRegisterable(b));
    }

    [Fact]
    public void TimerBookmark1_with_Ctrl_Alt_digit1_is_registerable()
    {
        var b = new HotkeyBindingDto(
            Guid.NewGuid(),
            HotkeyAction.TimerBookmark1,
            HotkeyModifiers.Control | HotkeyModifiers.Alt,
            0x31,
            null,
            Guid.NewGuid());
        Assert.True(HotkeyBindingHelpers.IsRegisterable(b));
    }

    [Fact]
    public void Distinct_background_requires_allow_background_and_different_combo()
    {
        var same = new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.TimerStartPause, HotkeyModifiers.Control, 0x53,
            null, null, true, HotkeyModifiers.Control, 0x53);
        Assert.False(HotkeyBindingHelpers.HasDistinctBackgroundHotkey(same));

        var diff = same with { BackgroundVirtualKey = (uint)'T' };
        Assert.True(HotkeyBindingHelpers.HasDistinctBackgroundHotkey(diff));

        var offBg = diff with { AllowBackground = false };
        Assert.True(HotkeyBindingHelpers.HasDistinctBackgroundHotkey(offBg));
        Assert.False(HotkeyBindingHelpers.UsesSplitForegroundBackgroundRegistration(offBg));
    }
}
