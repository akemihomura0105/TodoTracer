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

    Task RenameTagAsync(Guid tagId, string newDisplayName, CancellationToken cancellationToken = default);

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

    Task SetPinnedTimerOrderAsync(IReadOnlyList<Guid> todoIdsInOrder, CancellationToken cancellationToken = default);

    Task PinTodoForTimerAsync(Guid todoId, CancellationToken cancellationToken = default);

    Task UnpinTodoForTimerAsync(Guid todoId, CancellationToken cancellationToken = default);
}
