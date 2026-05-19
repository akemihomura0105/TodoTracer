using System.Text.Json;
using System.Text.Json.Serialization;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using TodoTracer.Infrastructure.Data;

namespace TodoTracer.Infrastructure.Services;

/// <summary>
/// 全部设置持久化到 SQLite 数据文件同目录下的 <c>settings.json</c>（与数据库无关）。
/// </summary>
public sealed class AppSettingsService(string? databaseFilePath = null) : IAppSettingsService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _settingsPath = AppPersistencePaths.SettingsPathForDatabaseFile(databaseFilePath);
    private readonly SemaphoreSlim _io = new(1, 1);

    public async ValueTask<AppSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            try
            {
                await using var fs = new FileStream(
                    _settingsPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    bufferSize: 4096,
                    useAsync: true);
                return await JsonSerializer.DeserializeAsync(fs, typeof(AppSettings), Json, cancellationToken).ConfigureAwait(false)
                       as AppSettings ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }
        finally
        {
            _io.Release();
        }
    }

    public async ValueTask SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);

            var tmp = _settingsPath + ".tmp";
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fs, settings, typeof(AppSettings), Json, cancellationToken).ConfigureAwait(false);
            }

            File.Move(tmp, _settingsPath, overwrite: true);
        }
        finally
        {
            _io.Release();
        }
    }
}
