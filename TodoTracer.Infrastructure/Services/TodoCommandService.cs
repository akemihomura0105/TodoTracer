using Microsoft.EntityFrameworkCore;
using TodoTracer.Core;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class TodoCommandService(IDbContextFactory<TodoTracerDbContext> dbFactory, ITagRegistry tagRegistry)
    : ITodoCommandService
{
    public async Task<Guid> CreateTodoAsync(
        string title,
        string? description = null,
        IReadOnlyList<Guid>? initialTagIds = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("标题不能为空。", nameof(title));

        var now = DateTime.UtcNow;
        var todo = new Todo
        {
            Id = Guid.NewGuid(),
            Title = title.Trim(),
            Description = description,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.Todos.Add(todo);

        var inboxId = await tagRegistry.GetFallbackInboxTagIdAsync(cancellationToken);
        var mergedTagIds = new HashSet<Guid> { inboxId };
        if (initialTagIds is not null)
        {
            foreach (var tagId in initialTagIds)
                mergedTagIds.Add(tagId);
        }

        foreach (var tagId in mergedTagIds)
            db.TodoTags.Add(new TodoTag { TodoId = todo.Id, TagId = tagId });

        await db.SaveChangesAsync(cancellationToken);
        return todo.Id;
    }

    public async Task UpdateTodoAsync(
        Guid id,
        string title,
        string? description,
        DateTime? dueDate,
        double? sortOrder,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var todo = await db.Todos.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("找不到待办。");

        todo.Title = title;
        todo.Description = description;
        todo.DueDate = dueDate;
        if (sortOrder is not null)
            todo.SortOrder = sortOrder.Value;

        todo.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetCompletedAsync(Guid id, bool completed, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var todo = await db.Todos.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("找不到待办。");

        todo.IsCompleted = completed;
        todo.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var todo = await db.Todos.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("找不到待办。");

        todo.IsArchived = archived;
        todo.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteTodoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var todo = await db.Todos.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (todo is null)
            return;

        db.Todos.Remove(todo);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid> CreateCustomTagAsync(string displayName, CancellationToken cancellationToken = default)
    {
        await tagRegistry.ValidateCustomTagNameAsync(displayName, cancellationToken);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tag = new Tag
        {
            Id = Guid.NewGuid(),
            Kind = TagKind.Custom,
            DisplayName = displayName.Trim(),
            NormalizedKey = displayName.Trim().ToLowerInvariant()
        };

        db.Tags.Add(tag);
        await db.SaveChangesAsync(cancellationToken);
        return tag.Id;
    }

    public async Task RenameTagAsync(Guid tagId, string newDisplayName, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tag = await db.Tags.SingleOrDefaultAsync(x => x.Id == tagId, cancellationToken)
            ?? throw new InvalidOperationException("找不到标签。");

        if (tag.Kind != TagKind.Custom)
            throw new InvalidOperationException("保留标签请通过设置页修改展示名。");

        var trimmed = newDisplayName.Trim();
        var conflict = await db.Tags.AnyAsync(x => x.Id != tagId && x.DisplayName == trimmed, cancellationToken);
        if (conflict)
            throw new InvalidOperationException("已存在同名标签。");

        tag.DisplayName = trimmed;
        tag.NormalizedKey = trimmed.ToLowerInvariant();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> DeleteTagAsync(Guid tagId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tag = await db.Tags.SingleOrDefaultAsync(x => x.Id == tagId, cancellationToken)
            ?? throw new InvalidOperationException("找不到标签。");

        if (tag.Kind != TagKind.Custom)
            throw new InvalidOperationException("保留标签不可删除。");

        var inboxId = await tagRegistry.GetFallbackInboxTagIdAsync(cancellationToken);

        var todoIdsWithTag = await db.TodoTags
            .Where(tt => tt.TagId == tagId)
            .Select(tt => tt.TodoId)
            .Distinct()
            .ToListAsync(cancellationToken);

        foreach (var todoId in todoIdsWithTag)
        {
            var cnt = await db.TodoTags.CountAsync(x => x.TodoId == todoId, cancellationToken);
            if (cnt == 1)
                db.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = inboxId });
        }

        var deletedSmartLists = new List<Guid>();
        var smartListIdsWithTag = await db.SmartListTags
            .Where(x => x.TagId == tagId)
            .Select(x => x.SmartListId)
            .Distinct()
            .ToListAsync(cancellationToken);

        foreach (var smartListId in smartListIdsWithTag)
        {
            var tagCount = await db.SmartListTags.CountAsync(x => x.SmartListId == smartListId, cancellationToken);
            if (tagCount != 1)
                continue;

            var list = await db.SmartLists.SingleAsync(x => x.Id == smartListId, cancellationToken);
            db.SmartLists.Remove(list);
            deletedSmartLists.Add(smartListId);
        }

        db.Tags.Remove(tag);
        await db.SaveChangesAsync(cancellationToken);
        return deletedSmartLists;
    }

    public async Task AddTagToTodoAsync(Guid todoId, Guid tagId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var exists = await db.TodoTags.AnyAsync(x => x.TodoId == todoId && x.TagId == tagId, cancellationToken);
        if (exists)
            return;

        db.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = tagId });
        var todo = await db.Todos.SingleAsync(x => x.Id == todoId, cancellationToken);
        todo.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveTagFromTodoAsync(Guid todoId, Guid tagId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var link = await db.TodoTags.SingleOrDefaultAsync(x => x.TodoId == todoId && x.TagId == tagId, cancellationToken);
        if (link is null)
            return;

        db.TodoTags.Remove(link);

        var remaining = await db.TodoTags.CountAsync(x => x.TodoId == todoId, cancellationToken);
        if (remaining == 0)
        {
            var inboxId = await tagRegistry.GetFallbackInboxTagIdAsync(cancellationToken);
            db.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = inboxId });
        }

        var todo = await db.Todos.SingleAsync(x => x.Id == todoId, cancellationToken);
        todo.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid> CreateSmartListAsync(
        string name,
        SmartListCombineMode mode,
        IReadOnlyList<Guid> tagIds,
        CancellationToken cancellationToken = default)
    {
        if (tagIds.Count == 0)
            throw new InvalidOperationException("智能列表至少需要一个标签。");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var list = new SmartList { Id = Guid.NewGuid(), Name = name, CombineMode = mode };
        db.SmartLists.Add(list);

        foreach (var tagId in tagIds.Distinct())
            db.SmartListTags.Add(new SmartListTag { SmartListId = list.Id, TagId = tagId });

        await db.SaveChangesAsync(cancellationToken);
        return list.Id;
    }

    public async Task UpdateSmartListAsync(
        Guid id,
        string name,
        SmartListCombineMode mode,
        IReadOnlyList<Guid> tagIds,
        CancellationToken cancellationToken = default)
    {
        if (tagIds.Count == 0)
            throw new InvalidOperationException("智能列表至少需要一个标签。");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var list = await db.SmartLists.Include(x => x.Tags).SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("找不到智能列表。");

        list.Name = name;
        list.CombineMode = mode;

        db.SmartListTags.RemoveRange(list.Tags);
        foreach (var tagId in tagIds.Distinct())
            db.SmartListTags.Add(new SmartListTag { SmartListId = list.Id, TagId = tagId });

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteSmartListAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var list = await db.SmartLists.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (list is null)
            return;

        db.SmartLists.Remove(list);
        await db.SaveChangesAsync(cancellationToken);
    }
}
