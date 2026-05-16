using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TodoTracer.App.Hosting;
using TodoTracer.App.Views;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using WinRT.Interop;

namespace TodoTracer.App;

public sealed partial class MainWindow : Window
{
    private const string NavTagIdPrefix = "tag:";

    private readonly AppHost _host;
    private readonly DispatcherQueue _dq = DispatcherQueue.GetForCurrentThread();
    private readonly IActiveTimerService _activeTimer;
    private readonly IClock _clock;
    private DispatcherQueueTimer? _activeTimerUiTick;
    private QuickCreateWindow? _quickCreate;
    private nint _hwnd;

    public MainWindow(AppHost host)
    {
        InitializeComponent();
        _host = host;
        Title = "TodoTracer";

        _activeTimer = _host.GetRequiredService<IActiveTimerService>();
        _clock = _host.GetRequiredService<IClock>();
        _activeTimer.StateChanged += OnActiveTimerStateChanged;

        Closed += (_, _) =>
        {
            _activeTimer.StateChanged -= OnActiveTimerStateChanged;
            _activeTimerUiTick?.Stop();

            _host.GetRequiredService<ITodayRefreshScheduler>().Stop();
            if (_host.GetRequiredService<ITodayRefreshScheduler>() is IDisposable d1)
                d1.Dispose();

            if (_host.GetRequiredService<IGlobalHotkeyManager>() is IDisposable d2)
                d2.Dispose();
        };

        Activated += OnActivated;

        RootNavigation.Loaded += OnRootNavigationLoaded;
    }

    private async void OnRootNavigationLoaded(object sender, RoutedEventArgs e)
    {
        RootNavigation.Loaded -= OnRootNavigationLoaded;

        // 避免在 ctor 中过早设置 SelectedItem：首轮布局未完成时触发 Navigate 可能在部分 WinUI 版本导致 Microsoft.UI.Xaml 内 fast-fail。
        if (RootNavigation.MenuItems.Count > 0)
            RootNavigation.SelectedItem = RootNavigation.MenuItems[0];

        await RefreshNavigationTagsAsync();

        try
        {
            await _activeTimer.SyncSnapshotFromOpenSegmentAsync();
        }
        catch
        {
            // best-effort
        }

        EnsureActiveTimerUiTickStarted();
        RefreshActiveTimerBar();
    }

