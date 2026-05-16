using System;
using System.IO;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinRT;

namespace TodoTracer.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 未打包 WinUI：当前目录必须为含 resources.pri 的输出目录；与 AppContext 在 dotnet run 等场景下可能不一致，故以主程序集位置为准。
        var appRoot = Path.GetDirectoryName(typeof(App).Assembly.Location);
        if (string.IsNullOrEmpty(appRoot))
            appRoot = AppContext.BaseDirectory;
        Directory.SetCurrentDirectory(Path.GetFullPath(appRoot));

        ComWrappersSupport.InitializeComWrappers();

        Application.Start((p) =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}
