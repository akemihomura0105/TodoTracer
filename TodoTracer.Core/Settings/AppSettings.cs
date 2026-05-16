using TodoTracer.Core;

namespace TodoTracer.Core.Settings;

public sealed record HotkeyBindingDto(
    Guid Id,
    HotkeyAction Action,
    HotkeyModifiers Modifiers,
    uint VirtualKey,
    Guid? QuickCreateProfileId);

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public sealed class AppSettings
{
    public bool TodayRefreshEnabled { get; set; } = true;

    /// <summary>Local time of day when today tag should refresh.</summary>
    public TimeOnly TodayRefreshTime { get; set; } = new(0, 1);

    /// <summary>Last local calendar day (yyyy-MM-dd) when refresh ran successfully.</summary>
    public string? LastTodayRefreshLocalDate { get; set; }

    public TimerCandidateMode TimerCandidateMode { get; set; } = TimerCandidateMode.TodayIncomplete;

    public int RecentN { get; set; } = 5;

    public bool AutoStartTimerOnSwitch { get; set; } = true;

    public bool AllowTimerOnCompletedTodos { get; set; }

    public List<HotkeyBindingDto> Hotkeys { get; set; } = new();

    /// <summary>
    /// 用户是否曾从设置页保存过快捷键配置。为 false 且 <see cref="Hotkeys"/> 为空时，启动时仍使用内置默认组合。
    /// </summary>
    public bool HotkeysUserCustomized { get; set; }

    public string TodayDisplayName { get; set; } = "今日";
    public string InboxDisplayName { get; set; } = "未完成";
}
