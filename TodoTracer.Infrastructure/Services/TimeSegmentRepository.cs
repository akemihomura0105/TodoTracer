using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class TimeSegmentRepository(IDbContextFactory<TodoTracerDbContext> dbFactory) : ITimeSegmentRepository
{
    public async Task AddAsync(TimeSegment segment, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.TimeSegments.Add(segment);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(TimeSegment segment, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.TimeSegments.Update(segment);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(TimeSegment segment, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.TimeSegments.Remove(segment);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<TimeSegment?> GetOpenSegmentAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.TimeSegments.Include(x => x.Todo)
            .SingleOrDefaultAsync(x => x.EndedAtUtc == null, cancellationToken);
    }

    public async Task<IReadOnlyList<TimeSegment>> GetOpenSegmentsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.TimeSegments.Include(x => x.Todo).Where(x => x.EndedAtUtc == null).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TimeSegment>> GetSegmentsForTodoAsync(Guid todoId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.TimeSegments.AsNoTracking()
            .Where(x => x.TodoId == todoId)
            .OrderBy(x => x.StartedAtUtc)
            .ToListAsync(cancellationToken);
    }
}
