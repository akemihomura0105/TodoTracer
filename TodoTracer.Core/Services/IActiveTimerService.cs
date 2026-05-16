using TodoTracer.Core.Dtos;

namespace TodoTracer.Core.Services;

public interface IActiveTimerService
{
    TimerStateDto Snapshot { get; }

    event EventHandler<TimerStateChangedEventArgs>? StateChanged;

    Task StartForTodoAsync(Guid todoId, CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    Task ToggleAsync(CancellationToken cancellationToken = default);

    Task SwitchToTodoAsync(Guid todoId, CancellationToken cancellationToken = default);

    Task NextCandidateAsync(CancellationToken cancellationToken = default);

    Task PreviousCandidateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 按当前设置的候选模式返回有序候选待办（用于选择器等 UI）。
    /// </summary>
    Task<IReadOnlyList<TimerCandidateDto>> GetTimerCandidatesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 将 <see cref="Snapshot"/> 与数据库中未结束的计时段对齐（启动、恢复弹窗之后调用）。
    /// </summary>
    Task SyncSnapshotFromOpenSegmentAsync(CancellationToken cancellationToken = default);
}
