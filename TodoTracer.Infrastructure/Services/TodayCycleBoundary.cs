using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Settings;

namespace TodoTracer.Infrastructure.Services;

/// <summary>
/// 与 <see cref="TodayRefreshScheduler"/> 一致：以本地 <see cref="IClock.LocalToday"/> 与
/// <see cref="AppSettings.TodayRefreshTime"/> 划定当前「今日」周期起点；本地时刻未达到当日刷新点则仍属上一周期。
/// </summary>
internal static class TodayCycleBoundary
{
    public static DateTime GetCurrentCycleStartUtc(AppSettings cfg, IClock clock)
    {
        var refresh = cfg.TodayRefreshTime;
        var localNow = clock.LocalNow;
        var today = clock.LocalToday;

        var cycleLocalDate = localNow.TimeOfDay >= refresh.ToTimeSpan()
            ? today
            : today.AddDays(-1);

        var localStart = cycleLocalDate.ToDateTime(refresh, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localStart, clock.LocalTimeZone);
    }
}
