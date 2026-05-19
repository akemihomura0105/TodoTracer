using Microsoft.EntityFrameworkCore;
using TodoTracer.Core;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class TagRegistry(IDbContextFactory<TodoTracerDbContext> dbFactory) : ITagRegistry
{
    public async Task EnsureReservedTagsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var any = await db.Tags.AnyAsync(cancellationToken);
        if (!any)
        {
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Today, DisplayName = "今日" });
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.FallbackInbox, DisplayName = "未完成" });
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var hasToday = await db.Tags.AnyAsync(t => t.Kind == TagKind.Today, cancellationToken);
        var hasInbox = await db.Tags.AnyAsync(t => t.Kind == TagKind.FallbackInbox, cancellationToken);
        var hasResident = await db.Tags.AnyAsync(t => t.Kind == TagKind.Resident, cancellationToken);
        if (!hasToday)
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Today, DisplayName = "今日" });

        if (!hasInbox)
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.FallbackInbox, DisplayName = "未完成" });

        if (!hasResident)
            db.Tags.Add(new Tag { Id = Guid.NewGuid(), Kind = TagKind.Resident, DisplayName = "常驻" });

        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid> GetTodayTagIdAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tags.AsNoTracking().Where(t => t.Kind == TagKind.Today).Select(t => t.Id).SingleAsync(cancellationToken);
    }

    public async Task<Guid> GetFallbackInboxTagIdAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tags.AsNoTracking().Where(t => t.Kind == TagKind.FallbackInbox).Select(t => t.Id).SingleAsync(cancellationToken);
    }

    public async Task<Guid> GetResidentTagIdAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tags.AsNoTracking().Where(t => t.Kind == TagKind.Resident).Select(t => t.Id).SingleAsync(cancellationToken);
    }

    public async Task ValidateCustomTagNameAsync(string displayName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("标签名称不能为空。", nameof(displayName));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var exists = await db.Tags.AsNoTracking().AnyAsync(t => t.DisplayName == displayName, cancellationToken);
        if (exists)
            throw new InvalidOperationException("已存在同名标签。");
    }
}
