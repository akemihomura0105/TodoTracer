using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TodoTracer.Core;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using TodoTracer.Infrastructure.Data;
using TodoTracer.Infrastructure.Windows;
using Windows.System;
using WinRT.Interop;

namespace TodoTracer.App.Views;

public sealed partial class SettingsPage : Page
{
    private (HotkeyAction Action, bool IsBackground)? _recordingSlot;
    private readonly Dictionary<HotkeyAction, HotkeyUiRow> _hotkeyRows = new();
    private readonly Dictionary<HotkeyAction, ComboBox> _bookmarkCombos = new();
    private bool _suppressBookmarkSync;
    private bool _suppressBackgroundToggle;
    private bool _suppressAutosave;
    private IReadOnlyList<BookmarkTodoPick> _bookmarkPickItems = Array.Empty<BookmarkTodoPick>();

    private readonly SemaphoreSlim _persistDebounceLock = new(1, 1);
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _persistDebounceTimer;

    public SettingsPage()
    {
        InitializeComponent();
        /* tunnel + handledEventsToo：焦点在 ScrollViewer/按钮等子控件时仍能录制，且与 RegisterHotKey 的 VK 对齐 */
        AddHandler(UIElement.PreviewKeyDownEvent, (KeyEventHandler)OnPagePreviewKeyDown, true);
        Loaded += (_, _) => _ = LoadAsync();
        Unloaded += OnUnloaded;

        TodayEnabled.Toggled += (_, _) => SchedulePersistSettings();
        TodayTime.TimeChanged += (_, _) => SchedulePersistSettings();
        AutoStartSwitch.Toggled += (_, _) => SchedulePersistSettings();
        AllowCompletedSwitch.Toggled += (_, _) => SchedulePersistSettings();
        TodayName.TextChanged += (_, _) => SchedulePersistSettings();
        InboxName.TextChanged += (_, _) => SchedulePersistSettings();
        ResidentName.TextChanged += (_, _) => SchedulePersistSettings();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unloaded -= OnUnloaded;
        _persistDebounceTimer?.Stop();
        _ = FlushPersistAsync();
    }

    private static IAppSettingsService SettingsSvc => App.CurrentHost.GetRequiredService<IAppSettingsService>();

    private async Task LoadAsync()
    {
        _suppressAutosave = true;
        try
        {
            var s = await SettingsSvc.GetAsync();
            TodayEnabled.IsOn = s.TodayRefreshEnabled;
            TodayTime.Time = s.TodayRefreshTime.ToTimeSpan();
            AutoStartSwitch.IsOn = s.AutoStartTimerOnSwitch;
            AllowCompletedSwitch.IsOn = s.AllowTimerOnCompletedTodos;

            TodayName.Text = s.TodayDisplayName;
            InboxName.Text = s.InboxDisplayName;
            ResidentName.Text = s.ResidentDisplayName;

            await LoadBookmarkPickListAsync();
            await AppendMissingBookmarkTargetsFromSettingsAsync(s);
            RebuildHotkeyUi(s);
        }
        finally
        {
            _suppressAutosave = false;
        }
    }

    private async Task AppendMissingBookmarkTargetsFromSettingsAsync(AppSettings s)
    {
        var map = AppSettingsHotkeyResolver.GetEditorBindings(s);
        var missing = new List<Guid>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (!HotkeyActions.IsTimerBookmark(action))
                continue;
            if (!map.TryGetValue(action, out var b) || b?.TargetTodoId is not { } id)
                continue;
            if (_bookmarkPickItems.Any(p => p.Id == id))
                continue;
            missing.Add(id);
        }

        if (missing.Count == 0)
            return;

