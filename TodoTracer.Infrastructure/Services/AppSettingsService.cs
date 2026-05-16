using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

public sealed class AppSettingsService(IDbContextFactory<TodoTracerDbContext> dbFactory) : IAppSettingsService
{
    private const string Key = "app_settings";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async ValueTask<AppSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.Settings.AsNoTracking().SingleOrDefaultAsync(x => x.Key == Key, cancellationToken);
        if (row is null)
            return new AppSettings();

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(row.Value, Json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public async ValueTask SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var json = JsonSerializer.Serialize(settings, Json);
        var row = await db.Settings.SingleOrDefaultAsync(x => x.Key == Key, cancellationToken);
        if (row is null)
        {
            db.Settings.Add(new SettingsEntry { Key = Key, Value = json });
        }
        else
        {
            row.Value = json;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
