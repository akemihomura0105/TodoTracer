using TodoTracer.Core.Settings;

namespace TodoTracer.Core;

public static class HotkeyBindingHelpers
{
    /// <summary>可提交给 RegisterHotKey 的组合（未录制的书签位仍可能仅存 TargetTodoId）。</summary>
    public static bool IsRegisterable(HotkeyBindingDto b) =>
        HotkeyActions.SupportsGlobalHotkeyConfigurable(b.Action)
        && b.VirtualKey != 0
        && b.Modifiers != HotkeyModifiers.None;

    /// <summary>后台槽位是否构成可注册的独立组合（仍需 <see cref="GetEffectiveAllowBackground"/> 为 true 才会注册）。</summary>
    public static bool IsBackgroundRegisterable(HotkeyBindingDto b) =>
        HotkeyActions.SupportsGlobalHotkeyConfigurable(b.Action)
        && b.BackgroundVirtualKey is { } vk && vk != 0
        && b.BackgroundModifiers is { } mods && mods != HotkeyModifiers.None;

    /// <summary>
    /// 与前台不同的后台组合；用于拆分为两条 <c>RegisterHotKey</c>。前后台 VK/修饰键完全一致时视为「未指定后台专用键」。
    /// </summary>
    public static bool HasDistinctBackgroundHotkey(HotkeyBindingDto b)
    {
        if (!IsBackgroundRegisterable(b))
            return false;

        var fm = (uint)b.Modifiers & 0x000Fu;
        var bk = (uint)b.BackgroundModifiers!.Value & 0x000Fu;
        return fm != bk || b.VirtualKey != b.BackgroundVirtualKey!.Value;
    }

    /// <summary>
    /// 解析是否允许后台触发：显式配置优先；否则按旧数据兼容规则推断（遗留「聚焦快速添加」等默认 false；「切换上一个计时候选」默认 false）。
    /// </summary>
    public static bool GetEffectiveAllowBackground(HotkeyBindingDto b) =>
        b.AllowBackground ?? LegacyUnspecifiedAllowBackground(b.Action);

    /// <summary>
    /// 是否拆成前台+后台两套注册（否则沿用单一注册与原有 AllowBackground 门控）。
    /// </summary>
    public static bool UsesSplitForegroundBackgroundRegistration(HotkeyBindingDto b) =>
        GetEffectiveAllowBackground(b) && HasDistinctBackgroundHotkey(b);

    private static bool LegacyUnspecifiedAllowBackground(HotkeyAction a) =>
        a is not (
            HotkeyAction.FocusQuickAdd
            or HotkeyAction.QuickCreateTodo
            or HotkeyAction.TimerPreviousTodo);
}
