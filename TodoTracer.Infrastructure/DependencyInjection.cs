using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;
using TodoTracer.Infrastructure.Services;
using TodoTracer.Infrastructure.Time;
using TodoTracer.Infrastructure.Windows;

namespace TodoTracer.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddTodoTracerInfrastructure(this IServiceCollection services, string? databasePath = null)
    {
        var path = string.IsNullOrWhiteSpace(databasePath) ? DatabasePaths.DefaultDatabaseFilePath() : databasePath!;
        services.AddDbContextFactory<TodoTracerDbContext>(o => o.UseSqlite($"Data Source={path}"));

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IAppSettingsService>(_ => new AppSettingsService(path));
        services.AddSingleton<ITagRegistry, TagRegistry>();
        services.AddSingleton<ITodoCommandService, TodoCommandService>();
        services.AddSingleton<ITodoQueryService, TodoQueryService>();
        services.AddSingleton<ITimeSegmentRepository, TimeSegmentRepository>();
        services.AddSingleton<IStatisticsService, StatisticsService>();
        services.AddSingleton<IActiveTimerService, ActiveTimerService>();
        services.AddSingleton<ITodayRefreshScheduler, TodayRefreshScheduler>();
        services.AddSingleton<IGlobalHotkeyManager, GlobalHotkeyManager>();
        services.AddSingleton<IWindowActivationService, WindowActivationService>();

        return services;
    }
}
