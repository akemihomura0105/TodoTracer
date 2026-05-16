using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class StatisticsService(IDbContextFactory<TodoTracerDbContext> dbFactory, IClock clock) : IStatisticsService
{
    public Task<IReadOnlyList<StatisticsRowDto>> GetDayAsync(DateOnly localDate, bool descending, CancellationToken cancellationToken = default) =>
        AggregateAsync(localDate, localDate, descending, cancellationToken);

    public Task<IReadOnlyList<StatisticsRowDto>> GetWeekAsync(DateOnly anyLocalDateInWeek, bool descending, CancellationToken cancellationToken = default)
    {
        var start = MondayOfWeek(anyLocalDateInWeek);
        var end = start.AddDays(6);
        return AggregateAsync(start, end, descending, cancellationToken);
    }

    public Task<IReadOnlyList<StatisticsRowDto>> GetMonthAsync(int year, int month, bool descending, CancellationToken cancellationToken = default)
    {
        var start = new DateOnly(year, month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        return AggregateAsync(start, end, descending, cancellationToken);
    }

    private async Task<IReadOnlyList<StatisticsRowDto>> AggregateAsync(
        DateOnly fromInclusive,
        DateOnly toInclusive,
        bool descending,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tz = clock.LocalTimeZone;
        var nowUtc = clock.UtcNow;

        // 仅拉取「按段开始时间」可能落入本地 [fromInclusive, toInclusive] 的片段，避免全表 ToList 导致内存爆掉/统计页崩溃。
        // 使用本地日界对应的 UTC 区间并加少量缓冲，覆盖夏令时与边界时刻。
        var localStart = DateTime.SpecifyKind(fromInclusive.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        var localEndExclusive = DateTime.SpecifyKind(toInclusive.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, tz).Subtract(TimeSpan.FromDays(3));
        var utcEndExclusive = TimeZoneInfo.ConvertTimeToUtc(localEndExclusive, tz).Add(TimeSpan.FromDays(3));

        var segments = await db.TimeSegments.AsNoTracking()
            .Include(x => x.Todo)
            .Where(s => s.StartedAtUtc >= utcStart && s.StartedAtUtc < utcEndExclusive)
            .ToListAsync(cancellationToken);

        var totals = new Dictionary<Guid, (string Title, TimeSpan Total)>();

        foreach (var segment in segments)
        {
            var ended = segment.EndedAtUtc ?? nowUtc;
            var duration = ended - segment.StartedAtUtc;
            if (duration < TimeSpan.Zero)
                continue;

            var bucket = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(segment.StartedAtUtc, tz).Date);
            if (bucket < fromInclusive || bucket > toInclusive)
                continue;

            if (!totals.TryGetValue(segment.TodoId, out var row))
            {
                var title = segment.Todo?.Title ?? "";
                row = (title, TimeSpan.Zero);
            }

            row.Total += duration;
            totals[segment.TodoId] = row;
        }

        var ordered = totals.Select(kv => new StatisticsRowDto(kv.Key, kv.Value.Title, kv.Value.Total));
        ordered = descending
            ? ordered.OrderByDescending(x => x.TotalDuration)
            : ordered.OrderBy(x => x.TotalDuration);

        return ordered.ToList();
    }

    internal static DateOnly MondayOfWeek(DateOnly day)
    {
        var dt = day.ToDateTime(TimeOnly.MinValue);
        var delta = ((int)dt.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return DateOnly.FromDateTime(dt.AddDays(-delta));
    }
}
