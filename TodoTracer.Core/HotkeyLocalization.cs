namespace TodoTracer.Core;

public static class HotkeyLocalization
{
    public static string ActionDisplayName(HotkeyAction action) => action switch
    {
        HotkeyAction.ActivateMainWindow => "激活主窗口",
        HotkeyAction.QuickCreateTodo => "快速创建待办",
        HotkeyAction.FocusQuickAdd => "聚焦快速添加栏",
        HotkeyAction.TimerStartPause => "计时开始 / 暂停",
        HotkeyAction.TimerNextTodo => "切换到下一个计时候选",
        HotkeyAction.TimerPreviousTodo => "切换到上一个计时候选",
        HotkeyAction.TimerBookmark1 => "计时书签 1（切换待办）",
        HotkeyAction.TimerBookmark2 => "计时书签 2（切换待办）",
        HotkeyAction.TimerBookmark3 => "计时书签 3（切换待办）",
        HotkeyAction.TimerBookmark4 => "计时书签 4（切换待办）",
        HotkeyAction.TimerBookmark5 => "计时书签 5（切换待办）",
        _ => action.ToString()
    };
}
