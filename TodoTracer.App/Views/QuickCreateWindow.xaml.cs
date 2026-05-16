using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using TodoTracer.App.Hosting;
using TodoTracer.Core.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace TodoTracer.App.Views;

public sealed partial class QuickCreateWindow : Window
{
    private readonly AppHost _host;

    public QuickCreateWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        Title = "TodoTracer · 快速创建";

        LayoutRoot.Loaded += OnLayoutRootLoaded;

        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
                return;

            _ = TitleBox.Focus(FocusState.Programmatic);
        };
    }

    private void OnLayoutRootLoaded(object sender, RoutedEventArgs e)
    {
        LayoutRoot.Loaded -= OnLayoutRootLoaded;
        try
        {
            TitleBarChrome.ApplyDark(this, LayoutRoot);
        }
        catch
        {
            // best-effort
        }
    }

    public void Show(Window owner)
    {
        var ownerHwnd = WindowNative.GetWindowHandle(owner);
        var hwnd = WindowNative.GetWindowHandle(this);
        var ownerId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(ownerHwnd);
        var appWin = AppWindow.GetFromWindowId(ownerId);
        var area = DisplayArea.GetFromWindowId(ownerId, DisplayAreaFallback.Nearest);

        // Roughly center on the owning window's display.
        this.AppWindow.Move(new PointInt32(
            area.WorkArea.X + (area.WorkArea.Width - 520) / 2,
            area.WorkArea.Y + (area.WorkArea.Height - 180) / 2));

        Activate();
    }

    private async void OnSave(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var title = TitleBox.Text?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            Close();
            return;
        }

        var cmds = _host.GetRequiredService<ITodoCommandService>();
        _ = await cmds.CreateTodoAsync(title, null);
        Close();
    }

    private void OnCancel(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Enter)
        {
            OnSave(sender, new Microsoft.UI.Xaml.RoutedEventArgs());
            e.Handled = true;
        }
    }
}
