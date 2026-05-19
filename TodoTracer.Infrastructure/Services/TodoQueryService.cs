using Microsoft.EntityFrameworkCore;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class TodoQueryService(IDbContextFactory<TodoTracerDbContext> dbFactory, ITagRegistry tagRegistry)
    : ITodoQueryService
{
    public async Task<IReadOnlyList<TodoSummaryDto>> QueryInboxAsync(CancellationToken cancellationToken = default)
    {
        var inboxId = await tagRegistry.GetFallbackInboxTagIdAsync(cancellationToken);
        var residentId = await tagRegistry.GetResidentTagIdAsync(cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Todos.AsNoTracking()
            .Where(t => !t.IsArchived)
            .Where(t => t.TodoTags.Any(tt => tt.TagId == inboxId))
            .Where(t => !t.TodoTags.Any(tt => tt.TagId == residentId))
            .OrderBy(t => t.SortOrder)
            .ThenByDescending(t => t.UpdatedAtUtc)
            .Select(t => ProjectSummary(t));

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TodoSummaryDto>> QueryTodayAsync(CancellationToken cancellationToken = default)
    {
        var todayId = await tagRegistry.GetTodayTagIdAsync(cancellationToken);
        return await QueryByTagAsync(todayId, cancellationToken);
    }

    public async Task<IReadOnlyList<TodoSummaryDto>> QueryIncompleteExcludingTodayAsync(CancellationToken cancellationToken = default)
    {
        var todayId = await tagRegistry.GetTodayTagIdAsync(cancellationToken);
        var residentId = await tagRegistry.GetResidentTagIdAsync(cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Todos.AsNoTracking()
            .Where(t => !t.IsArchived && !t.IsCompleted)
            .Where(t => !t.TodoTags.Any(tt => tt.TagId == todayId))
            .Where(t => !t.TodoTags.Any(tt => tt.TagId == residentId))
            .OrderByDescending(t => t.UpdatedAtUtc)
            .Select(t => ProjectSummary(t))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TodoSummaryDto>> QueryByTagAsync(Guid tagId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Todos.AsNoTracking()
            .Where(t => !t.IsArchived)
            .Where(t => t.TodoTags.Any(tt => tt.TagId == tagId))
            .OrderBy(t => t.SortOrder)
            .ThenByDescending(t => t.UpdatedAtUtc)
            .Select(t => ProjectSummary(t));

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TodoSummaryDto>> QuerySmartListAsync(Guid smartListId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var list = await db.SmartLists.AsNoTracking().Include(x => x.Tags).SingleOrDefaultAsync(x => x.Id == smartListId, cancellationToken)
            ?? throw new InvalidOperationException("找不到智能列表。");

        var tagIds = list.Tags.Select(t => t.TagId).Distinct().ToList();
        if (tagIds.Count == 0)
            return Array.Empty<TodoSummaryDto>();

        IQueryable<Todo> q = db.Todos.AsNoTracking().Where(t => !t.IsArchived);

        if (list.CombineMode == SmartListCombineMode.And)
        {
            var needed = tagIds.Count;
            q = q.Where(t => t.TodoTags.Count(tt => tagIds.Contains(tt.TagId)) == needed);
        }
        else
        {
            q = q.Where(t => t.TodoTags.Any(tt => tagIds.Contains(tt.TagId)));
        }

        var rows = await q
            .OrderBy(t => t.SortOrder)
            .ThenByDescending(t => t.UpdatedAtUtc)
            .Select(t => ProjectSummary(t))
            .ToListAsync(cancellationToken);

        return rows;
    }

    public async Task<TodoDetailDto?> GetTodoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Todos.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new TodoDetailDto(
                t.Id,
                t.Title,
                t.Description,
                t.IsCompleted,
                t.IsArchived,
                t.DueDate,
                t.CreatedAtUtc,
                t.UpdatedAtUtc,
                t.SortOrder,
                t.TodoTags.Select(tt => tt.TagId).ToList()))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tags.AsNoTracking()
            .OrderBy(static t => t.Kind == TagKind.Today
                ? 0
                : t.Kind == TagKind.FallbackInbox
                    ? 1
                    : t.Kind == TagKind.Resident
                        ? 2
                        : 3)
            .ThenBy(t => t.NavSidebarOrder)
            .ThenBy(t => t.DisplayName)
            .ThenBy(t => t.Id)
            .Select(t => new TagDto(
                t.Id,
                t.Kind,
                t.DisplayName,
                t.TodoTags.Count(tt => !tt.Todo.IsArchived),
                t.Kind == TagKind.Custom ? t.NavSidebarOrder : 0))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SmartListDto>> GetSmartListsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.SmartLists.AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new SmartListDto(x.Id, x.Name, x.CombineMode, x.Tags.Select(t => t.TagId).ToList()))
            .ToListAsync(cancellationToken);
    }

    private static TodoSummaryDto ProjectSummary(Todo t) =>
        new(
            t.Id,
            t.Title,
            t.IsCompleted,
            t.IsArchived,
            t.DueDate,
            t.UpdatedAtUtc,
            t.SortOrder,
            t.TodoTags.Select(tt => tt.TagId).ToList());
}
