using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class ActiveTimerService(
    IDbContextFactory<TodoTracerDbContext> dbFactory,
    ITimeSegmentRepository segments,
    IClock clock,
    IAppSettingsService settings,
    ITagRegistry tags) : IActiveTimerService
{
    private IReadOnlyList<Guid> _candidates = Array.Empty<Guid>();
    private int _index;

    public event EventHandler<TimerStateChangedEventArgs>? StateChanged;

    public TimerStateDto Snapshot { get; private set; } = new(false, null, null, null);

    public async Task StartForTodoAsync(Guid todoId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var todo = await db.Todos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == todoId, cancellationToken)
            ?? throw new InvalidOperationException("找不到待办。");

        var cfg = await settings.GetAsync(cancellationToken);
        if (todo.IsCompleted && !cfg.AllowTimerOnCompletedTodos)
            throw new InvalidOperationException("已完成的待办默认不可开始计时。");

        var open = await segments.GetOpenSegmentAsync(cancellationToken);
        var now = clock.UtcNow;
        if (open is not null)
        {
            open.EndedAtUtc = now;
            open.LastHeartbeatUtc = now;
            await segments.UpdateAsync(open, cancellationToken);
        }

        var seg = new TimeSegment
        {
            Id = Guid.NewGuid(),
            TodoId = todoId,
            StartedAtUtc = now,
            LastHeartbeatUtc = now
        };

        await segments.AddAsync(seg, cancellationToken);

        await AlignCandidateIndexAsync(todoId, cancellationToken);
        SetSnapshot(true, todoId, todo.Title, now);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var open = await segments.GetOpenSegmentAsync(cancellationToken);
        if (open is null)
        {
            SetSnapshot(false, null, null, null);
            return;
        }

        var now = clock.UtcNow;
        open.EndedAtUtc = now;
        open.LastHeartbeatUtc = now;
        await segments.UpdateAsync(open, cancellationToken);

        SetSnapshot(false, null, null, null);
    }

    public async Task ToggleAsync(CancellationToken cancellationToken = default)
    {
        var open = await segments.GetOpenSegmentAsync(cancellationToken);
        if (open is not null)
        {
            await StopAsync(cancellationToken);
            return;
        }

        await RefreshCandidatesAsync(cancellationToken);
        if (_candidates.Count == 0)
            return;

        var next = _candidates[Math.Clamp(_index, 0, _candidates.Count - 1)];
        await StartForTodoAsync(next, cancellationToken);
    }

    public async Task SwitchToTodoAsync(Guid todoId, CancellationToken cancellationToken = default)
    {
        var cfg = await settings.GetAsync(cancellationToken);

        var open = await segments.GetOpenSegmentAsync(cancellationToken);
        var now = clock.UtcNow;
        if (open is not null)
        {
            open.EndedAtUtc = now;
            open.LastHeartbeatUtc = now;
            await segments.UpdateAsync(open, cancellationToken);
        }

        if (!cfg.AutoStartTimerOnSwitch)
        {
            SetSnapshot(false, null, null, null);
            await AlignCandidateIndexAsync(todoId, cancellationToken);
            return;
        }

        await StartForTodoAsync(todoId, cancellationToken);
    }

    public async Task NextCandidateAsync(CancellationToken cancellationToken = default)
    {
        await RefreshCandidatesAsync(cancellationToken);
        if (_candidates.Count == 0)
            return;

        _index = (_index + 1) % _candidates.Count;
        var id = _candidates[_index];
        await SwitchToTodoAsync(id, cancellationToken);
    }

    public async Task PreviousCandidateAsync(CancellationToken cancellationToken = default)
    {
        await RefreshCandidatesAsync(cancellationToken);
        if (_candidates.Count == 0)
            return;

        _index = (_index - 1 + _candidates.Count) % _candidates.Count;
        var id = _candidates[_index];
        await SwitchToTodoAsync(id, cancellationToken);
    }

    public async Task<IReadOnlyList<TimerCandidateDto>> GetTimerCandidatesAsync(CancellationToken cancellationToken = default)
    {
        await RefreshCandidatesAsync(cancellationToken);
        if (_candidates.Count == 0)
            return Array.Empty<TimerCandidateDto>();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var ids = _candidates.ToList();
        var rows = await db.Todos.AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .Select(t => new TimerCandidateDto(t.Id, t.Title))
            .ToListAsync(cancellationToken);
        var byId = rows.ToDictionary(x => x.Id, x => x);
        var ordered = new List<TimerCandidateDto>(_candidates.Count);
        foreach (var id in _candidates)
        {
            if (byId.TryGetValue(id, out var dto))
                ordered.Add(dto);
        }

        return ordered;
    }

    public async Task SyncSnapshotFromOpenSegmentAsync(CancellationToken cancellationToken = default)
    {
        var open = await segments.GetOpenSegmentAsync(cancellationToken);
        if (open is null)
        {
            if (Snapshot.IsRunning || Snapshot.ActiveTodoId is not null)
                SetSnapshot(false, null, null, null);
            return;
        }

        if (Snapshot is { IsRunning: true, ActiveTodoId: var activeId, SegmentStartedAtUtc: var started }
            && activeId == open.TodoId && started == open.StartedAtUtc)
            return;

        SetSnapshot(true, open.TodoId, open.Todo.Title, open.StartedAtUtc);
        await AlignCandidateIndexAsync(open.TodoId, cancellationToken);
    }

    private async Task AlignCandidateIndexAsync(Guid todoId, CancellationToken cancellationToken)
    {
        await RefreshCandidatesAsync(cancellationToken);
        for (var i = 0; i < _candidates.Count; i++)
        {
            if (_candidates[i] != todoId)
                continue;

            _index = i;
            break;
        }
    }

    private async Task RefreshCandidatesAsync(CancellationToken cancellationToken)
    {
        var cfg = await settings.GetAsync(cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        List<Guid> list;
        switch (cfg.TimerCandidateMode)
        {
            case Core.TimerCandidateMode.TodayIncomplete:
            {
                var todayId = await tags.GetTodayTagIdAsync(cancellationToken);
                list = await db.Todos.AsNoTracking()
                    .Where(t => !t.IsArchived && !t.IsCompleted)
                    .Where(t => t.TodoTags.Any(tt => tt.TagId == todayId))
                    .OrderBy(t => t.SortOrder)
                    .ThenByDescending(t => t.UpdatedAtUtc)
                    .Select(t => t.Id)
                    .ToListAsync(cancellationToken);
                break;
            }
            case Core.TimerCandidateMode.RecentN:
            {
                var n = Math.Clamp(cfg.RecentN, 1, 100);
                var recent = await db.TimeSegments.AsNoTracking()
                    .OrderByDescending(x => x.StartedAtUtc)
                    .Take(500)
                    .Select(x => new { x.TodoId, x.StartedAtUtc, x.EndedAtUtc })
                    .ToListAsync(cancellationToken);

                list = recent
                    .Select(x => x.TodoId)
                    .Distinct()
                    .Take(n)
                    .ToList();
                break;
            }
            case Core.TimerCandidateMode.PinnedQueue:
            default:
            {
                list = await db.PinnedTimerTodos.AsNoTracking()
                    .OrderBy(x => x.Order)
                    .Select(x => x.TodoId)
                    .ToListAsync(cancellationToken);
                break;
            }
        }

        if (_candidates.SequenceEqual(list))
            return;

        _candidates = list;
        _index = Math.Clamp(_index, 0, Math.Max(0, _candidates.Count - 1));
    }

    private void SetSnapshot(bool running, Guid? todoId, string? title, DateTime? startedUtc)
    {
        Snapshot = new TimerStateDto(running, todoId, title, startedUtc);
        StateChanged?.Invoke(this, new TimerStateChangedEventArgs(Snapshot));
    }
}
