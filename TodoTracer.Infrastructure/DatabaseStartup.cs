using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure;

public static class DatabaseStartup
{
    public static async Task MigrateAndSeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var factory = services.GetRequiredService<IDbContextFactory<TodoTracerDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);

        var tags = services.GetRequiredService<ITagRegistry>();
        await tags.EnsureReservedTagsAsync(cancellationToken);
        await RepairIncompleteTodosMissingInboxAsync(factory, tags, cancellationToken);
    }

    /// <summary>
    /// 一次性质检：历史数据中未完成且未归档、但未关联「未完成」收件箱标签的待办补上该标签。
    /// </summary>
    internal static async Task RepairIncompleteTodosMissingInboxAsync(
        IDbContextFactory<TodoTracerDbContext> factory,
        ITagRegistry tagRegistry,
        CancellationToken cancellationToken = default)
    {
        var inboxId = await tagRegistry.GetFallbackInboxTagIdAsync(cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var todoIds = await db.Todos
            .Where(t => !t.IsCompleted && !t.IsArchived)
            .Where(t => !t.TodoTags.Any(tt => tt.TagId == inboxId))
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        if (todoIds.Count == 0)
            return;

        foreach (var todoId in todoIds)
            db.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = inboxId });

        await db.SaveChangesAsync(cancellationToken);
    }
}
