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
    /// 启动质检：未完且未归档、且未标记「常驻」的待办若缺少收件箱兜底标签则补上。
    /// </summary>
    internal static async Task RepairIncompleteTodosMissingInboxAsync(
        IDbContextFactory<TodoTracerDbContext> factory,
        ITagRegistry tagRegistry,
        CancellationToken cancellationToken = default)
    {
        var inboxId = await tagRegistry.GetFallbackInboxTagIdAsync(cancellationToken);
        var residentId = await tagRegistry.GetResidentTagIdAsync(cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var todoIds = await db.Todos
            .Where(t => !t.IsCompleted && !t.IsArchived)
            .Where(t => !t.TodoTags.Any(tt => tt.TagId == inboxId))
            .Where(t => !t.TodoTags.Any(tt => tt.TagId == residentId))
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        if (todoIds.Count == 0)
            return;

        foreach (var todoId in todoIds)
            db.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = inboxId });

        await db.SaveChangesAsync(cancellationToken);
    }
}
