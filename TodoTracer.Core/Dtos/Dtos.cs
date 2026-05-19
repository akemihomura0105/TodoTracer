using TodoTracer.Core;

namespace TodoTracer.Core.Dtos;

public sealed record TodoSummaryDto(
    Guid Id,
    string Title,
    bool IsCompleted,
    bool IsArchived,
    DateTime? DueDate,
    DateTime UpdatedAtUtc,
    double SortOrder,
    IReadOnlyList<Guid> TagIds);

public sealed record TodoDetailDto(
    Guid Id,
    string Title,
    string? Description,
    bool IsCompleted,
    bool IsArchived,
    DateTime? DueDate,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    double SortOrder,
    IReadOnlyList<Guid> TagIds);

public sealed record TagDto(
    Guid Id,
    TagKind Kind,
    string DisplayName,
    int TodoCount,
    double NavSidebarOrder);

public sealed record SmartListDto(Guid Id, string Name, SmartListCombineMode CombineMode, IReadOnlyList<Guid> TagIds);

public sealed record StatisticsRowDto(Guid TodoId, string Title, TimeSpan TotalDuration);

public sealed record TimerStateDto(
    bool IsRunning,
    Guid? ActiveTodoId,
    string? ActiveTodoTitle,
    DateTime? SegmentStartedAtUtc);

/// <summary>计时器候选（展示与热键/选择器共用，条数由服务层截断）。</summary>
public sealed record TimerCandidateDto(Guid Id, string Title);

/// <summary>
/// <see cref="IActiveTimerService.StateChanged"/> 的更新来源，用于区分用户操作与启动时与数据库对齐。
/// </summary>
public enum TimerStateUpdateKind
{
    Normal,
    SyncedFromOpenSegment,
}

public sealed class TimerStateChangedEventArgs : EventArgs
{
    public TimerStateChangedEventArgs(
        TimerStateDto state,
        TimerStateDto previousState,
        TimerStateUpdateKind updateKind = TimerStateUpdateKind.Normal)
    {
        State = state;
        PreviousState = previousState;
        UpdateKind = updateKind;
    }

    public TimerStateDto State { get; }
    public TimerStateDto PreviousState { get; }
    public TimerStateUpdateKind UpdateKind { get; }
}
