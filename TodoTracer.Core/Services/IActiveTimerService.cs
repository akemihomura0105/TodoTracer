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
    /// 返回全部未完成、未归档的计时器候选（与热键切换顺序一致）：按最近计时段/创建时间排序，并遵循与每日刷新相同的「今日」周期边界规则处理「今日」标签的优先展示；正在计时的待办固定为列表第一项。
    /// </summary>
    Task<IReadOnlyList<TimerCandidateDto>> GetTimerCandidatesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 将 <see cref="Snapshot"/> 与数据库中未结束的计时段对齐（启动、恢复弹窗之后调用）。
    /// </summary>
    Task SyncSnapshotFromOpenSegmentAsync(CancellationToken cancellationToken = default);
}
