using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Services;

public static class OpenTimerRecovery
{
    public static async Task TryShowAsync(MainWindow window)
    {
        if (await WaitForWindowXamlRootAsync(window) is not { } xamlRoot)
            return;

        var repo = window.Host.GetRequiredService<ITimeSegmentRepository>();
        var segments = await repo.GetOpenSegmentsAsync();
        if (segments.Count == 0)
            return;

        var seg = segments[0];
        var dlg = new ContentDialog
        {
            Title = "恢复计时",
            Content =
                "检测到上次有一条未结束的计时段。你希望如何处理？\n\n" +
                $"待办：{seg.Todo.Title}\n开始(UTC)：{UtcDateTimeDisplay.FormatIsoSeconds(seg.StartedAtUtc)}",
            PrimaryButtonText = "结束于当前时间",
            SecondaryButtonText = "删除该段",
            CloseButtonText = "稍后处理",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot
        };

        var result = await dlg.ShowAsync();
        var clock = window.Host.GetRequiredService<TodoTracer.Core.Abstractions.IClock>();
        if (result == ContentDialogResult.Primary)
        {
            seg.EndedAtUtc = clock.UtcNow;
            seg.LastHeartbeatUtc = clock.UtcNow;
            await repo.UpdateAsync(seg);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await repo.DeleteAsync(seg);
        }

        await window.Host.GetRequiredService<IActiveTimerService>().SyncSnapshotFromOpenSegmentAsync();
    }

    private static async Task<XamlRoot?> WaitForWindowXamlRootAsync(MainWindow window)
    {
        if (window.Content is not FrameworkElement root)
            return null;

        for (var i = 0; i < 240 && root.XamlRoot is null; i++)
            await Task.Delay(16);

        return root.XamlRoot;
    }
}
