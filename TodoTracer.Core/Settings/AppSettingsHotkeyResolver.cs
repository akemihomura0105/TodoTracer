using TodoTracer.Core;

namespace TodoTracer.Core.Settings;

/// <summary>
/// 解析「数据库中的设置」到实际要注册的全局热键列表（含首次启动时的内置默认）。
/// </summary>
public static class AppSettingsHotkeyResolver
{
    public static IReadOnlyList<HotkeyBindingDto> GetEffectiveHotkeys(AppSettings settings)
    {
        if (settings.Hotkeys.Count > 0)
            return settings.Hotkeys;

        if (!settings.HotkeysUserCustomized)
            return CreateBuiltinDefaults();

        return Array.Empty<HotkeyBindingDto>();
    }

    /// <summary>内置热键默认列表（每次返回新 Guid）。</summary>
    public static IReadOnlyList<HotkeyBindingDto> CreateBuiltinDefaults() =>
    [
        new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.ActivateMainWindow,
            HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x51, null, null, true),
        new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.QuickCreateTodo,
            HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x4E, null, null, true),
        new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.FocusQuickAdd,
            HotkeyModifiers.Control, 0x4E, null, null, false),
        new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.TimerStartPause,
            HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x20, null, null, true),
        new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.TimerNextTodo,
            HotkeyModifiers.Control, 0x09, null, null, true),
        new HotkeyBindingDto(Guid.NewGuid(), HotkeyAction.TimerPreviousTodo,
            HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x09, null, null, true)
    ];

    /// <summary>
    /// 为设置页构造「每个动作至多一条」的映射：优先用已保存的，否则用内置默认中的对应项。
    /// </summary>
    public static Dictionary<HotkeyAction, HotkeyBindingDto?> GetEditorBindings(AppSettings settings)
    {
        var map = new Dictionary<HotkeyAction, HotkeyBindingDto?>();
        foreach (HotkeyAction a in Enum.GetValues<HotkeyAction>())
            map[a] = null;

        foreach (var b in settings.Hotkeys)
            map[b.Action] = b;

        if (settings.Hotkeys.Count == 0 && !settings.HotkeysUserCustomized)
        {
            foreach (var b in CreateBuiltinDefaults())
                map[b.Action] = b;
        }

        return map;
    }
}
