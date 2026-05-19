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

    /// <summary>
    /// 在主窗口失去焦点时为 false：<c>RegisterHotKey</c> 会全局占用快捷键，单靠 WM 过滤无法把按键让给其它进程。
    /// 为 true 时再注册前台专用槽位与不允许后台的统一热键。
    /// </summary>
    HotkeyApplyResult SetForegroundRestrictedHotkeysEnabled(bool enabled);

    event EventHandler<HotkeyInvokedEventArgs>? HotkeyInvoked;
}
