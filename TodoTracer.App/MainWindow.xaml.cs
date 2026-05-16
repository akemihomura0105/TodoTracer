using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TodoTracer.App.Hosting;
using TodoTracer.App.Services;
using TodoTracer.App.Views;
using TodoTracer.Core.Abstractions;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using TodoTracer.Infrastructure.Windows;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace TodoTracer.App;

public sealed partial class MainWindow : Window
{
    /// <summary>
    /// 首次在本机启动时写入；用于仅应用一次默认主窗口大小。
    /// 说明：后续会话中 WinUI / 系统可能对窗口几何有心智模型（例如桌面应用的摆放）；
    /// 本标记不会替代系统的窗口记忆行为，仅在从未写入过时把初始界面设为较大的默认尺寸。
    /// </summary>
    private static readonly string InitialMainWindowBoundsMarkerPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TodoTracer",
        ".main_window_initial_size_v1");

    private const int InitialMainWindowWidth = 1200;
    private const int InitialMainWindowHeight = 1500;

    private const string NavTagIdPrefix = "tag:";

    private readonly AppHost _host;
    private readonly DispatcherQueue _dq = DispatcherQueue.GetForCurrentThread();
    private readonly IActiveTimerService _activeTimer;
    private readonly IClock _clock;
    private DispatcherQueueTimer? _activeTimerUiTick;
    private nint _hwnd;
    private readonly SemaphoreSlim _globalHotkeyApplyLock = new(1, 1);

    // Ctrl+Tab（及 Ctrl+Shift+Tab）计时候选：仅TeachingTip 内高亮预览，待 Ctrl 与 Tab 均物理释放后再提交 SwitchToTodo。
    private const int VkControl = 0x11;
    private const int VkTab = 0x09;
    private const int VkEscape = 0x1B;

    private readonly SemaphoreSlim _timerCandidateChordGate = new(1, 1);
    private DispatcherQueueTimer? _timerCandidateChordPoll;
    private bool _timerCandidateChordActive;
    private IReadOnlyList<TimerCandidateDto> _timerCandidateChordList = Array.Empty<TimerCandidateDto>();
    private int _timerCandidateChordPreviewIndex;
    /// <summary>与 <see cref="TimerCandidateSwitcherListView"/> 共享引用，避免每次 Tab 重置 ItemsSource 触发整列表项重建与过渡动画。</summary>
    private readonly ObservableCollection<TimerCandidateDto> _timerCandidateSwitcherItems = [];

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
            StopTimerCandidateChordPoll();
            _timerCandidateChordGate.Dispose();
            _globalHotkeyApplyLock.Dispose();

            _host.GetRequiredService<ITodayRefreshScheduler>().Stop();
            if (_host.GetRequiredService<ITodayRefreshScheduler>() is IDisposable d1)
                d1.Dispose();

            if (_host.GetRequiredService<IGlobalHotkeyManager>() is IDisposable d2)
                d2.Dispose();
        };

        Activated += OnActivated;

        RootNavigation.Loaded += OnRootNavigationLoaded;

        TimerCandidateSwitcherTip.Closed += OnTimerCandidateSwitcherTipClosed;

        TimerCandidateSwitcherListView.ItemsSource = _timerCandidateSwitcherItems;
    }

    /// <summary>应用内 Ctrl+N：聚焦当前列表页底部快速添加（不注册全局热键）。</summary>
    private void OnRootShellPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.N)
            return;
        if (!HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkControl))
            return;
        if (ContentFrame.Content is not IQuickAddFocusTarget target)
            return;
        if (target.TryFocusQuickAdd())
            e.Handled = true;
    }

    private void ApplyTitleBarChrome()
    {
        try
        {
            TitleBarChrome.ApplyDark(this, TitleBarDragRegion);
            SyncTitleBarDragRegionMargins();
        }
        catch
        {
            // AppWindow 在极端启动时序下可能暂不可用；忽略以免阻断主流程
        }
    }

    /// <summary>
    /// 将拖拽带限制在标题栏占位：左/右边距对齐系统报告的标题栏占位（避让窗控与侧栏）。
    /// </summary>
    private void SyncTitleBarDragRegionMargins()
    {
        try
        {
            var border = TitleBarDragRegion;
            var xr = RootNavigation.XamlRoot;
            if (border is null || xr is null)
                return;

            var scale = xr.RasterizationScale;
            var tb = AppWindow.TitleBar;
            var left = tb.LeftInset / scale;
            var right = tb.RightInset / scale;
            // 侧栏 PaneToggleButton 占位：Inset 常为 0 时仍避让约一列宽
            const double paneToggleApproxDip = 48;
            if (left < paneToggleApproxDip)
                left = paneToggleApproxDip;

            border.Margin = new Thickness(left, 0, right, 0);
            border.Height = 32;
        }
        catch
        {
            // ignored
        }
    }

    private void TryApplyInitialMainWindowBoundsIfNeeded()
    {
        if (File.Exists(InitialMainWindowBoundsMarkerPath))
            return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(InitialMainWindowBoundsMarkerPath)!);

            var appWindow = AppWindow;
            appWindow.Resize(new SizeInt32
            {
                Width = InitialMainWindowWidth,
                Height = InitialMainWindowHeight
            });

            var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest);
            var wa = area.WorkArea;
            appWindow.Move(new PointInt32(
                wa.X + Math.Max(0, (wa.Width - InitialMainWindowWidth) / 2),
                wa.Y + Math.Max(0, (wa.Height - InitialMainWindowHeight) / 2)));

            File.WriteAllText(InitialMainWindowBoundsMarkerPath, "1");
        }
        catch
        {
            // best-effort：不影响启动
        }
    }

    private async void OnRootNavigationLoaded(object sender, RoutedEventArgs e)
    {
        RootNavigation.Loaded -= OnRootNavigationLoaded;

        ApplyTitleBarChrome();

        // 根 NavigationView Loaded 后 AppWindow 可用；首次启动写入默认主窗口大小（见标记文件）。
        TryApplyInitialMainWindowBoundsIfNeeded();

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
        if (args.WindowActivationState == WindowActivationState.Deactivated)
            CancelTimerCandidateChord(resetUi: true);

        if (_hwnd != 0)
            return;

        _hwnd = WindowNative.GetWindowHandle(this);
        _ = TryHookHotkeysAsync();
    }

    private async Task TryHookHotkeysAsync()
    {
        if (_hwnd == 0)
            return;

        await _globalHotkeyApplyLock.WaitAsync().ConfigureAwait(true);
        try
        {
            var mgr = _host.GetRequiredService<IGlobalHotkeyManager>();
            mgr.Detach();
            mgr.Attach(_hwnd);

            var settings = await _host.GetRequiredService<IAppSettingsService>().GetAsync();
            var bindings = AppSettingsHotkeyResolver.GetEffectiveHotkeys(settings).ToList();
            var applyResult = mgr.ApplyBindings(bindings);
            NotifyGlobalHotkeyRegistrationFailedIfNeeded(applyResult);

            mgr.HotkeyInvoked -= OnHotkeyInvoked;
            mgr.HotkeyInvoked += OnHotkeyInvoked;
        }
        catch
        {
            // global hotkeys are best-effort
        }
        finally
        {
            _globalHotkeyApplyLock.Release();
        }
    }

    private static void NotifyGlobalHotkeyRegistrationFailedIfNeeded(HotkeyApplyResult result)
    {
        if (result.Ok)
            return;

        var lines = result.Failures.Select(f =>
            $"• {HotkeyLocalization.ActionDisplayName(f.Binding.Action)}：" +
            $"{HotkeyFormatter.Format(f.Binding.Modifiers, f.Binding.VirtualKey)} — {HotkeyWin32Error.Describe(f.Win32ErrorCode)}");

        AppNotificationToast.Show(
            "TodoTracer",
            "全局快捷键注册失败，以下组合未被系统接受（可能被其他程序占用）。请尝试更换组合或在设置中保存并查看详细错误：" +
            Environment.NewLine +
            string.Join(Environment.NewLine, lines),
            "TodoTracer.GlobalHotkeyRegister");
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

            case HotkeyAction.TimerStartPause:
            {
                var timer = _host.GetRequiredService<IActiveTimerService>();
                await timer.ToggleAsync();
                break;
            }

            case HotkeyAction.TimerNextTodo:
            {
                await OnTimerCandidateChordStepAsync(1);
                break;
            }

            case HotkeyAction.TimerPreviousTodo:
            {
                await OnTimerCandidateChordStepAsync(-1);
                break;
            }

            default:
            {
                if (HotkeyActions.IsTimerBookmark(e.Binding.Action))
                    await HandleTimerBookmarkHotkeyAsync(e.Binding);
                break;
            }
        }
    }

    private async Task HandleTimerBookmarkHotkeyAsync(HotkeyBindingDto binding)
    {
        if (binding.TargetTodoId is not { } todoId)
        {
            AppNotificationToast.Show("TodoTracer", "请先在设置中为该书签选择目标待办。");
            return;
        }

        try
        {
            await _activeTimer.SwitchToTodoAsync(todoId);
            // 未自动开始且无运行中段时，不会在 StateChanged 中形成开始/暂停/运行切换，仅在后台补充轻量提示。
            if (!_activeTimer.Snapshot.IsRunning && !IsMainWindowOrChildForeground())
                AppNotificationToast.Show("TodoTracer", "已切换（未自动开始计时）", "TodoTracer.ActiveTimer");
        }
        catch (Exception ex)
        {
            AppNotificationToast.Show("TodoTracer", ex.Message);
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

        var commands = _host.GetRequiredService<ITodoCommandService>();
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

            var deleteFlyoutItem = new MenuFlyoutItem { Text = "删除标签" };
            var capturedTagId = dto.Id;
            var capturedName = dto.DisplayName;
            deleteFlyoutItem.Click += async (_, _) =>
            {
                await ConfirmAndDeleteCustomTagAsync(capturedTagId, capturedName, commands);
            };
            var flyout = new MenuFlyout();
            flyout.Items.Add(deleteFlyoutItem);
            item.ContextFlyout = flyout;

            RootNavigation.MenuItems.Insert(insertAt, item);
            insertAt++;
        }

        RestoreNavSelection(prevTag);
    }

    private async Task ConfirmAndDeleteCustomTagAsync(Guid tagId, string displayName, ITodoCommandService commands)
    {
        var dlg = new ContentDialog
        {
            Title = "删除标签",
            Content =
                $"确定要删除标签「{displayName}」吗？该操作不可撤销。\n\n仅包含此标签的智能列表将被一并删除；其余列表将移除对该标签的引用。仅剩该标签的待办将回到「未完成」。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        try
        {
            var deletedLists = await commands.DeleteTagAsync(tagId);
            NavigateAwayAfterTagDelete(tagId, deletedLists);
            await RefreshNavigationTagsAsync();
        }
        catch (Exception ex)
        {
            _ = await new ContentDialog
            {
                Title = "无法删除标签",
                Content = ex.Message,
                CloseButtonText = "确定",
                XamlRoot = Content.XamlRoot
            }.ShowAsync();
        }
    }

    /// <summary>
    /// 删除标签后：若当前页为该标签看板或被移除的智能列表，则回到未完成。
    /// </summary>
    public void NavigateAwayAfterTagDelete(Guid deletedTagId, IReadOnlyList<Guid> deletedSmartListIds)
    {
        var leave = false;
        if (ContentFrame.Content is TagBoardPage tbp && tbp.BoardTagId == deletedTagId)
            leave = true;
        else if (ContentFrame.Content is SmartListPage slp && deletedSmartListIds.Contains(slp.BoardSmartListId))
            leave = true;

        if (!leave)
            return;

        SelectInboxNavItem();
        ContentFrame.Navigate(typeof(InboxPage));
    }

    private void SelectInboxNavItem()
    {
        foreach (var o in RootNavigation.MenuItems)
        {
            if (o is NavigationViewItem { Tag: string t } && t == "inbox")
            {
                RootNavigation.SelectedItem = o;
                return;
            }
        }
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

        await _globalHotkeyApplyLock.WaitAsync().ConfigureAwait(true);
        try
        {
            var mgr = _host.GetRequiredService<IGlobalHotkeyManager>();
            var settings = await _host.GetRequiredService<IAppSettingsService>().GetAsync();
            var bindings = AppSettingsHotkeyResolver.GetEffectiveHotkeys(settings).ToList();
            var applyResult = mgr.ApplyBindings(bindings);
            NotifyGlobalHotkeyRegistrationFailedIfNeeded(applyResult);
        }
        catch
        {
            // best-effort
        }
        finally
        {
            _globalHotkeyApplyLock.Release();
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
            _ = _dq.TryEnqueue(() =>
            {
                RefreshActiveTimerBar();
                TryShowBackgroundTimerNotification(e);
            });
            return;
        }

        RefreshActiveTimerBar();
        TryShowBackgroundTimerNotification(e);
    }

    /// <summary>
    /// 与 <see cref="GlobalHotkeyManager"/> 一致：前台窗口为主窗体或其子窗口时视为应用在前台。
    /// </summary>
    private bool IsMainWindowOrChildForeground()
    {
        var hwnd = _hwnd != 0 ? _hwnd : WindowNative.GetWindowHandle(this);
        if (hwnd == 0)
            return false;

        return WindowForegroundHelper.IsWindowOrChildForeground(hwnd);
    }

    private void TryShowBackgroundTimerNotification(TimerStateChangedEventArgs e)
    {
        if (e.UpdateKind != TimerStateUpdateKind.Normal)
            return;

        var prev = e.PreviousState;
        var cur = e.State;

        var started = !prev.IsRunning && cur.IsRunning;
        var paused = prev.IsRunning && !cur.IsRunning;
        var switchedRunningTodo = prev is { IsRunning: true, ActiveTodoId: var prevId }
                                  && cur is { IsRunning: true, ActiveTodoId: var curId }
                                  && prevId != curId;

        if (!started && !paused && !switchedRunningTodo)
            return;

        if (IsMainWindowOrChildForeground())
            return;

        string todoTitle;
        string body;
        if (paused)
        {
            todoTitle = string.IsNullOrWhiteSpace(prev.ActiveTodoTitle) ? "未命名待办" : prev.ActiveTodoTitle!;
            body = $"已暂停计时：{todoTitle}";
        }
        else if (started)
        {
            todoTitle = string.IsNullOrWhiteSpace(cur.ActiveTodoTitle) ? "未命名待办" : cur.ActiveTodoTitle!;
            body = $"已开始计时：{todoTitle}";
        }
        else
        {
            todoTitle = string.IsNullOrWhiteSpace(cur.ActiveTodoTitle) ? "未命名待办" : cur.ActiveTodoTitle!;
            body = $"已切换计时：{todoTitle}";
        }

        AppNotificationToast.Show("TodoTracer", body, "TodoTracer.ActiveTimer");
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

    private void OnTimerCandidateSwitcherTipClosed(TeachingTip sender, TeachingTipClosedEventArgs args)
    {
        if (_timerCandidateChordActive)
        {
            StopTimerCandidateChordPoll();
            _timerCandidateChordActive = false;
            _timerCandidateChordList = Array.Empty<TimerCandidateDto>();
        }
    }

    private static int FindTimerCandidateIndex(IReadOnlyList<TimerCandidateDto> list, Guid? activeTodoId)
    {
        if (activeTodoId is not { } id)
            return 0;

        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Id == id)
                return i;
        }

        return 0;
    }

    private async Task OnTimerCandidateChordStepAsync(int delta)
    {
        await _timerCandidateChordGate.WaitAsync();
        try
        {
            IReadOnlyList<TimerCandidateDto> list;
            try
            {
                // 按住 Ctrl 连续 Tab：仅首次进入和弦查询候选列表，后续只切预览索引，避免列表与 ItemsSource 反复重建造成闪烁。
                if (!_timerCandidateChordActive)
                    list = await _activeTimer.GetTimerCandidatesAsync();
                else
                    list = _timerCandidateChordList;
            }
            catch
            {
                return;
            }

            if (list.Count == 0)
                return;

            _timerCandidateChordList = list;

            if (!_timerCandidateChordActive)
            {
                _timerCandidateChordActive = true;
                var baseIdx = FindTimerCandidateIndex(list, _activeTimer.Snapshot.ActiveTodoId);
                _timerCandidateChordPreviewIndex = (baseIdx + delta + list.Count) % list.Count;
            }
            else
                _timerCandidateChordPreviewIndex = (_timerCandidateChordPreviewIndex + delta + list.Count) % list.Count;

            ApplyTimerCandidateChordSwitcherUi(list, _timerCandidateChordPreviewIndex);
            EnsureTimerCandidateChordPollStarted();
        }
        finally
        {
            _timerCandidateChordGate.Release();
        }
    }

    private void SyncTimerCandidateSwitcherItemsIfNeeded(IReadOnlyList<TimerCandidateDto> list)
    {
        if (list.Count == 0)
            return;

        if (_timerCandidateSwitcherItems.Count == list.Count)
        {
            var unchanged = true;
            for (var i = 0; i < list.Count; i++)
            {
                if (_timerCandidateSwitcherItems[i].Id != list[i].Id)
                {
                    unchanged = false;
                    break;
                }
            }
            if (unchanged)
                return;
        }

        _timerCandidateSwitcherItems.Clear();
        foreach (var item in list)
            _timerCandidateSwitcherItems.Add(item);
    }

    private void ApplyTimerCandidateChordSwitcherUi(IReadOnlyList<TimerCandidateDto> list, int previewIndex)
    {
        SyncTimerCandidateSwitcherItemsIfNeeded(list);

        if (previewIndex < 0 || previewIndex >= _timerCandidateSwitcherItems.Count)
            return;

        var preview = _timerCandidateSwitcherItems[previewIndex];
        // 保持 TeachingTip.Title 与 XAML 一致；不在每次预览步改写标题，以免 Flyout 标题区宽度跳动。

        TimerCandidateSwitcherListView.SelectedItem = preview;
        TimerCandidateSwitcherListView.ScrollIntoView(preview);

        if (!TimerCandidateSwitcherTip.IsOpen)
            TimerCandidateSwitcherTip.IsOpen = true;
    }

    private void EnsureTimerCandidateChordPollStarted()
    {
        if (_timerCandidateChordPoll is not null)
            return;

        var t = _dq.CreateTimer();
        _timerCandidateChordPoll = t;
        t.Interval = TimeSpan.FromMilliseconds(50);
        t.IsRepeating = true;
        t.Tick += OnTimerCandidateChordPollTick;
        t.Start();
    }

    private void StopTimerCandidateChordPoll()
    {
        if (_timerCandidateChordPoll is null)
            return;

        _timerCandidateChordPoll.Stop();
        _timerCandidateChordPoll.Tick -= OnTimerCandidateChordPollTick;
        _timerCandidateChordPoll = null;
    }

    private void OnTimerCandidateChordPollTick(DispatcherQueueTimer sender, object args)
    {
        if (!_timerCandidateChordActive)
        {
            StopTimerCandidateChordPoll();
            return;
        }

        if (HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkEscape))
        {
            CancelTimerCandidateChord(resetUi: true);
            return;
        }

        if (!HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkControl)
            && !HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkTab))
        {
            StopTimerCandidateChordPoll();
            _ = CommitTimerCandidateChordFromChordAsync();
        }
    }

    private void CancelTimerCandidateChord(bool resetUi)
    {
        if (!_timerCandidateChordActive)
        {
            if (resetUi)
                TimerCandidateSwitcherTip.IsOpen = false;
            return;
        }

        StopTimerCandidateChordPoll();
        _timerCandidateChordActive = false;
        _timerCandidateChordList = Array.Empty<TimerCandidateDto>();

        if (resetUi)
            TimerCandidateSwitcherTip.IsOpen = false;
    }

    private async Task CommitTimerCandidateChordFromChordAsync()
    {
        await _timerCandidateChordGate.WaitAsync();
        try
        {
            if (!_timerCandidateChordActive || _timerCandidateChordList.Count == 0)
                return;

            StopTimerCandidateChordPoll();
            _timerCandidateChordActive = false;

            var list = _timerCandidateChordList;
            var idx = Math.Clamp(_timerCandidateChordPreviewIndex, 0, list.Count - 1);
            var id = list[idx].Id;
            _timerCandidateChordList = Array.Empty<TimerCandidateDto>();

            TimerCandidateSwitcherTip.IsOpen = false;

            if (id != _activeTimer.Snapshot.ActiveTodoId)
            {
                try
                {
                    await _activeTimer.SwitchToTodoAsync(id);
                }
                catch
                {
                    // best-effort
                }
            }
        }
        finally
        {
            _timerCandidateChordGate.Release();
        }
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
                Content = "暂无候选待办。请为待办添加「今日」标签，并确保未归档且未完成。",
                CloseButtonText = "确定",
                XamlRoot = Content.XamlRoot
            }.ShowAsync();
            return;
        }

        var lv = new ListView
        {
            ItemsSource = list,
            DisplayMemberPath = nameof(TimerCandidateDto.Title),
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
