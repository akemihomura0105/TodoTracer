using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure;

namespace TodoTracer.App.Hosting;

public sealed class AppHost
{
    private AppHost(IServiceProvider services)
    {
        Services = services;
    }

    public IServiceProvider Services { get; }

    public static AppHost Build()
    {
        var services = new ServiceCollection();
        _ = services.AddTodoTracerInfrastructure();
        var provider = services.BuildServiceProvider();
        return new AppHost(provider);
    }

    public async Task InitializeAsync()
    {
        await DatabaseStartup.MigrateAndSeedAsync(Services);
        Services.GetRequiredService<ITodayRefreshScheduler>().Start();
    }

    public T GetRequiredService<T>() where T : notnull => Services.GetRequiredService<T>();
}