        try
        {
            var q = App.CurrentHost.GetRequiredService<ITodoQueryService>();
            var extra = new List<BookmarkTodoPick>();
            foreach (var id in missing)
            {
                var d = await q.GetTodoAsync(id);
                extra.Add(d is null
                    ? new BookmarkTodoPick(id, $"（待办已删除）{id:D}")
                    : new BookmarkTodoPick(id, $"已绑定 · {d.Title}"));
            }

            _bookmarkPickItems = _bookmarkPickItems.Concat(extra).ToList();
        }
        catch
        {
            // 忽略：下拉列表仅用于编辑，缺失项仍保存在 Binding 中
        }
    }

    private async Task LoadBookmarkPickListAsync()
    {
        try
        {
            var q = App.CurrentHost.GetRequiredService<ITodoQueryService>();
            var tags = App.CurrentHost.GetRequiredService<ITagRegistry>();
            var today = await q.QueryTodayAsync();
            var inbox = await q.QueryInboxAsync();
            var residentId = await tags.GetResidentTagIdAsync();
            var resident = await q.QueryByTagAsync(residentId);
            var residentLabel = (await q.GetTagsAsync())
                .FirstOrDefault(t => t.Kind == TagKind.Resident)?.DisplayName ?? "常驻";

            var seen = new HashSet<Guid>();
            var list = new List<BookmarkTodoPick> { new(null, "（未选择目标）") };
            foreach (var t in today)
            {
                if (!seen.Add(t.Id))
                    continue;
                list.Add(new BookmarkTodoPick(t.Id, $"今日 · {t.Title}"));
            }

            foreach (var t in inbox)
            {
                if (!seen.Add(t.Id))
                    continue;
                list.Add(new BookmarkTodoPick(t.Id, $"未完成 · {t.Title}"));
            }

            foreach (var t in resident)
            {
                if (!seen.Add(t.Id))
                    continue;
                list.Add(new BookmarkTodoPick(t.Id, $"{residentLabel} · {t.Title}"));
            }

            _bookmarkPickItems = list;
        }
        catch
        {
            _bookmarkPickItems = new[] { new BookmarkTodoPick(null, "（未选择目标）") };
        }
    }

    private void RebuildHotkeyUi(AppSettings s)
    {
        HotkeysPanel.Children.Clear();
        _hotkeyRows.Clear();
        _bookmarkCombos.Clear();
        var map = AppSettingsHotkeyResolver.GetEditorBindings(s);
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (!HotkeyActions.SupportsGlobalHotkeyConfigurable(action))
                continue;

            _ = map.TryGetValue(action, out var binding);

            var isBookmark = HotkeyActions.IsTimerBookmark(action);
            /* 书签行：若「下拉框」与「快捷键」并排共用两列 * ，窄窗口下列宽不足会把「录制/清除」裁出可视区；改为两行布局。 */
            var grid = new Grid { ColumnSpacing = 10, MinHeight = 40 };
            if (isBookmark)
                grid.RowSpacing = 8;

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = isBookmark ? new GridLength(1, GridUnitType.Star) : new GridLength(0)
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });

            if (isBookmark)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var title = new TextBlock
            {
                Text = HotkeyLocalization.ActionDisplayName(action),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 0);
            if (isBookmark)
            {
                Grid.SetRow(title, 0);
                Grid.SetRowSpan(title, 2);
            }

            var bookmarkCombo = new ComboBox
            {
                ItemsSource = _bookmarkPickItems,
                DisplayMemberPath = nameof(BookmarkTodoPick.Title),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(bookmarkCombo, 1);
            if (isBookmark)
            {
                Grid.SetRow(bookmarkCombo, 0);
                Grid.SetColumnSpan(bookmarkCombo, 2);
            }

            if (!isBookmark)
                bookmarkCombo.Visibility = Visibility.Collapsed;

            bookmarkCombo.SelectionChanged += (_, _) =>
            {
                if (_suppressBookmarkSync || !isBookmark)
                    return;
                ApplyBookmarkPickFromCombo(action);
                SchedulePersistSettings();
            };

            if (isBookmark)
                _bookmarkCombos[action] = bookmarkCombo;

            var shortcutStack = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

            var fgRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            fgRow.Children.Add(new TextBlock
            {
                Text = "前台",
                Width = 36,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.9
            });
            var fgBox = new TextBox { IsReadOnly = true, MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
            var recordFgBtn = new Button { Content = "录制" };
            recordFgBtn.Click += (_, _) => StartRecording(action, isBackground: false);
            var clearFgBtn = new Button { Content = "清除" };
            clearFgBtn.Click += (_, _) => ClearForegroundSlot(action);
            fgRow.Children.Add(fgBox);
            fgRow.Children.Add(recordFgBtn);
            fgRow.Children.Add(clearFgBtn);

            var bgRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            bgRow.Children.Add(new TextBlock
            {
                Text = "后台",
                Width = 36,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.9
            });
            var bgBox = new TextBox { IsReadOnly = true, MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
            var recordBgBtn = new Button { Content = "录制" };
            recordBgBtn.Click += (_, _) => StartRecording(action, isBackground: true);
            var clearBgBtn = new Button { Content = "清除" };
            clearBgBtn.Click += (_, _) => ClearBackgroundSlot(action);
            bgRow.Children.Add(bgBox);
            bgRow.Children.Add(recordBgBtn);
            bgRow.Children.Add(clearBgBtn);

            shortcutStack.Children.Add(fgRow);
            shortcutStack.Children.Add(bgRow);
            if (isBookmark)
            {
                Grid.SetRow(shortcutStack, 1);
                Grid.SetColumn(shortcutStack, 1);
                Grid.SetColumnSpan(shortcutStack, 2);
            }
            else
            {
                Grid.SetColumn(shortcutStack, 2);
            }

            var bgToggle = new ToggleSwitch
            {
                Header = "后台触发",
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTipService.SetToolTip(
                bgToggle,
                "开启后允许在后台使用快捷键：可只录前台组合（后台同键）、或再录「后台」专用组合（应用未聚焦时使用）。");
            Grid.SetColumn(bgToggle, 3);
            if (isBookmark)
                Grid.SetRow(bgToggle, 0);
            bgToggle.Toggled += (_, _) => OnAllowBackgroundToggled(action, bgToggle);

            grid.Children.Add(title);
            grid.Children.Add(bookmarkCombo);
            grid.Children.Add(shortcutStack);
            grid.Children.Add(bgToggle);

            var card = new Border { Child = grid };
            if (Application.Current.Resources.TryGetValue("SettingsHotkeyRowCardStyle", out var cardStyleObj)
                && cardStyleObj is Style cardStyle)
                card.Style = cardStyle;

            HotkeysPanel.Children.Add(card);
            _hotkeyRows[action] = new HotkeyUiRow
            {
                ForegroundDisplayBox = fgBox,
                BackgroundDisplayBox = bgBox,
                AllowBackgroundToggle = bgToggle,
                BackgroundHintRow = bgRow,
                BackgroundRecordButton = recordBgBtn,
                BackgroundClearButton = clearBgBtn,
                Binding = binding
            };
            UpdateHotkeyDisplay(action);

            if (isBookmark)
                SyncBookmarkComboFromBinding(action);
        }
    }

    private void ApplyBookmarkPickFromCombo(HotkeyAction action)
    {
        if (!_hotkeyRows.TryGetValue(action, out var row))
            return;
        if (!_bookmarkCombos.TryGetValue(action, out var combo))
            return;

        var pick = combo.SelectedItem as BookmarkTodoPick;
        var todoId = pick?.Id;

        var prev = row.Binding;
        var id = prev?.Id ?? Guid.NewGuid();
        var mods = prev?.Modifiers ?? HotkeyModifiers.None;
        var vk = prev?.VirtualKey ?? 0;
        var quick = prev?.QuickCreateProfileId;
        var allowBg = prev?.AllowBackground;
        var bgMods = prev?.BackgroundModifiers;
        var bgVk = prev?.BackgroundVirtualKey;
        row.Binding = new HotkeyBindingDto(id, action, mods, vk, quick, todoId, allowBg, bgMods, bgVk);
    }

    private void SyncBookmarkComboFromBinding(HotkeyAction action)
    {
        if (!_bookmarkCombos.TryGetValue(action, out var combo))
            return;
        if (!_hotkeyRows.TryGetValue(action, out var row))
            return;

        var target = row.Binding?.TargetTodoId;
        _suppressBookmarkSync = true;
        try
        {
            BookmarkTodoPick? sel = null;
            foreach (var item in _bookmarkPickItems)
            {
                if (item.Id == target)
                {
                    sel = item;
                    break;
                }
            }

            combo.SelectedItem = sel ?? _bookmarkPickItems[0];
        }
        finally
        {
            _suppressBookmarkSync = false;
        }
    }

    private sealed record BookmarkTodoPick(Guid? Id, string Title);

    private void StartRecording(HotkeyAction action, bool isBackground)
    {
        if (isBackground)
        {
            if (!_hotkeyRows.TryGetValue(action, out var r) || r.Binding is not { } pb
                                                          || !HotkeyBindingHelpers.IsRegisterable(pb))
            {
                HotkeyRecordInfo.Severity = InfoBarSeverity.Warning;
                HotkeyRecordInfo.Title = "提示";
                HotkeyRecordInfo.Message = "请先为该项录制「前台」快捷键，再录制后台专用组合。";
                HotkeyRecordInfo.IsOpen = true;
                return;
            }

            if (!HotkeyBindingHelpers.GetEffectiveAllowBackground(pb))
            {
                HotkeyRecordInfo.Severity = InfoBarSeverity.Warning;
                HotkeyRecordInfo.Title = "提示";
                HotkeyRecordInfo.Message = "请先开启「后台触发」，再录制后台组合。";
                HotkeyRecordInfo.IsOpen = true;
                return;
            }
        }

        _recordingSlot = (action, isBackground);

        /* ComboBox 下拉位于独立 Popup 视觉树中：展开时键盘 PreviewKeyDown 可能不经过本页，录制无响应。 */
        foreach (var combo in _bookmarkCombos.Values)
            combo.IsDropDownOpen = false;

        HotkeyRecordInfo.Severity = InfoBarSeverity.Informational;
        HotkeyRecordInfo.Title = "录制中";
        var place = isBackground ? "后台" : "前台";
        HotkeyRecordInfo.Message =
            $"请按下「{place}」组合键为「{HotkeyLocalization.ActionDisplayName(action)}」录制（Esc 取消；需含 Ctrl / Shift / Alt / Win 之一）。";
        HotkeyRecordInfo.IsOpen = true;

        /* Page.Focus 在部分布局/InfoBar 展开下不可靠；焦点落在行内只读框，确保隧道路由经过本页。 */
        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _ = dq.TryEnqueue(() =>
        {
            if (_recordingSlot is not { Action: var slotAction, IsBackground: var slotBg })
                return;
            if (slotAction != action || slotBg != isBackground)
                return;
            if (!_hotkeyRows.TryGetValue(action, out var row))
                return;
            var box = isBackground ? row.BackgroundDisplayBox : row.ForegroundDisplayBox;
            _ = box.Focus(FocusState.Programmatic);
        });
    }

    private void ClearForegroundSlot(HotkeyAction action)
    {
        _hotkeyRows[action].Binding = null;
        UpdateHotkeyDisplay(action);
        if (HotkeyActions.IsTimerBookmark(action))
            SyncBookmarkComboFromBinding(action);
        SchedulePersistSettings();
    }

    private void ClearBackgroundSlot(HotkeyAction action)
    {
        if (!_hotkeyRows.TryGetValue(action, out var row) || row.Binding is not { } b)
            return;

        row.Binding = b with { BackgroundModifiers = null, BackgroundVirtualKey = null };
        UpdateHotkeyDisplay(action);
        SchedulePersistSettings();
    }

    private void UpdateHotkeyDisplay(HotkeyAction action)
    {
        var row = _hotkeyRows[action];
        var b = row.Binding;
        row.ForegroundDisplayBox.Text = b is { } b0 && HotkeyBindingHelpers.IsRegisterable(b0)
            ? HotkeyFormatter.Format(b0.Modifiers, b0.VirtualKey)
            : "（未设置）";

        var allow = b is not null && HotkeyBindingHelpers.GetEffectiveAllowBackground(b);
        var subrowEnabled = b is not null && allow;
        row.BackgroundHintRow.Opacity = subrowEnabled ? 1 : 0.45;
        row.BackgroundRecordButton.IsEnabled = subrowEnabled;
        row.BackgroundClearButton.IsEnabled = subrowEnabled;

        if (b is null || !allow)
            row.BackgroundDisplayBox.Text = "—";
        else if (HotkeyBindingHelpers.HasDistinctBackgroundHotkey(b))
            row.BackgroundDisplayBox.Text =
                HotkeyFormatter.Format(b.BackgroundModifiers!.Value, b.BackgroundVirtualKey!.Value);
        else
            row.BackgroundDisplayBox.Text = "（与前台相同）";

        SyncAllowBackgroundToggle(action);
    }

    private void SyncAllowBackgroundToggle(HotkeyAction action)
    {
        if (!_hotkeyRows.TryGetValue(action, out var row))
            return;

        _suppressBackgroundToggle = true;
        try
        {
            var t = row.AllowBackgroundToggle;
            var b = row.Binding;
            if (b is null)
            {
                t.IsEnabled = false;
                t.IsOn = false;
            }
            else
            {
                t.IsEnabled = true;
                t.IsOn = HotkeyBindingHelpers.GetEffectiveAllowBackground(b);
            }
        }
        finally
        {
            _suppressBackgroundToggle = false;
        }
    }

    private void OnAllowBackgroundToggled(HotkeyAction action, ToggleSwitch toggle)
    {
        if (_suppressBackgroundToggle)
            return;
        if (!_hotkeyRows.TryGetValue(action, out var row) || row.Binding is not { } b)
            return;

        row.Binding = b with { AllowBackground = toggle.IsOn };
        UpdateHotkeyDisplay(action);
        SchedulePersistSettings();
    }

    private void OnPagePreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_recordingSlot is not { Action: var action, IsBackground: var isBackground })
            return;

        if (e.Key == VirtualKey.Escape)
        {
            _recordingSlot = null;
            HotkeyRecordInfo.IsOpen = false;
            e.Handled = true;
            return;
        }

        if (e.Key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            e.Handled = true;
            return;
        }

        // WinUI InputKeyboardSource 在 PreviewKeyDown 时修饰键状态不可靠（曾出现 Ctrl 被误记为 Win）。
        // 使用与 RegisterHotKey 一致的 Win32 异步键盘状态采样。
        var mods = HotkeyRecordingPhysicalModifiers.Snapshot();

        if (mods == HotkeyModifiers.None)
        {
            HotkeyRecordInfo.Severity = InfoBarSeverity.Warning;
            HotkeyRecordInfo.Title = "提示";
            HotkeyRecordInfo.Message = "请先按住 Ctrl、Shift、Alt 或 Win，再按主键。";
            HotkeyRecordInfo.IsOpen = true;
            e.Handled = true;
            return;
        }

        if (!_hotkeyRows.TryGetValue(action, out var row))
            return;

        if (isBackground && row.Binding is { } rb && !HotkeyBindingHelpers.GetEffectiveAllowBackground(rb))
        {
            HotkeyRecordInfo.Severity = InfoBarSeverity.Warning;
            HotkeyRecordInfo.Title = "提示";
            HotkeyRecordInfo.Message = "请先开启「后台触发」再录制后台组合。";
            HotkeyRecordInfo.IsOpen = true;
            e.Handled = true;
            return;
        }

        var prev = row.Binding;
        var prevId = prev?.Id ?? Guid.NewGuid();
        var quick = prev?.QuickCreateProfileId;
        var targetTodo = HotkeyActions.IsTimerBookmark(action) ? prev?.TargetTodoId : null;
        var allowBg = prev?.AllowBackground;
        var vk = HotkeyRecordingWinUiVirtualKey.ToRegisterVirtualKey(e.Key);

        if (!isBackground)
        {
            var bgM = prev?.BackgroundModifiers;
            var bgV = prev?.BackgroundVirtualKey;
            row.Binding = new HotkeyBindingDto(prevId, action, mods, vk, quick, targetTodo, allowBg, bgM, bgV);
        }
        else
        {
            if (prev is null || !HotkeyBindingHelpers.IsRegisterable(prev))
            {
                HotkeyRecordInfo.Severity = InfoBarSeverity.Warning;
                HotkeyRecordInfo.Title = "提示";
                HotkeyRecordInfo.Message = "请先录制前台快捷键。";
                HotkeyRecordInfo.IsOpen = true;
                e.Handled = true;
                return;
            }

            row.Binding = prev with
                { BackgroundModifiers = mods, BackgroundVirtualKey = vk, AllowBackground = true };
        }

        UpdateHotkeyDisplay(action);

        _recordingSlot = null;
        HotkeyRecordInfo.IsOpen = false;
        e.Handled = true;
        SchedulePersistSettings();
    }

    private void SchedulePersistSettings()
    {
        if (_suppressAutosave)
            return;

        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _persistDebounceTimer ??= dq.CreateTimer();
        _persistDebounceTimer.Interval = TimeSpan.FromMilliseconds(450);
        _persistDebounceTimer.IsRepeating = false;
        _persistDebounceTimer.Tick -= OnPersistDebounceTick;
        _persistDebounceTimer.Tick += OnPersistDebounceTick;
        _persistDebounceTimer.Stop();
        _persistDebounceTimer.Start();
    }

    private void OnPersistDebounceTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        _ = FlushPersistAsync();
    }

    private async Task FlushPersistAsync()
    {
        await _persistDebounceLock.WaitAsync().ConfigureAwait(true);
        try
        {
            await TryPersistSettingsCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            _ = _persistDebounceLock.Release();
        }
    }

    private async Task TryPersistSettingsCoreAsync()
    {
        if (_suppressAutosave)
            return;

        var existing = await SettingsSvc.GetAsync();

        var hotkeyList = _hotkeyRows.Values
            .Where(r => r.Binding != null)
            .Select(r => r.Binding!)
            .ToList();

        var preserved = existing.Hotkeys
            .Where(b => !HotkeyActions.SupportsGlobalHotkeyConfigurable(b.Action))
            .ToList();
        var mergedHotkeys = hotkeyList.Concat(preserved).ToList();

        var dup = HotkeyConfigValidation.FindModifierKeyConflicts(mergedHotkeys);
        if (dup.Count > 0)
        {
            await ShowMessageAsync("快捷键冲突", string.Join(Environment.NewLine, dup));
            return;
        }

        var mw = App.MainWindowInstance;
        if (mw == null)
        {
            await ShowMessageAsync("快捷键", "未找到主窗口，无法应用全局快捷键。");
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(mw);
        if (hwnd == 0)
        {
            await ShowMessageAsync("快捷键", "主窗口尚未就绪，请稍后重试。");
            return;
        }

        var mgr = App.CurrentHost.GetRequiredService<IGlobalHotkeyManager>();
        var applyResult = mgr.ApplyBindings(mergedHotkeys);
        if (!applyResult.Ok)
        {
            var msg = string.Join(
                Environment.NewLine,
                applyResult.Failures.Select(HotkeyFormatter.FormatRegistrationFailureLine));

            await ShowMessageAsync(
                "无法注册快捷键",
                "下列组合无法被系统接受（可能是与其他软件冲突）。已保留修改前的已注册快捷键：" + Environment.NewLine + Environment.NewLine + msg);

            return;
        }

        existing.TodayRefreshEnabled = TodayEnabled.IsOn;
        existing.TodayRefreshTime = TimeOnly.FromTimeSpan(TodayTime.Time);
        existing.AutoStartTimerOnSwitch = AutoStartSwitch.IsOn;
        existing.AllowTimerOnCompletedTodos = AllowCompletedSwitch.IsOn;

        existing.TodayDisplayName = TodayName.Text.Trim();
        existing.InboxDisplayName = InboxName.Text.Trim();
        existing.ResidentDisplayName = ResidentName.Text.Trim();

        existing.Hotkeys = mergedHotkeys;
        existing.HotkeysUserCustomized = true;

        await SettingsSvc.SaveAsync(existing);

        await ApplyReservedDisplayNamesAsync(existing);

        await mw.RefreshNavigationTagsAsync();

        await mw.RefreshHotkeysFromSettingsAsync();
    }

    private async Task ShowMessageAsync(string title, string content)
    {
        var dlg = new ContentDialog
        {
            Title = title,
            Content = content,
            CloseButtonText = "好的",
            XamlRoot = XamlRoot
        };
        _ = await dlg.ShowAsync();
    }

    private static async Task ApplyReservedDisplayNamesAsync(AppSettings s)
    {
        var factory = App.CurrentHost.GetRequiredService<IDbContextFactory<TodoTracerDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var today = await db.Tags.SingleAsync(x => x.Kind == TagKind.Today);
        var inbox = await db.Tags.SingleAsync(x => x.Kind == TagKind.FallbackInbox);
        var resident = await db.Tags.SingleAsync(x => x.Kind == TagKind.Resident);
        today.DisplayName = string.IsNullOrWhiteSpace(s.TodayDisplayName) ? today.DisplayName : s.TodayDisplayName.Trim();
        inbox.DisplayName = string.IsNullOrWhiteSpace(s.InboxDisplayName) ? inbox.DisplayName : s.InboxDisplayName.Trim();
        resident.DisplayName = string.IsNullOrWhiteSpace(s.ResidentDisplayName) ? resident.DisplayName : s.ResidentDisplayName.Trim();
        await db.SaveChangesAsync();
    }

    private sealed class HotkeyUiRow
    {
        public required TextBox ForegroundDisplayBox { get; init; }
        public required TextBox BackgroundDisplayBox { get; init; }
        public required ToggleSwitch AllowBackgroundToggle { get; init; }
        public required StackPanel BackgroundHintRow { get; init; }
        public required Button BackgroundRecordButton { get; init; }
        public required Button BackgroundClearButton { get; init; }
        public HotkeyBindingDto? Binding { get; set; }
    }
}
