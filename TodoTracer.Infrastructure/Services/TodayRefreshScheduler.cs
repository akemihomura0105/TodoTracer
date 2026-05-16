using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class TodayRefreshScheduler(
    IDbContextFactory<TodoTracerDbContext> dbFactory,
    IClock clock,
    IAppSettingsService settings,
    ITagRegistry tags) : ITodayRefreshScheduler, IDisposable
{
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(30));
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public event EventHandler? Refreshed;

    public void Start()
    {
        _loop ??= Task.Run(RunAsync);
    }

    public void Stop()
    {
        _cts.Cancel();
    }

    public async Task RunIfDueAsync(CancellationToken cancellationToken = default)
    {
        var cfg = await settings.GetAsync(cancellationToken);
        if (!cfg.TodayRefreshEnabled)
            return;

        var today = clock.LocalToday;
        var now = DateTime.Now;
        var targetToday = cfg.TodayRefreshTime;

        DateOnly? last = null;
        if (!string.IsNullOrWhiteSpace(cfg.LastTodayRefreshLocalDate) &&
            DateOnly.TryParse(cfg.LastTodayRefreshLocalDate, out var parsed))
        {
            last = parsed;
        }

        var crossed = now.TimeOfDay >= targetToday.ToTimeSpan();
        var shouldRun = crossed && (last is null || last.Value < today);

        if (!shouldRun)
            return;

        var todayTagId = await tags.GetTodayTagIdAsync(cancellationToken);
        var inboxTagId = await tags.GetFallbackInboxTagIdAsync(cancellationToken);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var affectedTodoIds = await db.TodoTags
            .Where(tt => tt.TagId == todayTagId)
            .Select(tt => tt.TodoId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var links = await db.TodoTags.Where(tt => tt.TagId == todayTagId).ToListAsync(cancellationToken);
        db.TodoTags.RemoveRange(links);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var todoId in affectedTodoIds)
        {
            var remaining = await db.TodoTags.CountAsync(tt => tt.TodoId == todoId, cancellationToken);
            if (remaining == 0)
                db.TodoTags.Add(new TodoTag { TodoId = todoId, TagId = inboxTagId });
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        cfg.LastTodayRefreshLocalDate = today.ToString("yyyy-MM-dd");
        await settings.SaveAsync(cfg, cancellationToken);

        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunAsync()
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(_cts.Token))
            {
                try
                {
                    await RunIfDueAsync(_cts.Token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // first version: swallow; future: structured logging
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ignored
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _timer.Dispose();
        _cts.Dispose();
    }
}
