using TodoTracer.Core;
using TodoTracer.Core.Settings;

namespace TodoTracer.Tests;

public sealed class HotkeyRecordingModifiersTests
{
    [Fact]
    public void FromPhysicalHints_CtrlShiftWin_MatchesSeparateBits()
    {
        var onlyCtrlShift = HotkeyRecordingModifiers.FromPhysicalHints(true, true, false, false);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Shift, onlyCtrlShift);
        Assert.Equal(
            HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Win,
            HotkeyRecordingModifiers.FromPhysicalHints(true, true, false, true));
        Assert.False(onlyCtrlShift.HasFlag(HotkeyModifiers.Win));
    }

    [Fact]
    public void FromPhysicalHints_AltIndependent()
    {
        var m = HotkeyRecordingModifiers.FromPhysicalHints(false, false, true, false);
        Assert.Equal(HotkeyModifiers.Alt, m);
        Assert.False(m.HasFlag(HotkeyModifiers.Control));
        Assert.False(m.HasFlag(HotkeyModifiers.Win));
    }
}
