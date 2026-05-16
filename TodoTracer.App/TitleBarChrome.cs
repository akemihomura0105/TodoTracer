using Microsoft.UI.Xaml;
using Windows.UI;

namespace TodoTracer.App;

/// <summary>
/// 未打包/打包 WinUI 3 共用的深色标题栏（<see cref="Microsoft.UI.Windowing.AppWindow.TitleBar" />）。
/// 与主题中的侧栏色（约 <c>#252528</c>）对齐；浅色前景以保证最小化/最大化/关闭按钮可见。
/// Mica/桌面合成仍由系统呈现，此处仅覆盖标题栏着色而非替换背景材料。
/// </summary>
internal static class TitleBarChrome
{
    private static readonly Color TitleBarBackground = Color.FromArgb(255, 37, 37, 40);
    private static readonly Color TitleBarInactiveBackground = Color.FromArgb(255, 32, 32, 35);
    private static readonly Color CaptionForeground = Color.FromArgb(255, 244, 244, 245);
    private static readonly Color CaptionInactiveForeground = Color.FromArgb(255, 180, 180, 186);
    private static readonly Color ButtonHoverBackground = Color.FromArgb(255, 55, 55, 60);
    private static readonly Color ButtonPressedBackground = Color.FromArgb(255, 70, 70, 76);

    public static void ApplyDark(Window window, UIElement titleBarDragRegion)
    {
        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(titleBarDragRegion);

        var tb = window.AppWindow.TitleBar;
        tb.BackgroundColor = TitleBarBackground;
        tb.InactiveBackgroundColor = TitleBarInactiveBackground;
        tb.ForegroundColor = CaptionForeground;
        tb.InactiveForegroundColor = CaptionInactiveForeground;

        tb.ButtonBackgroundColor = TitleBarBackground;
        tb.ButtonForegroundColor = CaptionForeground;
        tb.ButtonInactiveBackgroundColor = TitleBarInactiveBackground;
        tb.ButtonInactiveForegroundColor = CaptionInactiveForeground;
        tb.ButtonHoverBackgroundColor = ButtonHoverBackground;
        tb.ButtonHoverForegroundColor = CaptionForeground;
        tb.ButtonPressedBackgroundColor = ButtonPressedBackground;
        tb.ButtonPressedForegroundColor = CaptionForeground;
    }
}
