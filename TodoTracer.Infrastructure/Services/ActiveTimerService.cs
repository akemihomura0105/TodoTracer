using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

/// <summary>
/// 计时切换候选为全部「未完成、未归档」待办，按最近计时段（无段则用创建时间）降序排序；
/// 若该有效时间落在当前每日刷新周期起点之前，则带「今日」标签的项在同时间戳下优先于未带「今日」的项。
/// 正在计时的待办固定排在列表首位，便于 Ctrl+Tab 切换到「下一个」（含新创建的）待办。
/// 热键 <see cref="NextCandidateAsync"/> / <see cref="PreviousCandidateAsync"/> 在此全量列表内循环。
/// </summary>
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
                SetSnapshot(false, null, null, null, TimerStateUpdateKind.SyncedFromOpenSegment);
            return;
        }

        if (Snapshot is { IsRunning: true, ActiveTodoId: var activeId, SegmentStartedAtUtc: var started }
            && activeId == open.TodoId && started == open.StartedAtUtc)
            return;

        SetSnapshot(true, open.TodoId, open.Todo.Title, open.StartedAtUtc, TimerStateUpdateKind.SyncedFromOpenSegment);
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
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var cfg = await settings.GetAsync(cancellationToken);
        var todayId = await tags.GetTodayTagIdAsync(cancellationToken);
        var cycleStartUtc = TodayCycleBoundary.GetCurrentCycleStartUtc(cfg, clock);

        var lastSegmentRows = await db.TimeSegments.AsNoTracking()
            .GroupBy(s => s.TodoId)
            .Select(g => new
            {
                TodoId = g.Key,
                LastTimingUtc = g.Max(s => s.EndedAtUtc ?? s.LastHeartbeatUtc ?? s.StartedAtUtc),
            })
            .ToListAsync(cancellationToken);

        var lastByTodoId = lastSegmentRows.ToDictionary(x => x.TodoId, x => x.LastTimingUtc);

        var baseRows = await db.Todos.AsNoTracking()
            .Where(t => !t.IsArchived && !t.IsCompleted)
            .Select(t => new
            {
                t.Id,
                t.CreatedAtUtc,
                t.SortOrder,
                t.Title,
                HasTodayTag = t.TodoTags.Any(tt => tt.TagId == todayId),
            })
            .ToListAsync(cancellationToken);

        var orderedIds = baseRows
            .Select(t =>
            {
                var lastTimed = lastByTodoId.TryGetValue(t.Id, out var u) ? u : (DateTime?)null;
                var effectiveUtc = lastTimed ?? t.CreatedAtUtc;
                var isStale = effectiveUtc < cycleStartUtc;
                return (t.Id, EffectiveUtc: effectiveUtc, IsStale: isStale, t.HasTodayTag, t.SortOrder, t.Title);
            })
            .OrderByDescending(x => x.EffectiveUtc)
            .ThenByDescending(x => x.IsStale && x.HasTodayTag)
            .ThenBy(x => x.SortOrder)
            .ThenBy(x => x.Title)
            .ThenBy(x => x.Id)
            .Select(x => x.Id)
            .ToList();

        if (Snapshot.IsRunning && Snapshot.ActiveTodoId is { } activeId)
        {
            orderedIds.Remove(activeId);
            orderedIds.Insert(0, activeId);
        }

        if (_candidates.SequenceEqual(orderedIds))
            return;

        _candidates = orderedIds;
        _index = Math.Clamp(_index, 0, Math.Max(0, _candidates.Count - 1));
    }

    private void SetSnapshot(
        bool running,
        Guid? todoId,
        string? title,
        DateTime? startedUtc,
        TimerStateUpdateKind updateKind = TimerStateUpdateKind.Normal)
    {
        var previous = Snapshot;
        Snapshot = new TimerStateDto(running, todoId, title, startedUtc);
        StateChanged?.Invoke(this, new TimerStateChangedEventArgs(Snapshot, previous, updateKind));
    }
}
