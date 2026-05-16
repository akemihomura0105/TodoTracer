using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TodoTracer.Core.Services;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure;

public static class DatabaseStartup
{
    public static async Task MigrateAndSeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var factory = services.GetRequiredService<IDbContextFactory<TodoTracerDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);

        var tags = services.GetRequiredService<ITagRegistry>();
        await tags.EnsureReservedTagsAsync(cancellationToken);
    }
}
