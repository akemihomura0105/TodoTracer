namespace TodoTracer.Core.Abstractions;

public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    DateOnly LocalToday { get; }
    TimeZoneInfo LocalTimeZone { get; }
}
