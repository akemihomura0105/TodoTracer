using ImageMagick;

/* 可选： dotnet run -- <AppIconSource.png> <TodoTracer.App/Assets目录> */

var repoRootDefault = FindTodoTracerRepoRoot(AppContext.BaseDirectory);
var assetsDir = args.Length >= 2 && !string.IsNullOrWhiteSpace(args[1])
    ? Path.GetFullPath(args[1])
    : Path.Combine(repoRootDefault, "TodoTracer.App", "Assets");

var sourcePathArg = args.Length >= 1 && !string.IsNullOrWhiteSpace(args[0])
    ? Path.GetFullPath(args[0])
    : null;

var srcFile = File.Exists(sourcePathArg ?? "") ? sourcePathArg! : Path.Combine(assetsDir, "AppIconSource.png");
if (!File.Exists(srcFile))
{
    Console.Error.WriteLine($"找不到源 PNG（请放入 {Path.Combine(assetsDir, "AppIconSource.png") } 或通过参数传入路径）");
    return 2;
}

using var master = new MagickImage(srcFile);
Console.WriteLine($"源图 {master.Width}x{master.Height} → {assetsDir}");

using (var png = FitSquare(master, side: 300))
    png.Write(Path.Combine(assetsDir, "Square150x150Logo.scale-200.png"));
using (var png = FitSquare(master, side: 88))
    png.Write(Path.Combine(assetsDir, "Square44x44Logo.scale-200.png"));
using (var png = FitSquare(master, side: 24))
    png.Write(Path.Combine(assetsDir, "Square44x44Logo.targetsize-24_altform-unplated.png"));
using (var png = FitSquare(master, side: 50))
    png.Write(Path.Combine(assetsDir, "StoreLogo.png"));
using (var png = FitSquare(master, side: 48))
    png.Write(Path.Combine(assetsDir, "LockScreenLogo.scale-200.png"));
using (var png = RectCover(master, 620, 300))
    png.Write(Path.Combine(assetsDir, "Wide310x150Logo.scale-200.png"));
using (var png = RectCover(master, 1240, 600))
    png.Write(Path.Combine(assetsDir, "SplashScreen.scale-200.png"));

WriteIco(master, Path.Combine(assetsDir, "AppIcon.ico"));
Console.WriteLine("完成：Windows 资源图与 AppIcon.ico 已从源图导出。");
return 0;

static MagickImage FitSquare(MagickImage src, uint side)
{
    var img = (MagickImage)src.Clone();

    img.Alpha(AlphaOption.Set);
    img.BackgroundColor = MagickColors.Transparent;
    img.Resize(new MagickGeometry(side, side));
    img.Extent(side, side, Gravity.Center);
    img.Format = MagickFormat.Png32;
    return img;
}

static MagickImage RectCover(MagickImage src, uint w, uint h)
{
    var img = (MagickImage)src.Clone();
    img.Alpha(AlphaOption.Set);

    var scale = Math.Max(w / (double)img.Width, h / (double)img.Height);
    var nw = (uint)Math.Max(1, Math.Round(img.Width * scale));
    var nh = (uint)Math.Max(1, Math.Round(img.Height * scale));
    img.Resize(new MagickGeometry(nw, nh));
    img.Crop(w, h, Gravity.Center);
    img.ResetPage();
    img.Format = MagickFormat.Png32;
    return img;
}

static void WriteIco(MagickImage src, string icoPath)
{
    uint[] sides = [16u, 24u, 32u, 48u, 64u, 96u, 128u, 256u];
    using var col = new MagickImageCollection();

    foreach (var s in sides)
    {
        var frame = FitSquare(src, s);
        frame.Format = MagickFormat.Ico;
        col.Add(frame);
    }

    col.Write(icoPath);
}

/// <summary>
/// 自 <see cref="AppContext.BaseDirectory"/>（通常为 …/bin/…/net8.0）逐级向上；
/// 仅当同时存在 TodoTracer.sln 与 TodoTracer.App 时才视为仓库根，避免误停在 tools 等中间目录。
/// </summary>
static string FindTodoTracerRepoRoot(string startDirectory)
{
    var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(startDirectory));

    while (true)
    {
        var projectApp = Path.Combine(dir, "TodoTracer.App");
        var sln = Path.Combine(dir, "TodoTracer.sln");
        if (File.Exists(sln) && Directory.Exists(projectApp))
            return dir;

        var parent = Directory.GetParent(dir);
        if (parent is null)
            break;
        dir = parent.FullName;
    }

    throw new DirectoryNotFoundException(
        $"从 {startDirectory} 向上未找到同时包含 TodoTracer.sln 与 TodoTracer.App 的目录（也可用 CLI 参数指定源 PNG 与 Assets 目录）。");
}
