using TodoTracer.Core.Dtos;

namespace TodoTracer.Core.Services;

public interface ITodoQueryService
{
    Task<IReadOnlyList<TodoSummaryDto>> QueryInboxAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TodoSummaryDto>> QueryTodayAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 未完成且未归档、且当前不带有「今日」保留标签的待办（用于今日页侧栏快速加入）。
    /// </summary>
    Task<IReadOnlyList<TodoSummaryDto>> QueryIncompleteExcludingTodayAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TodoSummaryDto>> QueryByTagAsync(Guid tagId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TodoSummaryDto>> QuerySmartListAsync(Guid smartListId, CancellationToken cancellationToken = default);

    Task<TodoDetailDto?> GetTodoAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmartListDto>> GetSmartListsAsync(CancellationToken cancellationToken = default);
}
