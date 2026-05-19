using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Settings;

namespace TodoTracer.Core.Services;

public interface ITodoCommandService
{
    Task<Guid> CreateTodoAsync(
        string title,
        string? description = null,
        IReadOnlyList<Guid>? initialTagIds = null,
        CancellationToken cancellationToken = default);

    Task UpdateTodoAsync(
        Guid id,
        string title,
        string? description,
        DateTime? dueDate,
        double? sortOrder,
        CancellationToken cancellationToken = default);

    Task SetCompletedAsync(Guid id, bool completed, CancellationToken cancellationToken = default);

    Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default);

    Task DeleteTodoAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Guid> CreateCustomTagAsync(string displayName, CancellationToken cancellationToken = default);

    /// <summary>按侧栏顺序更新全部自定义标签的展示顺序（NavSidebarOrder）。</summary>
    Task UpdateCustomTagsNavOrderAsync(IReadOnlyList<Guid> orderedCustomTagIds, CancellationToken cancellationToken = default);

    Task RenameTagAsync(Guid tagId, string newDisplayName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 删除自定义标签；返回因该标签被移除而一并删除的智能列表 Id（仅剩此标签的智能列表）。
    /// </summary>
    Task<IReadOnlyList<Guid>> DeleteTagAsync(Guid tagId, CancellationToken cancellationToken = default);

    Task AddTagToTodoAsync(Guid todoId, Guid tagId, CancellationToken cancellationToken = default);

    Task RemoveTagFromTodoAsync(Guid todoId, Guid tagId, CancellationToken cancellationToken = default);

    Task<Guid> CreateSmartListAsync(
        string name,
        SmartListCombineMode mode,
        IReadOnlyList<Guid> tagIds,
        CancellationToken cancellationToken = default);

    Task UpdateSmartListAsync(
        Guid id,
        string name,
        SmartListCombineMode mode,
        IReadOnlyList<Guid> tagIds,
        CancellationToken cancellationToken = default);

    Task DeleteSmartListAsync(Guid id, CancellationToken cancellationToken = default);
}