    public AppHost Host => _host;

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_hwnd != 0)
            return;

        _hwnd = WindowNative.GetWindowHandle(this);
        _ = TryHookHotkeysAsync();
    }

    private async Task TryHookHotkeysAsync()
    {
        if (_hwnd == 0)
            return;

        try
        {
            var mgr = _host.GetRequiredService<IGlobalHotkeyManager>();
            mgr.Detach();
            mgr.Attach(_hwnd);

            var settings = await _host.GetRequiredService<IAppSettingsService>().GetAsync();
            var bindings = AppSettingsHotkeyResolver.GetEffectiveHotkeys(settings).ToList();
            _ = mgr.ApplyBindings(bindings);
            mgr.HotkeyInvoked -= OnHotkeyInvoked;
            mgr.HotkeyInvoked += OnHotkeyInvoked;
        }
        catch
        {
            // global hotkeys are best-effort
        }
    }

    private void OnHotkeyInvoked(object? sender, HotkeyInvokedEventArgs e)
    {
        if (!_dq.HasThreadAccess)
        {
            _ = _dq.TryEnqueue(() => OnHotkeyInvoked(sender, e));
            return;
        }

        _ = HandleHotkeyAsync(e);
    }

    private async Task HandleHotkeyAsync(HotkeyInvokedEventArgs e)
    {
        var activation = _host.GetRequiredService<IWindowActivationService>();
        var hwnd = WindowNative.GetWindowHandle(this);

        switch (e.Binding.Action)
        {
            case HotkeyAction.ActivateMainWindow:
                activation.ActivateOrMinimizeIfForeground(hwnd);
                break;

            case HotkeyAction.QuickCreateTodo:
            {
                _quickCreate ??= new QuickCreateWindow(_host);
                _quickCreate.Show(this);
                activation.Activate(WindowNative.GetWindowHandle(_quickCreate));
                break;
            }

            case HotkeyAction.TimerStartPause:
            {
                var timer = _host.GetRequiredService<IActiveTimerService>();
                await timer.ToggleAsync();
                break;
            }

            case HotkeyAction.TimerStop:
            {
                var timer = _host.GetRequiredService<IActiveTimerService>();
                await timer.StopAsync();
                break;
            }

            case HotkeyAction.TimerNextTodo:
            {
                var timer = _host.GetRequiredService<IActiveTimerService>();
                await timer.NextCandidateAsync();
                break;
            }

            case HotkeyAction.TimerPreviousTodo:
            {
                var timer = _host.GetRequiredService<IActiveTimerService>();
                await timer.PreviousCandidateAsync();
                break;
            }
        }
    }

    private void OnRootNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string tag })
            return;

        if (tag.StartsWith(NavTagIdPrefix, StringComparison.Ordinal)
            && Guid.TryParse(tag.AsSpan(NavTagIdPrefix.Length), out var tagId))
        {
            NavigateToTagBoard(tagId);
            return;
        }

        var pageType = tag switch
        {
            "inbox" => typeof(InboxPage),
            "today" => typeof(TodayPage),
            "tags" => typeof(TagsHubPage),
            "stats" => typeof(StatisticsPage),
            "settings" => typeof(SettingsPage),
            _ => null
        };

        if (pageType is not null)
            ContentFrame.Navigate(pageType);
    }

    /// <summary>
    /// 从标签中心返回或新建标签后刷新侧栏自定义标签列表。
    /// </summary>
    public async Task RefreshNavigationTagsAsync()
    {
        if (!_dq.HasThreadAccess)
        {
            var tcs = new TaskCompletionSource<object?>();
            if (!_dq.TryEnqueue(() => _ = CompleteRefreshNavigationTagsAsync(tcs)))
                return;

            await tcs.Task;
            return;
        }

        await RebuildTagMenuItemsCoreAsync();
    }

    private async Task CompleteRefreshNavigationTagsAsync(TaskCompletionSource<object?> tcs)
    {
        try
        {
            await RebuildTagMenuItemsCoreAsync();
            tcs.SetResult(null);
        }
        catch (Exception ex)
        {
            tcs.SetException(ex);
        }
    }

    private async Task RebuildTagMenuItemsCoreAsync()
    {
        var prevTag = RootNavigation.SelectedItem is NavigationViewItem sel ? sel.Tag as string : null;

        for (var i = RootNavigation.MenuItems.Count - 1; i >= 0; i--)
        {
            if (RootNavigation.MenuItems[i] is NavigationViewItem { Tag: string s }
                && s.StartsWith(NavTagIdPrefix, StringComparison.Ordinal))
            {
                RootNavigation.MenuItems.RemoveAt(i);
            }
        }

        var insertAt = -1;
        for (var i = 0; i < RootNavigation.MenuItems.Count; i++)
        {
            if (ReferenceEquals(RootNavigation.MenuItems[i], AllTagsNavItem))
            {
                insertAt = i;
                break;
            }
        }

        if (insertAt < 0)
            return;

        IReadOnlyList<TagDto> tags;
        try
        {
            tags = await _host.GetRequiredService<ITodoQueryService>().GetTagsAsync();
        }
        catch
        {
            return;
        }

        foreach (var dto in tags
                     .Where(t => t.Kind == TagKind.Custom)
                     .OrderBy(t => t.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new NavigationViewItem
            {
                Content = dto.DisplayName,
                Tag = $"{NavTagIdPrefix}{dto.Id:D}"
            };
            item.Icon = new SymbolIcon { Symbol = Symbol.Tag };
            RootNavigation.MenuItems.Insert(insertAt, item);
            insertAt++;
        }

        RestoreNavSelection(prevTag);
    }

    private void RestoreNavSelection(string? prevTag)
    {
        if (prevTag is null)
            return;

        foreach (var o in RootNavigation.MenuItems)
        {
            if (o is NavigationViewItem nvi && nvi.Tag as string == prevTag)
            {
                RootNavigation.SelectedItem = nvi;
                return;
            }
        }

        foreach (var o in RootNavigation.FooterMenuItems)
        {
            if (o is NavigationViewItem fnvi && fnvi.Tag as string == prevTag)
            {
                RootNavigation.SelectedItem = fnvi;
                return;
            }
        }
    }

    public void NavigateToTodoDetail(Guid todoId) => ContentFrame.Navigate(typeof(TodoDetailPage), todoId);

    public void NavigateToTagBoard(Guid tagId) => ContentFrame.Navigate(typeof(TagBoardPage), tagId);

    public void NavigateToSmartList(Guid smartListId) => ContentFrame.Navigate(typeof(SmartListPage), smartListId);

    /// <summary>
    /// 设置页保存成功后调用，按数据库重新注册热键（主窗口须已激活）。
    /// </summary>
    public Task RefreshHotkeysFromSettingsAsync() => RefreshHotkeysCoreAsync();

    private async Task RefreshHotkeysCoreAsync()
    {
        if (_hwnd == 0)
            return;

        try
        {
            var mgr = _host.GetRequiredService<IGlobalHotkeyManager>();
            var settings = await _host.GetRequiredService<IAppSettingsService>().GetAsync();
            var bindings = AppSettingsHotkeyResolver.GetEffectiveHotkeys(settings).ToList();
            _ = mgr.ApplyBindings(bindings);
        }
        catch
        {
            // best-effort
        }
    }

    private void EnsureActiveTimerUiTickStarted()
    {
        if (_activeTimerUiTick is not null)
            return;

        _activeTimerUiTick = _dq.CreateTimer();
        _activeTimerUiTick.Interval = TimeSpan.FromSeconds(1);
        _activeTimerUiTick.Tick += (_, _) => RefreshActiveTimerElapsedOnly();
        _activeTimerUiTick.Start();
    }

    private void OnActiveTimerStateChanged(object? sender, TimerStateChangedEventArgs e)
    {
        if (!_dq.HasThreadAccess)
        {
            _ = _dq.TryEnqueue(RefreshActiveTimerBar);
            return;
        }

        RefreshActiveTimerBar();
    }

    private void RefreshActiveTimerElapsedOnly()
    {
        var s = _activeTimer.Snapshot;
        if (!s.IsRunning || s.SegmentStartedAtUtc is not { } started)
            return;

        ActiveTimerElapsedText.Text = FormatElapsed(_clock.UtcNow - started);
    }

    private void RefreshActiveTimerBar()
    {
        var s = _activeTimer.Snapshot;
        if (s.IsRunning && s.SegmentStartedAtUtc is { } started)
        {
            ActiveTimerTitleText.Text = string.IsNullOrWhiteSpace(s.ActiveTodoTitle) ? "未命名待办" : s.ActiveTodoTitle;
            ActiveTimerElapsedText.Visibility = Visibility.Visible;
            ActiveTimerElapsedText.Text = FormatElapsed(_clock.UtcNow - started);
        }
        else
        {
            ActiveTimerTitleText.Text = "未在计时";
            ActiveTimerElapsedText.Visibility = Visibility.Collapsed;
        }

        ActiveTimerToggleButton.Content = s.IsRunning ? "暂停" : "开始";
        ActiveTimerStopButton.IsEnabled = s.IsRunning;
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;

        var h = (int)elapsed.TotalHours;
        return $"{h:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
    }

    private async void OnActiveTimerToggle(object sender, RoutedEventArgs e)
    {
        try
        {
            await _activeTimer.ToggleAsync();
        }
        catch
        {
            // best-effort
        }
    }

    private async void OnActiveTimerStop(object sender, RoutedEventArgs e)
    {
        try
        {
            await _activeTimer.StopAsync();
        }
        catch
        {
            // best-effort
        }
    }

    private async void OnActiveTimerPickTodo(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<TimerCandidateDto> list;
        try
        {
            list = await _activeTimer.GetTimerCandidatesAsync();
        }
        catch
        {
            return;
        }

        if (list.Count == 0)
        {
            _ = await new ContentDialog
            {
                Title = "切换计时待办",
                Content = "暂无候选待办。请在设置中检查计时候选模式，或向列表添加待办。",
                CloseButtonText = "确定",
                XamlRoot = Content.XamlRoot
            }.ShowAsync();
            return;
        }

        var lv = new ListView
        {
            ItemsSource = list,
            SelectionMode = ListViewSelectionMode.Single,
            MinWidth = 320,
            MaxHeight = 420
        };
        var current = _activeTimer.Snapshot.ActiveTodoId;
        if (current is { } id)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].Id == id)
                {
                    lv.SelectedIndex = i;
                    break;
                }
            }
        }

        var dlg = new ContentDialog
        {
            Title = "选择要计时的待办",
            Content = lv,
            PrimaryButtonText = "确定",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        var result = await dlg.ShowAsync();
        if (result != ContentDialogResult.Primary || lv.SelectedItem is not TimerCandidateDto sel)
            return;

        try
        {
            await _activeTimer.SwitchToTodoAsync(sel.Id);
        }
        catch
        {
            // best-effort
        }
    }
}
