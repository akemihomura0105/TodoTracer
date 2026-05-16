using TodoTracer.Core.Abstractions;

namespace TodoTracer.Infrastructure.Time;

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => DateTime.Now;
    public DateOnly LocalToday => DateOnly.FromDateTime(DateTime.Now);
    public TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
}
