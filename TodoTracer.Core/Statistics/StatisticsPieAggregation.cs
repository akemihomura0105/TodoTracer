using TodoTracer.Core.Dtos;

namespace TodoTracer.Core.Statistics;

/// <summary>
/// 将统计行转为饼图切片（按时长降序；可选 Top-N +「其它」）。
/// </summary>
public static class StatisticsPieAggregation
{
    /// <summary>「其它」聚合项的假 TodoId（不参与数据库）。</summary>
    public static readonly Guid OtherTodoId = Guid.Parse("00000000-0000-4000-8000-000000000001");

    public const string OtherTitle = "其它";

    /// <summary>默认最多显示的扇区数（含「其它」）。</summary>
    public const int DefaultMaxSlices = 10;

    public readonly record struct PieSlice(Guid TodoId, string Title, TimeSpan Duration, double ShareOfTotal);

    /// <summary>
    /// <paramref name="maxSlices"/> 为最多扇区数（含「其它」）。超过时保留时长最长的 <c>maxSlices - 1</c> 条，其余并入「其它」。
    /// </summary>
    public static IReadOnlyList<PieSlice> BuildSlices(IReadOnlyList<StatisticsRowDto> rows, int maxSlices = DefaultMaxSlices)
    {
        if (rows.Count == 0 || maxSlices < 1)
            return Array.Empty<PieSlice>();

        var positive = rows
            .Where(r => r.TotalDuration > TimeSpan.Zero)
            .OrderByDescending(r => r.TotalDuration)
            .ToList();

        if (positive.Count == 0)
            return Array.Empty<PieSlice>();

        var totalTicks = positive.Sum(r => r.TotalDuration.Ticks);
        if (totalTicks <= 0)
            return Array.Empty<PieSlice>();

        var total = TimeSpan.FromTicks(totalTicks);

        List<(Guid Id, string Title, TimeSpan Duration)> bucket;
        if (positive.Count <= maxSlices)
        {
            bucket = positive.Select(r => (r.TodoId, r.Title, r.TotalDuration)).ToList();
        }
        else
        {
            var head = positive.Take(maxSlices - 1).Select(r => (r.TodoId, r.Title, r.TotalDuration)).ToList();
            var tailDuration = TimeSpan.FromTicks(positive.Skip(maxSlices - 1).Sum(r => r.TotalDuration.Ticks));
            head.Add((OtherTodoId, OtherTitle, tailDuration));
            bucket = head;
        }

        var list = new List<PieSlice>(bucket.Count);
        foreach (var item in bucket)
        {
            var share = item.Duration.Ticks / (double)totalTicks;
            list.Add(new PieSlice(item.Id, item.Title, item.Duration, share));
        }

        return list;
    }
}
