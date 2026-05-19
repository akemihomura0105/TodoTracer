using System.IO;

namespace TodoTracer.Infrastructure.Data;

internal static class AppPersistencePaths
{
    internal const string SettingsFileName = "settings.json";

    /// <summary>数据目录应与 SQLite 数据文件同级（settings.json 放在该目录）。</summary>
    internal static string DataDirectoryAdjacentToDatabaseFile(string? databaseFilePath)
    {
        var file = string.IsNullOrWhiteSpace(databaseFilePath)
            ? DatabasePaths.DefaultDatabaseFilePath()
            : databaseFilePath.Trim();
        file = Path.GetFullPath(file);
        return Path.GetDirectoryName(file)!
            ?? throw new InvalidOperationException("无法推导数据目录：" + databaseFilePath);
    }

    internal static string SettingsPathForDatabaseFile(string? databaseFilePath)
        => Path.Combine(DataDirectoryAdjacentToDatabaseFile(databaseFilePath), SettingsFileName);
}
