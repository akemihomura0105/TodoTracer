using TodoTracer.Core.Dtos;
using TodoTracer.Core.Statistics;

namespace TodoTracer.Tests;

public sealed class StatisticsPieAggregationTests
{
    private static StatisticsRowDto R(Guid id, string title, double seconds) =>
        new(id, title, TimeSpan.FromSeconds(seconds));

    [Fact]
    public void Empty_rows_yields_empty_slices()
    {
        var s = StatisticsPieAggregation.BuildSlices(Array.Empty<StatisticsRowDto>());
        Assert.Empty(s);
    }

    [Fact]
    public void All_zero_duration_yields_empty_slices()
    {
        var rows = new[]
        {
            R(Guid.NewGuid(), "a", 0),
            R(Guid.NewGuid(), "b", 0),
        };
        var s = StatisticsPieAggregation.BuildSlices(rows);
        Assert.Empty(s);
    }

    [Fact]
    public void Single_positive_row_is_full_share()
    {
        var id = Guid.NewGuid();
        var s = StatisticsPieAggregation.BuildSlices([R(id, "solo", 120)]);
        Assert.Single(s);
        Assert.Equal(id, s[0].TodoId);
        Assert.Equal(1.0, s[0].ShareOfTotal, precision: 10);
    }

    [Fact]
    public void Two_rows_splits_by_duration()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var s = StatisticsPieAggregation.BuildSlices([R(a, "a", 60), R(b, "b", 180)]);
        Assert.Equal(2, s.Count);
        Assert.Equal(0.75, s[0].ShareOfTotal, precision: 10);
        Assert.Equal(0.25, s[1].ShareOfTotal, precision: 10);
        Assert.Equal(b, s[0].TodoId);
        Assert.Equal(a, s[1].TodoId);
    }

    [Fact]
    public void Top_n_merges_rest_into_other()
    {
        var rows = Enumerable.Range(0, 12)
            .Select(i => R(Guid.NewGuid(), $"t{i}", seconds: i + 1))
            .ToList();

        var s = StatisticsPieAggregation.BuildSlices(rows, maxSlices: 10);
        Assert.Equal(10, s.Count);
        Assert.Contains(s, x => x.TodoId == StatisticsPieAggregation.OtherTodoId);
        var other = s.First(x => x.TodoId == StatisticsPieAggregation.OtherTodoId);
        Assert.Equal(StatisticsPieAggregation.OtherTitle, other.Title);

        var sumShare = s.Sum(x => x.ShareOfTotal);
        Assert.Equal(1.0, sumShare, precision: 10);
    }

    [Fact]
    public void Max_slices_below_one_falls_back_to_empty()
    {
        var id = Guid.NewGuid();
        var s = StatisticsPieAggregation.BuildSlices([R(id, "x", 1)], maxSlices: 0);
        Assert.Empty(s);
    }
}
