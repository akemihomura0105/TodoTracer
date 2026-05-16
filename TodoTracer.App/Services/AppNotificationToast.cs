using System;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace TodoTracer.App.Services;

/// <summary>
/// 使用 Windows App SDK 应用通知显示轻量提示（不激活主窗口）。
/// 未打包场景可能需在「通知」中允许应用，或依赖开始菜单快捷方式/AUMID；失败时静默忽略。
/// </summary>
public static class AppNotificationToast
{
    private static bool _registerTried;

    /// <summary>在首次显示前尝试注册；重复调用安全。</summary>
    public static void TryEnsureRegistered()
    {
        if (_registerTried)
            return;
        _registerTried = true;
        try
        {
            AppNotificationManager.Default.Register();
        }
        catch
        {
            // 未打包或未启用通知时可能失败
        }
    }

    public static void Show(string title, string body, string? coalesceTag = null)
    {
        try
        {
            TryEnsureRegistered();
            var b = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body);
            if (!string.IsNullOrEmpty(coalesceTag))
                b = b.SetTag(coalesceTag);
            AppNotificationManager.Default.Show(b.BuildNotification());
        }
        catch
        {
            // best-effort
        }
    }
}
