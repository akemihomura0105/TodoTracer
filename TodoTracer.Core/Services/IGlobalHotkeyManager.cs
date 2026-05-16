using TodoTracer.Core.Settings;

namespace TodoTracer.Core.Services;

public sealed class HotkeyInvokedEventArgs(HotkeyBindingDto binding) : EventArgs
{
    public HotkeyBindingDto Binding { get; } = binding;
}

public interface IGlobalHotkeyManager
{
    void Attach(nint hwnd);

    void Detach();

    /// <summary>
    /// 注册全局热键。失败时会回滚到调用前的注册状态并返回错误明细。
    /// </summary>
    HotkeyApplyResult ApplyBindings(IReadOnlyList<HotkeyBindingDto> bindings);

    event EventHandler<HotkeyInvokedEventArgs>? HotkeyInvoked;
}
