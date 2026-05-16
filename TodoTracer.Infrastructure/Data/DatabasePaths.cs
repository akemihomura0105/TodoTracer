using System.IO;
using TodoTracer.Core.Models;

namespace TodoTracer.Infrastructure.Data;

public static class DatabasePaths
{
    public static string DefaultDatabaseFilePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(root, "TodoTracer");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "data.db");
    }
}
