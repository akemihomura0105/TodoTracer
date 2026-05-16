using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace TodoTracer.Infrastructure.Data;

public sealed class TodoTracerDbContextFactory : IDesignTimeDbContextFactory<TodoTracerDbContext>
{
    public TodoTracerDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection();
        var path = DatabasePaths.DefaultDatabaseFilePath();
        services.AddDbContextFactory<TodoTracerDbContext>(o => o.UseSqlite($"Data Source={path}"));
        var sp = services.BuildServiceProvider();
        return sp.GetRequiredService<IDbContextFactory<TodoTracerDbContext>>().CreateDbContext();
    }
}
