using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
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
    private bool _didInitialHotkeyHook;
    private readonly SemaphoreSlim _globalHotkeyApplyLock = new(1, 1);

    // Ctrl+Tab（及 Ctrl+Shift+Tab）计时候选：仅 TeachingTip 内高亮预览；松 **Ctrl** 即提交当前预览。
    // Tab 通过 GetAsyncKeyState 常与 Ctrl「不同步」，若再等 Tab 放行会在极快松键时卡住 UI（TeachingTip/ListView）。
    private const int VkTab = 0x09;
    private const int VkShift = 0x10;
    private const int VkEscape = 0x1B;
    /// <summary>Tab 按下后修饰键状态可能瞬时抖动，此窗口内忽略 Ctrl 松开检测。</summary>
    private const int TimerCandidateChordStepGraceMs = 200;
    /// <summary>连续若干轮询 tick 均检测为 Ctrl 已松开才提交（50ms × 4 = 200ms）。</summary>
    private const int TimerCandidateChordCtrlReleasePollsRequired = 4;
    /// <summary>轮询检测 Tab 上升沿时与热键步进的最小间隔，避免同一次按键重复步进。</summary>
    private const int TimerCandidateChordTabEdgeMinStepMs = 80;

    // #region agent log (debug Ctrl+Tab / TeachingTip)
    private static string DebugChordLogPath()
    {
        try
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "TodoTracer.sln")))
                    return Path.Combine(dir, "debug-df91bf.log");
                dir = Directory.GetParent(dir)?.FullName;
            }
        }
        catch
        {
            // ignored
        }

        return Path.Combine(AppContext.BaseDirectory, "debug-df91bf.log");
    }

    private static void ChordDebugLog(string hypothesisId, string location, string message, Dictionary<string, object?> data)
    {
        try
        {
            var root = new Dictionary<string, object?>
            {
                ["sessionId"] = "df91bf",
                ["hypothesisId"] = hypothesisId,
                ["location"] = location,
                ["message"] = message,
                ["tickMs"] = Environment.TickCount64,
                ["data"] = data
            };
            File.AppendAllText(DebugChordLogPath(), JsonSerializer.Serialize(root) + Environment.NewLine);
        }
        catch
        {
            // debug-only
        }
    }

    // #endregion

    private readonly SemaphoreSlim _timerCandidateChordGate = new(1, 1);
    private DispatcherQueueTimer? _timerCandidateChordPoll;
    private bool _timerCandidateChordActive;
    private IReadOnlyList<TimerCandidateDto> _timerCandidateChordList = Array.Empty<TimerCandidateDto>();
    private int _timerCandidateChordPreviewIndex;
    /// <summary>最近一次 ApplyTeachingTip/UI 的系统 tick（用于测量轮询首轮相对打开的延迟）。</summary>
    private long _dbgChordLastApplyTicks;
    private long _timerCandidateChordLastStepTicks;
    private int _timerCandidateChordCtrlReleasedPolls;
    private bool _timerCandidateChordPrevTabDown;
    private bool _timerCandidateChordSuppressSelectionSync;
    /// <summary>等待 <see cref="TimerCandidateSwitcherTip"/> 的 Closed；弹出过渡中 IsOpen getter 可能已为 false 但视觉未收齐。</summary>
    private TaskCompletionSource? _timerCandidateTipCloseTcs;
    /// <summary>与 <see cref="TimerCandidateSwitcherListView"/> 共享引用，避免每次 Tab 重置 ItemsSource 触发整列表项重建与过渡动画。</summary>
    private readonly ObservableCollection<TimerCandidateDto> _timerCandidateSwitcherItems = [];

    /// <summary>侧栏自定义标签拖拽排序（仅限「所有标签…」上方的 tag: 条目）。</summary>
    private const double NavCustomTagDragThresholdDips = 10;

    private bool _navTagPointerSessionActive;
    private uint _navTagPointerId;
    private Windows.Foundation.Point _navTagPressPositionRootNav;
    private NavigationViewItem? _navTagPressItem;

    private bool _navTagDragReorderActive;
    private NavigationViewItem? _navTagDragVisualItem;

    /// <summary>若为 true，已对 MenuItems 重排但未写入 DB（松手时应持久化）。</summary>
    private bool _navCustomTagSidebarOrderDirty;

    private Guid _residentNavTagBoardId;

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

    private void OnTimerCandidateSwitcherListViewSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_timerCandidateChordActive)
            return;
        if (_timerCandidateChordSuppressSelectionSync)
            return;
        if (TimerCandidateSwitcherListView.SelectedItem is not TimerCandidateDto sel)
            return;

        var idx = -1;
        for (var i = 0; i < _timerCandidateSwitcherItems.Count; i++)
        {
            if (_timerCandidateSwitcherItems[i].Id == sel.Id)
            {
                idx = i;
                break;
            }
        }

        if (idx < 0)
            return;

        _timerCandidateChordPreviewIndex = idx;
        _timerCandidateChordLastStepTicks = Environment.TickCount64;
        _timerCandidateChordCtrlReleasedPolls = 0;
    }

    /// <summary>应用内 Ctrl+N：聚焦当前列表页底部快速添加（不注册全局热键）。</summary>
    private void OnRootShellPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.N)
            return;
        if (!HotkeyRecordingPhysicalModifiers.IsPhysicalControlDown())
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

    private void TryApplyWindowIcon()
    {
        try
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (string.IsNullOrEmpty(exeDir))
            {
                var asm = typeof(App).Assembly.Location;
                exeDir = string.IsNullOrEmpty(asm) ? AppContext.BaseDirectory : Path.GetDirectoryName(asm);
            }
            if (string.IsNullOrEmpty(exeDir))
                return;

            var icoPath = Path.Combine(exeDir, "Assets", "AppIcon.ico");
            if (!File.Exists(icoPath))
                return;

            AppWindow.SetIcon(icoPath);
        }
        catch
        {
            // AppWindow / 路径在极端环境下可能不可用；与标题栏配置一致尽力而为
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
        TryApplyWindowIcon();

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
        {
            CancelTimerCandidateChord(resetUi: true);
            if (_hwnd != 0 && _didInitialHotkeyHook)
                _ = SyncForegroundRestrictedHotkeysAsync(enableForegroundRestricted: false);

            return;
        }

        if (_hwnd == 0)
            _hwnd = WindowNative.GetWindowHandle(this);

        // 首轮：挂载子类并完成 ApplyBindings（默认注册前台受限热键）。
        if (!_didInitialHotkeyHook)
        {
            _didInitialHotkeyHook = true;
            _ = TryHookHotkeysAsync();
            return;
        }

        // TeachingTip 等 UI 可能触发 Activated，但 Win32 前台仍是其它应用；此时勿注册 Ctrl+Tab 等前台热键（RegisterHotKey 会全局占用）。
        if (_hwnd != 0)
            _ = SyncForegroundRestrictedHotkeysAsync(enableForegroundRestricted: IsMainWindowOrChildForeground());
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

    private async Task SyncForegroundRestrictedHotkeysAsync(bool enableForegroundRestricted)
    {
        if (_hwnd == 0)
            return;

        await _globalHotkeyApplyLock.WaitAsync().ConfigureAwait(true);
        try
        {
            var mgr = _host.GetRequiredService<IGlobalHotkeyManager>();
            var applyResult = mgr.SetForegroundRestrictedHotkeysEnabled(enableForegroundRestricted);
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

    private static void NotifyGlobalHotkeyRegistrationFailedIfNeeded(HotkeyApplyResult result)
    {
        if (result.Ok)
            return;

        var lines = result.Failures.Select(HotkeyFormatter.FormatRegistrationFailureLine);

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
                await HandleTimerCandidateHotkeyAsync(e.Binding, delta: 1);
                break;
            }

            case HotkeyAction.TimerPreviousTodo:
            {
                // 候选顺序与「选择要计时的待办」一致（GetTimerCandidatesAsync）；在列表中上移一项，已在首项则循环到末项。
                await HandleTimerCandidateHotkeyAsync(e.Binding, delta: -1);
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

    /// <summary>
    /// 前台：Ctrl+Tab 和弦预览（TeachingTip + 松 Ctrl 提交）。后台：单步切换，不打开 UI，避免误注册前台热键或卡住修饰键。
    /// </summary>
    private async Task HandleTimerCandidateHotkeyAsync(HotkeyBindingDto binding, int delta)
    {
        if (!IsMainWindowOrChildForeground())
        {
            await ApplyImmediateTimerCandidateStepFromBackgroundHotkeyAsync(binding, delta);
            return;
        }

        await OnTimerCandidateChordStepAsync(delta);
    }

    private async Task ApplyImmediateTimerCandidateStepFromBackgroundHotkeyAsync(HotkeyBindingDto binding, int delta)
    {
        CancelTimerCandidateChord(resetUi: true);

        IReadOnlyList<TimerCandidateDto> list;
        try
        {
            list = await _activeTimer.GetTimerCandidatesAsync().ConfigureAwait(true);
        }
        catch
        {
            return;
        }

        if (list.Count == 0)
            return;

        int idx;
        if (_activeTimer.Snapshot.ActiveTodoId is null)
            idx = delta > 0 ? 0 : list.Count - 1;
        else
        {
            var baseIdx = FindTimerCandidateIndex(list, _activeTimer.Snapshot.ActiveTodoId);
            idx = (baseIdx + delta + list.Count) % list.Count;
        }

        var id = list[idx].Id;
        if (id != _activeTimer.Snapshot.ActiveTodoId)
        {
            try
            {
                await _activeTimer.SwitchToTodoAsync(id).ConfigureAwait(true);
            }
            catch
            {
                // best-effort
            }

            if (!_activeTimer.Snapshot.IsRunning)
                AppNotificationToast.Show("TodoTracer", "已切换（未自动开始计时）", "TodoTracer.ActiveTimer");
        }

        var releaseMods = binding.Modifiers;
        var releaseVk = binding.VirtualKey;
        if (HotkeyBindingHelpers.HasDistinctBackgroundHotkey(binding))
        {
            releaseMods = binding.BackgroundModifiers!.Value;
            releaseVk = binding.BackgroundVirtualKey!.Value;
        }

        HotkeyRecordingPhysicalModifiers.ReleaseStuckKeysAfterHotkey(releaseMods, releaseVk);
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

        if (tag == "resident")
        {
            if (_residentNavTagBoardId != Guid.Empty)
                NavigateToTagBoard(_residentNavTagBoardId);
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
        AbortNavCustomTagReorderUiState(discardSidebarOrderDirty: true);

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

        var residentDto = tags.FirstOrDefault(t => t.Kind == TagKind.Resident);
        _residentNavTagBoardId = residentDto?.Id ?? Guid.Empty;
        if (residentDto is not null)
            ResidentNavItem.Content = residentDto.DisplayName;

        var commands = _host.GetRequiredService<ITodoCommandService>();
        foreach (var dto in tags
                     .Where(t => t.Kind == TagKind.Custom)
                     .OrderBy(t => t.NavSidebarOrder)
                     .ThenBy(t => t.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new NavigationViewItem
            {
                Content = dto.DisplayName,
                Tag = $"{NavTagIdPrefix}{dto.Id:D}"
            };
            item.Icon = new SymbolIcon { Symbol = Symbol.Tag };
            ToolTipService.SetToolTip(item, "上下拖动可调顺序 · 右键删除");

            WireNavCustomTagReorderHandlers(item);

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

        _navCustomTagSidebarOrderDirty = false;
        RestoreNavSelection(prevTag);
    }

    private void WireNavCustomTagReorderHandlers(NavigationViewItem item)
    {
        item.PointerPressed += OnNavCustomTagPointerPressed;
        item.PointerMoved += OnNavCustomTagPointerMoved;
        item.PointerReleased += OnNavCustomTagPointerReleased;
        item.PointerCaptureLost += OnNavCustomTagPointerCaptureLost;
    }

    private static bool TryParseNavCustomTagId(object? navTagObj, out Guid tagId)
    {
        tagId = default;
        return navTagObj is string s
            && s.StartsWith(NavTagIdPrefix, StringComparison.Ordinal)
            && Guid.TryParse(s.AsSpan(NavTagIdPrefix.Length), out tagId);
    }

    private bool TryGetNavCustomTagMenuIndices(out int firstIndex, out int lastIndexInclusive)
    {
        firstIndex = lastIndexInclusive = -1;
        var items = RootNavigation.MenuItems;
        var allTagsIdx = -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], AllTagsNavItem))
            {
                allTagsIdx = i;
                break;
            }
        }

        if (allTagsIdx <= 0)
            return false;

        for (var i = allTagsIdx - 1; i >= 0; i--)
        {
            if (items[i] is NavigationViewItem nvi && TryParseNavCustomTagId(nvi.Tag, out _))
            {
                if (lastIndexInclusive < 0)
                    lastIndexInclusive = i;
                firstIndex = i;
            }
            else if (lastIndexInclusive >= 0)
            {
                break;
            }
        }

        return lastIndexInclusive >= 0 && firstIndex >= 0 && firstIndex <= lastIndexInclusive;
    }

    private void AbortNavCustomTagReorderUiState(bool discardSidebarOrderDirty = false)
    {
        if (discardSidebarOrderDirty)
            _navCustomTagSidebarOrderDirty = false;

        try
        {
            _navTagDragVisualItem?.ReleasePointerCaptures();
        }
        catch
        {
            // best-effort
        }

        if (_navTagDragVisualItem is not null)
            _navTagDragVisualItem.Opacity = 1;

        _navTagPointerSessionActive = false;
        _navTagDragReorderActive = false;
        _navTagPressItem = null;
        _navTagDragVisualItem = null;
    }

    private void OnNavCustomTagPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not NavigationViewItem nvi)
            return;

        var props = e.GetCurrentPoint(nvi).Properties;
        if (!props.IsLeftButtonPressed || props.IsRightButtonPressed)
            return;

        if (!TryParseNavCustomTagId(nvi.Tag, out _))
            return;

        if (!TryGetNavCustomTagMenuIndices(out _, out _))
            return;

        _navTagPointerSessionActive = true;
        _navTagPointerId = e.Pointer.PointerId;
        _navTagPressPositionRootNav = e.GetCurrentPoint(RootNavigation).Position;
        _navTagPressItem = nvi;
        _navTagDragReorderActive = false;
        _navTagDragVisualItem = null;
    }

    private void OnNavCustomTagPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_navTagPointerSessionActive || !ReferenceEquals(sender, _navTagPressItem))
            return;

        if (!_navPressPointerIdMatches(e))
            return;

        var curRoot = e.GetCurrentPoint(RootNavigation).Position;
        var dx = curRoot.X - _navTagPressPositionRootNav.X;
        var dy = curRoot.Y - _navTagPressPositionRootNav.Y;

        if (!_navTagDragReorderActive)
        {
            if ((dx * dx + dy * dy) < NavCustomTagDragThresholdDips * NavCustomTagDragThresholdDips)
                return;

            if (!TryGetNavCustomTagMenuIndices(out _, out _))
                return;

            _navTagDragReorderActive = true;
            _navTagDragVisualItem = _navTagPressItem;
            _navTagDragVisualItem.Opacity = 0.82;
            _ = _navTagDragVisualItem.CapturePointer(e.Pointer);
        }

        ApplyNavCustomTagReorderFromPointerY(curRoot.Y);
        if (_navTagDragReorderActive)
            e.Handled = true;
    }

    private bool _navPressPointerIdMatches(PointerRoutedEventArgs e) =>
        _navTagPointerSessionActive && e.Pointer.PointerId == _navTagPointerId;

    private double NavCustomTagItemMidYInRootNav(NavigationViewItem nvi)
    {
        var topLeft = nvi.TransformToVisual(RootNavigation).TransformPoint(new Windows.Foundation.Point(0, 0));
        return topLeft.Y + Math.Max(nvi.ActualHeight, 1) * 0.5;
    }

    private void ApplyNavCustomTagReorderFromPointerY(double pointerYInRootNav)
    {
        if (_navTagDragVisualItem is null)
            return;

        if (!TryGetNavCustomTagMenuIndices(out var firstIdx, out var lastIdx))
            return;

        var dragIdx = RootNavigation.MenuItems.IndexOf(_navTagDragVisualItem);
        if (dragIdx < firstIdx || dragIdx > lastIdx)
            return;

        var othersIndices = new List<int>();
        for (var i = firstIdx; i <= lastIdx; i++)
        {
            if (i != dragIdx)
                othersIndices.Add(i);
        }

        var insertAmongOthers = 0;
        foreach (var idx in othersIndices)
        {
            if (RootNavigation.MenuItems[idx] is not NavigationViewItem peer)
                return;

            if (pointerYInRootNav > NavCustomTagItemMidYInRootNav(peer))
                insertAmongOthers++;
            else
                break;
        }

        var rebuilt = new List<NavigationViewItem>(othersIndices.Count + 1);
        for (var oi = 0; oi < insertAmongOthers; oi++)
        {
            if (RootNavigation.MenuItems[othersIndices[oi]] is NavigationViewItem before)
                rebuilt.Add(before);
        }

        rebuilt.Add(_navTagDragVisualItem);

        for (var oi = insertAmongOthers; oi < othersIndices.Count; oi++)
        {
            if (RootNavigation.MenuItems[othersIndices[oi]] is NavigationViewItem after)
                rebuilt.Add(after);
        }

        if (NavCustomTagSliceMatches(firstIdx, rebuilt))
            return;

        RewriteNavCustomTagSlice(firstIdx, rebuilt);
        _navCustomTagSidebarOrderDirty = true;
    }

    private bool NavCustomTagSliceMatches(int firstIndex, IReadOnlyList<NavigationViewItem> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            if (!ReferenceEquals(RootNavigation.MenuItems[firstIndex + i], desired[i]))
                return false;
        }

        return true;
    }

    private void RewriteNavCustomTagSlice(int firstIndex, IReadOnlyList<NavigationViewItem> nextOrder)
    {
        var menu = RootNavigation.MenuItems;
        var n = nextOrder.Count;

        for (var k = 0; k < n; k++)
            menu.RemoveAt(firstIndex);

        for (var k = 0; k < n; k++)
            menu.Insert(firstIndex + k, nextOrder[k]);
    }

    private void OnNavCustomTagPointerReleased(object sender, PointerRoutedEventArgs e) =>
        FinishNavCustomTagPointerGesture(e);

    private void OnNavCustomTagPointerCaptureLost(object sender, PointerRoutedEventArgs e) =>
        FinishNavCustomTagPointerGesture(e);

    private bool _persistingNavCustomTagOrder;

    private void FinishNavCustomTagPointerGesture(PointerRoutedEventArgs e)
    {
        if (!_navTagPointerSessionActive || e.Pointer.PointerId != _navTagPointerId)
            return;

        try
        {
            if (_navTagDragReorderActive && _navTagDragVisualItem is { } dv)
                dv.ReleasePointerCapture(e.Pointer);
        }
        catch
        {
            // CaptureLost path is expected to fail here sometimes
        }

        if (_navTagDragVisualItem is not null)
            _navTagDragVisualItem.Opacity = 1;

        var reorderUsed = _navTagDragReorderActive;
        var shouldPersistOrder = _navCustomTagSidebarOrderDirty;

        _navTagPointerSessionActive = false;
        _navTagDragReorderActive = false;
        _navTagPressItem = null;
        _navTagDragVisualItem = null;

        if (shouldPersistOrder)
            _ = PersistNavCustomTagOrderAsync();

        if (reorderUsed)
            e.Handled = true;
    }

    private async Task PersistNavCustomTagOrderAsync()
    {
        if (!_navCustomTagSidebarOrderDirty || _persistingNavCustomTagOrder)
            return;

        _persistingNavCustomTagOrder = true;

        try
        {
            if (!TryGetNavCustomTagMenuIndices(out var firstIdx, out var lastIdx))
            {
                _navCustomTagSidebarOrderDirty = false;
                return;
            }

            var ids = new List<Guid>(lastIdx - firstIdx + 1);
            for (var i = firstIdx; i <= lastIdx; i++)
            {
                if (RootNavigation.MenuItems[i] is NavigationViewItem nvi
                    && TryParseNavCustomTagId(nvi.Tag, out var id))
                {
                    ids.Add(id);
                }
            }

            if (ids.Count != lastIdx - firstIdx + 1)
                return;

            await _host.GetRequiredService<ITodoCommandService>().UpdateCustomTagsNavOrderAsync(ids);
            _navCustomTagSidebarOrderDirty = false;
        }
        catch
        {
            // UI 已为最新顺序；失败时保留 dirty 标记以便稍后重试
        }
        finally
        {
            _persistingNavCustomTagOrder = false;
        }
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
    /// 设置页保存成功后调用，按 settings.json 重新注册热键（主窗口须已激活）。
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
        ChordDebugLog(
            "H-tipEvt",
            nameof(OnTimerCandidateSwitcherTipClosed),
            "closed",
            new Dictionary<string, object?>
            {
                ["active"] = _timerCandidateChordActive,
                ["reason"] = args.Reason.ToString()
            });

        _timerCandidateTipCloseTcs?.TrySetResult();
        _timerCandidateTipCloseTcs = null;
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
        await _timerCandidateChordGate.WaitAsync().ConfigureAwait(true);
        try
        {
            var now = Environment.TickCount64;
            if (_timerCandidateChordActive
                && now - _timerCandidateChordLastStepTicks < TimerCandidateChordTabEdgeMinStepMs)
                return;

            IReadOnlyList<TimerCandidateDto> list;
            try
            {
                // 按住 Ctrl 连续 Tab：仅首次进入和弦查询候选列表，后续只切预览索引，避免列表与 ItemsSource 反复重建造成闪烁。
                if (!_timerCandidateChordActive)
                    list = await _activeTimer.GetTimerCandidatesAsync().ConfigureAwait(true);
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
                // 未在计时时：Ctrl+Tab 预览第一项，Ctrl+Shift+Tab 预览最后一项（而非从 index 0 再 +delta 跳到第二项）。
                if (_activeTimer.Snapshot.ActiveTodoId is null)
                    _timerCandidateChordPreviewIndex = delta > 0 ? 0 : list.Count - 1;
                else
                {
                    var baseIdx = FindTimerCandidateIndex(list, _activeTimer.Snapshot.ActiveTodoId);
                    _timerCandidateChordPreviewIndex = (baseIdx + delta + list.Count) % list.Count;
                }
            }
            else
                _timerCandidateChordPreviewIndex = (_timerCandidateChordPreviewIndex + delta + list.Count) % list.Count;

            _timerCandidateChordLastStepTicks = Environment.TickCount64;
            _timerCandidateChordCtrlReleasedPolls = 0;
            _timerCandidateChordPrevTabDown = HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkTab);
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

        _timerCandidateChordSuppressSelectionSync = true;
        try
        {
            TimerCandidateSwitcherListView.SelectedItem = preview;
            TimerCandidateSwitcherListView.ScrollIntoView(preview);
        }
        finally
        {
            _timerCandidateChordSuppressSelectionSync = false;
        }

        if (!TimerCandidateSwitcherTip.IsOpen)
            TimerCandidateSwitcherTip.IsOpen = true;

        _dbgChordLastApplyTicks = Environment.TickCount64;

        ChordDebugLog(
            "H-open",
            nameof(ApplyTimerCandidateChordSwitcherUi),
            "after_IsOpen_true",
            new Dictionary<string, object?>
            {
                ["previewIndex"] = previewIndex,
                ["tipNowOpen"] = TimerCandidateSwitcherTip.IsOpen
            });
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

        // 定时器首 tick 在 Interval 之后，仅靠首 tick 会推迟「已松手」的检测，TeachingTip / 列表动画易显得卡住；下一调度项先跑一轮。
        ChordDebugLog("H-disp", nameof(EnsureTimerCandidateChordPollStarted), "before_try_enqueue_poll", new Dictionary<string, object?>());

        var enqOk = _dq.TryEnqueue(ProcessTimerCandidateChordPollCore);
        ChordDebugLog(
            "H-disp",
            nameof(EnsureTimerCandidateChordPollStarted),
            "after_try_enqueue_poll",
            new Dictionary<string, object?> { ["enqueuedOk"] = enqOk });
    }

    private void StopTimerCandidateChordPoll()
    {
        if (_timerCandidateChordPoll is null)
            return;

        _timerCandidateChordPoll.Stop();
        _timerCandidateChordPoll.Tick -= OnTimerCandidateChordPollTick;
        _timerCandidateChordPoll = null;
    }

    private void OnTimerCandidateChordPollTick(DispatcherQueueTimer sender, object args) =>
        ProcessTimerCandidateChordPollCore();

    private void ProcessTimerCandidateChordPollCore()
    {
        var ctrl = HotkeyRecordingPhysicalModifiers.IsPhysicalControlDown();
        var tab = HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkTab);
        ChordDebugLog(
            "H-poll",
            nameof(ProcessTimerCandidateChordPollCore),
            "enter",
            new Dictionary<string, object?>
            {
                ["active"] = _timerCandidateChordActive,
                ["ctrlDown"] = ctrl,
                ["tabDown"] = tab,
                ["tipOpen"] = TimerCandidateSwitcherTip.IsOpen,
                ["msSinceLastApply"] = Environment.TickCount64 - _dbgChordLastApplyTicks
            });

        if (!_timerCandidateChordActive)
        {
            ChordDebugLog(
                "H-stale",
                nameof(ProcessTimerCandidateChordPollCore),
                "inactive_still_poll_tick",
                new Dictionary<string, object?> { ["tipOpen"] = TimerCandidateSwitcherTip.IsOpen });
            StopTimerCandidateChordPoll();
            return;
        }

        if (HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkEscape))
        {
            CancelTimerCandidateChord(resetUi: true);
            return;
        }

        if (ctrl)
        {
            _timerCandidateChordCtrlReleasedPolls = 0;

            // 按住 Ctrl 时监听 Tab 上升沿，支持 Ctrl+Tab+Tab+… 连切（RegisterHotKey 不保证每次 Tab 都触发）。
            if (tab && !_timerCandidateChordPrevTabDown)
            {
                _timerCandidateChordPrevTabDown = true;
                var msSinceStep = Environment.TickCount64 - _timerCandidateChordLastStepTicks;
                if (msSinceStep >= TimerCandidateChordTabEdgeMinStepMs)
                {
                    var shift = HotkeyRecordingPhysicalModifiers.IsPhysicalKeyDown(VkShift);
                    _ = OnTimerCandidateChordStepAsync(shift ? -1 : 1);
                }
            }
        }
        else
        {
            var msSinceStep = Environment.TickCount64 - _timerCandidateChordLastStepTicks;
            if (msSinceStep < TimerCandidateChordStepGraceMs)
            {
                _timerCandidateChordCtrlReleasedPolls = 0;
            }
            else
            {
                _timerCandidateChordCtrlReleasedPolls++;
                if (_timerCandidateChordCtrlReleasedPolls >= TimerCandidateChordCtrlReleasePollsRequired)
                {
                    ChordDebugLog("H-rel", nameof(ProcessTimerCandidateChordPollCore), "commit_ctrl_up", new Dictionary<string, object?>
                    {
                        ["tabStillDownHint"] = tab,
                        ["ctrlReleasedPolls"] = _timerCandidateChordCtrlReleasedPolls
                    });
                    StopTimerCandidateChordPoll();
                    _ = CommitTimerCandidateChordFromChordAsync();
                }
            }
        }

        _timerCandidateChordPrevTabDown = tab;
    }

    private void CancelTimerCandidateChord(bool resetUi)
    {
        if (!_timerCandidateChordActive)
        {
            if (resetUi)
                HideTimerSwitcherTipWithRetryEnqueue();
            return;
        }

        StopTimerCandidateChordPoll();
        _timerCandidateChordActive = false;
        _timerCandidateChordList = Array.Empty<TimerCandidateDto>();
        _timerCandidateChordCtrlReleasedPolls = 0;
        _timerCandidateChordPrevTabDown = false;

        if (resetUi)
            HideTimerSwitcherTipWithRetryEnqueue();
    }

    private void BeginTimerSwitcherTipCloseWait()
    {
        if (_timerCandidateTipCloseTcs is { Task: { IsCompleted: false } })
            return;

        _timerCandidateTipCloseTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// TeachingTip 在弹出过渡中 IsOpen getter 可能已为 false 但 Closed 未触发；日志 H-teach / post-fix 第 108–113 行。
    /// 先登记等待 Closed，同步关并 High 队列再关一次，不引入 Sleep。
    /// </summary>
    private void HideTimerSwitcherTipWithRetryEnqueue()
    {
        BeginTimerSwitcherTipCloseWait();

        TimerCandidateSwitcherTip.IsOpen = false;

        ChordDebugLog(
            "H-hide",
            nameof(HideTimerSwitcherTipWithRetryEnqueue),
            "after_sync_hide",
            new Dictionary<string, object?>
            {
                ["tipStillOpenGetter"] = TimerCandidateSwitcherTip.IsOpen,
                ["closeWaitPending"] = _timerCandidateTipCloseTcs is { Task.IsCompleted: false },
            });

        var ok = _dq.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
        {
            TimerCandidateSwitcherTip.IsOpen = false;

            ChordDebugLog(
                "H-hide",
                nameof(HideTimerSwitcherTipWithRetryEnqueue),
                "after_enqueue_high_hide",
                new Dictionary<string, object?> { ["tipStillOpenGetter"] = TimerCandidateSwitcherTip.IsOpen });
        });

        ChordDebugLog(
            "H-hide",
            nameof(HideTimerSwitcherTipWithRetryEnqueue),
            "enqueue_high_retry_scheduled",
            new Dictionary<string, object?> { ["enqueuedOk"] = ok });
    }

    private async Task EnsureTimerSwitcherTipClosedBeforeOpenAsync()
    {
        if (_timerCandidateTipCloseTcs is null && !TimerCandidateSwitcherTip.IsOpen)
            return;

        ChordDebugLog(
            "H-wait",
            nameof(EnsureTimerSwitcherTipClosedBeforeOpenAsync),
            "wait_begin",
            new Dictionary<string, object?>
            {
                ["tipOpen"] = TimerCandidateSwitcherTip.IsOpen,
                ["closeWaitPending"] = _timerCandidateTipCloseTcs is { Task.IsCompleted: false },
            });

        if (TimerCandidateSwitcherTip.IsOpen)
            HideTimerSwitcherTipWithRetryEnqueue();

        await AwaitTimerSwitcherTipClosedAsync().ConfigureAwait(true);
    }

    private async Task AwaitTimerSwitcherTipClosedAsync()
    {
        if (_timerCandidateTipCloseTcs is null && !TimerCandidateSwitcherTip.IsOpen)
            return;

        if (_timerCandidateTipCloseTcs is null)
            BeginTimerSwitcherTipCloseWait();

        var tcs = _timerCandidateTipCloseTcs;
        if (tcs is null)
            return;

        var waitTask = tcs.Task;
        var completed = await Task.WhenAny(waitTask, Task.Delay(400)).ConfigureAwait(true);
        if (completed == waitTask)
        {
            ChordDebugLog("H-wait", nameof(AwaitTimerSwitcherTipClosedAsync), "closed_received", new Dictionary<string, object?>());
            return;
        }

        ChordDebugLog(
            "H-wait",
            nameof(AwaitTimerSwitcherTipClosedAsync),
            "wait_timeout_400ms",
            new Dictionary<string, object?> { ["tipOpen"] = TimerCandidateSwitcherTip.IsOpen });

        _timerCandidateTipCloseTcs = null;
        TimerCandidateSwitcherTip.IsOpen = false;
    }

    private async Task CommitTimerCandidateChordFromChordAsync()
    {
        ChordDebugLog("H-commit", nameof(CommitTimerCandidateChordFromChordAsync), "before_gate", new Dictionary<string, object?>());
        Guid? switchTodoId = null;
        await _timerCandidateChordGate.WaitAsync().ConfigureAwait(true);
        try
        {
            ChordDebugLog(
                "H-commit",
                nameof(CommitTimerCandidateChordFromChordAsync),
                "after_gate",
                new Dictionary<string, object?>
                {
                    ["active"] = _timerCandidateChordActive,
                    ["tipOpen"] = TimerCandidateSwitcherTip.IsOpen,
                    ["listCount"] = _timerCandidateChordList.Count,
                });
            if (!_timerCandidateChordActive)
            {
                ChordDebugLog(
                    "H-commit",
                    nameof(CommitTimerCandidateChordFromChordAsync),
                    "abort_inactive_tip_close_attempt",
                    new Dictionary<string, object?> { ["tipOpen"] = TimerCandidateSwitcherTip.IsOpen });
                if (TimerCandidateSwitcherTip.IsOpen)
                    HideTimerSwitcherTipWithRetryEnqueue();
                return;
            }

            if (_timerCandidateChordList.Count == 0)
            {
                ChordDebugLog(
                    "H-commit",
                    nameof(CommitTimerCandidateChordFromChordAsync),
                    "abort_empty_before_cancel_tip",
                    new Dictionary<string, object?>());
                CancelTimerCandidateChord(resetUi: true);
                return;
            }

            StopTimerCandidateChordPoll();
            _timerCandidateChordActive = false;

            var list = _timerCandidateChordList;
            var idx = Math.Clamp(_timerCandidateChordPreviewIndex, 0, list.Count - 1);
            var id = list[idx].Id;
            _timerCandidateChordList = Array.Empty<TimerCandidateDto>();

            var sameTodoAsSnapshot = id == _activeTimer.Snapshot.ActiveTodoId;
            ChordDebugLog(
                "H-commit",
                nameof(CommitTimerCandidateChordFromChordAsync),
                "before_close_tip_main",
                new Dictionary<string, object?>
                {
                    ["previewIdx"] = idx,
                    ["sameTodo"] = sameTodoAsSnapshot,
                });

            HideTimerSwitcherTipWithRetryEnqueue();

            if (!sameTodoAsSnapshot)
                switchTodoId = id;
        }
        finally
        {
            _timerCandidateChordGate.Release();
        }

        await AwaitTimerSwitcherTipClosedAsync().ConfigureAwait(true);

        if (switchTodoId is { } todoId)
        {
            ChordDebugLog(
                "H-commit",
                nameof(CommitTimerCandidateChordFromChordAsync),
                "before_switch_todo",
                new Dictionary<string, object?> { ["todoId"] = todoId.ToString() });
            try
            {
                await _activeTimer.SwitchToTodoAsync(todoId).ConfigureAwait(true);
            }
            catch
            {
                // best-effort
            }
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
        if (Application.Current.Resources.TryGetValue("TimerCandidatePickerListViewItemStyle", out var itemStyleObj)
            && itemStyleObj is Style itemStyle)
            lv.ItemContainerStyle = itemStyle;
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
