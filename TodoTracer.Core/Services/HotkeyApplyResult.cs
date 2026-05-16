using TodoTracer.Core.Settings;

namespace TodoTracer.Core.Services;

public enum HotkeyRegistrationSlot
{
    Foreground,
    Background
}

public sealed record HotkeyRegistrationFailure(
    HotkeyBindingDto Binding,
    int Win32ErrorCode,
    HotkeyRegistrationSlot Slot = HotkeyRegistrationSlot.Foreground);

public sealed class HotkeyApplyResult
{
    public static HotkeyApplyResult Success { get; } = new(true, Array.Empty<HotkeyRegistrationFailure>());

    public bool Ok { get; }
    public IReadOnlyList<HotkeyRegistrationFailure> Failures { get; }

    public HotkeyApplyResult(bool ok, IReadOnlyList<HotkeyRegistrationFailure> failures)
    {
        Ok = ok;
        Failures = failures;
    }

    public static HotkeyApplyResult Failed(IReadOnlyList<HotkeyRegistrationFailure> failures) =>
        new(false, failures);
}
