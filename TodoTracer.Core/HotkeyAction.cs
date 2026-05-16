namespace TodoTracer.Core;

public enum HotkeyAction
{
    ActivateMainWindow = 0,

    /// <summary>已移除全局「快速创建」热键。保留数值 1 以兼容旧版设置 JSON。</summary>
    QuickCreateTodo = 1,
    TimerStartPause = 2,
    TimerStop = 3,
    TimerNextTodo = 4,
    TimerPreviousTodo = 5,
    TimerBookmark1 = 6,
    TimerBookmark2 = 7,
    TimerBookmark3 = 8,
    TimerBookmark4 = 9,
    TimerBookmark5 = 10,

    /// <summary>已移除：请勿使用。保留数值 11 以兼容旧版设置 JSON。</summary>
    FocusQuickAdd = 11
}

public static class HotkeyActions
{
    /// <summary>可在设置中编辑并注册为全局快捷键的动作（停止计时仅能通过主窗口按钮）。</summary>
    public static bool SupportsGlobalHotkeyConfigurable(HotkeyAction a) =>
        a != HotkeyAction.TimerStop
        && a != HotkeyAction.FocusQuickAdd
        && a != HotkeyAction.QuickCreateTodo;

    public static bool IsTimerBookmark(HotkeyAction a) =>
        a is >= HotkeyAction.TimerBookmark1 and <= HotkeyAction.TimerBookmark5;
}

