namespace TodoTracer.Core;

public static class HotkeyLocalization
{
    public static string ActionDisplayName(HotkeyAction action) => action switch
    {
        HotkeyAction.ActivateMainWindow => "激活主窗口",
        HotkeyAction.QuickCreateTodo => "快速创建待办",
        HotkeyAction.TimerStartPause => "计时开始 / 暂停",
        HotkeyAction.TimerStop => "停止计时",
        HotkeyAction.TimerNextTodo => "切换到下一个计时候选",
        HotkeyAction.TimerPreviousTodo => "切换到上一个计时候选",
        _ => action.ToString()
    };
}
