using TodoTracer.Core.Settings;

namespace TodoTracer.Core;

public static class HotkeyBindingHelpers
{
    /// <summary>可提交给 RegisterHotKey 的组合（未录制的书签位仍可能仅存 TargetTodoId）。</summary>
    public static bool IsRegisterable(HotkeyBindingDto b) =>
        HotkeyActions.SupportsGlobalHotkeyConfigurable(b.Action)
        && b.VirtualKey != 0
        && b.Modifiers != HotkeyModifiers.None;

    /// <summary>
    /// 解析是否允许后台触发：显式配置优先；否则按旧数据兼容规则推断（除「聚焦快速添加」外默认与升级前一致，允许全局）。
    /// </summary>
    public static bool GetEffectiveAllowBackground(HotkeyBindingDto b) =>
        b.AllowBackground ?? LegacyUnspecifiedAllowBackground(b.Action);

    private static bool LegacyUnspecifiedAllowBackground(HotkeyAction a) =>
        a != HotkeyAction.FocusQuickAdd;
}
