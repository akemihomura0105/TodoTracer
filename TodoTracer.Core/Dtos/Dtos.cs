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
    int TodoCount);

public sealed record SmartListDto(Guid Id, string Name, SmartListCombineMode CombineMode, IReadOnlyList<Guid> TagIds);

public sealed record StatisticsRowDto(Guid TodoId, string Title, TimeSpan TotalDuration);

public sealed record TimerStateDto(
    bool IsRunning,
    Guid? ActiveTodoId,
    string? ActiveTodoTitle,
    DateTime? SegmentStartedAtUtc);

/// <summary>用于计时器候选列表（与设置中的候选模式一致）。</summary>
public sealed record TimerCandidateDto(Guid Id, string Title);

public sealed class TimerStateChangedEventArgs(TimerStateDto state) : EventArgs
{
    public TimerStateDto State { get; } = state;
}
