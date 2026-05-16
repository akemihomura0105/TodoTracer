using TodoTracer.Core.Dtos;

namespace TodoTracer.Core.Services;

public interface IStatisticsService
{
    Task<IReadOnlyList<StatisticsRowDto>> GetDayAsync(DateOnly localDate, bool descending, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StatisticsRowDto>> GetWeekAsync(DateOnly anyLocalDateInWeek, bool descending, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StatisticsRowDto>> GetMonthAsync(int year, int month, bool descending, CancellationToken cancellationToken = default);
}
