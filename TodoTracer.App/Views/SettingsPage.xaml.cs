using System;
using System.Collections.Generic;
using System.Linq;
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
    private HotkeyAction? _recordingAction;
    private readonly Dictionary<HotkeyAction, HotkeyUiRow> _hotkeyRows = new();
    private readonly Dictionary<HotkeyAction, ComboBox> _bookmarkCombos = new();
    private bool _suppressBookmarkSync;
    private bool _suppressBackgroundToggle;
    private IReadOnlyList<BookmarkTodoPick> _bookmarkPickItems = Array.Empty<BookmarkTodoPick>();

    public SettingsPage()
    {
        InitializeComponent();
        /* tunnel + handledEventsToo：焦点在 ScrollViewer/按钮等子控件时仍能录制，且与 RegisterHotKey 的 VK 对齐 */
        AddHandler(UIElement.PreviewKeyDownEvent, (KeyEventHandler)OnPagePreviewKeyDown, true);
        Loaded += (_, _) => _ = LoadAsync();
    }

    private static IAppSettingsService SettingsSvc => App.CurrentHost.GetRequiredService<IAppSettingsService>();

    private async Task LoadAsync()
    {
        var s = await SettingsSvc.GetAsync();
        TodayEnabled.IsOn = s.TodayRefreshEnabled;
        TodayTime.Time = s.TodayRefreshTime.ToTimeSpan();
        AutoStartSwitch.IsOn = s.AutoStartTimerOnSwitch;
        AllowCompletedSwitch.IsOn = s.AllowTimerOnCompletedTodos;

        TodayName.Text = s.TodayDisplayName;
        InboxName.Text = s.InboxDisplayName;

        await LoadBookmarkPickListAsync();
        await AppendMissingBookmarkTargetsFromSettingsAsync(s);
        RebuildHotkeyUi(s);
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
            var today = await q.QueryTodayAsync();
            var inbox = await q.QueryInboxAsync();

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
            var grid = new Grid { ColumnSpacing = 8, MinHeight = 40 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = isBookmark ? new GridLength(1, GridUnitType.Star) : new GridLength(0)
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = HotkeyLocalization.ActionDisplayName(action),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 0);

            var bookmarkCombo = new ComboBox
            {
                ItemsSource = _bookmarkPickItems,
                DisplayMemberPath = nameof(BookmarkTodoPick.Title),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(bookmarkCombo, 1);
            if (!isBookmark)
                bookmarkCombo.Visibility = Visibility.Collapsed;

            bookmarkCombo.SelectionChanged += (_, _) =>
            {
                if (_suppressBookmarkSync || !isBookmark)
                    return;
                ApplyBookmarkPickFromCombo(action);
            };

            if (isBookmark)
                _bookmarkCombos[action] = bookmarkCombo;

            var box = new TextBox { IsReadOnly = true, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(box, 2);

            var bgToggle = new ToggleSwitch
            {
                Header = "后台触发",
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTipService.SetToolTip(
                bgToggle,
                "开启后，即使 TodoTracer 在后台也会响应此快捷键；关闭则仅当本应用处于前台（含其控件获得焦点）时触发。");
            Grid.SetColumn(bgToggle, 3);
            bgToggle.Toggled += (_, _) => OnAllowBackgroundToggled(action, bgToggle);

            var recordBtn = new Button { Content = "录制" };
            Grid.SetColumn(recordBtn, 4);
            recordBtn.Click += (_, _) => StartRecording(action);

            var clearBtn = new Button { Content = "清除" };
            Grid.SetColumn(clearBtn, 5);
            clearBtn.Click += (_, _) => ClearRow(action);

            grid.Children.Add(title);
            grid.Children.Add(bookmarkCombo);
            grid.Children.Add(box);
            grid.Children.Add(bgToggle);
            grid.Children.Add(recordBtn);
            grid.Children.Add(clearBtn);

            HotkeysPanel.Children.Add(grid);
            _hotkeyRows[action] = new HotkeyUiRow
            {
                DisplayBox = box,
                AllowBackgroundToggle = bgToggle,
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
        row.Binding = new HotkeyBindingDto(id, action, mods, vk, quick, todoId, allowBg);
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

    private void StartRecording(HotkeyAction action)
    {
        _recordingAction = action;
        HotkeyRecordInfo.Severity = InfoBarSeverity.Informational;
        HotkeyRecordInfo.Title = "录制中";
        HotkeyRecordInfo.Message =
            $"请按下组合键为「{HotkeyLocalization.ActionDisplayName(action)}」录制（Esc 取消；需含 Ctrl / Shift / Alt / Win 之一）。";
        HotkeyRecordInfo.IsOpen = true;
        _ = Focus(FocusState.Programmatic);
    }

    private void ClearRow(HotkeyAction action)
    {
        _hotkeyRows[action].Binding = null;
        UpdateHotkeyDisplay(action);
        if (HotkeyActions.IsTimerBookmark(action))
            SyncBookmarkComboFromBinding(action);
    }

    private void UpdateHotkeyDisplay(HotkeyAction action)
    {
        var row = _hotkeyRows[action];
        row.DisplayBox.Text = row.Binding is { } b && HotkeyBindingHelpers.IsRegisterable(b)
            ? HotkeyFormatter.Format(b.Modifiers, b.VirtualKey)
            : "（未设置）";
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
    }

    private void OnPagePreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_recordingAction is not HotkeyAction action)
            return;

        if (e.Key == VirtualKey.Escape)
        {
            _recordingAction = null;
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

        var row = _hotkeyRows[action];
        var prevId = row.Binding?.Id ?? Guid.NewGuid();
        var prev = row.Binding;
        var quick = prev?.QuickCreateProfileId;
        var targetTodo = HotkeyActions.IsTimerBookmark(action) ? prev?.TargetTodoId : null;
        var allowBg = prev?.AllowBackground;
        row.Binding = new HotkeyBindingDto(
            prevId,
            action,
            mods,
            HotkeyRecordingWinUiVirtualKey.ToRegisterVirtualKey(e.Key),
            quick,
            targetTodo,
            allowBg);
        UpdateHotkeyDisplay(action);

        _recordingAction = null;
        HotkeyRecordInfo.IsOpen = false;
        e.Handled = true;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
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
                applyResult.Failures.Select(f =>
                    $"• {HotkeyLocalization.ActionDisplayName(f.Binding.Action)}：" +
                    $"{HotkeyFormatter.Format(f.Binding.Modifiers, f.Binding.VirtualKey)} — {HotkeyWin32Error.Describe(f.Win32ErrorCode)}"));

            await ShowMessageAsync(
                "无法注册快捷键",
                "下列组合无法被系统接受（可能是与其他软件冲突）。当前仍保留修改前的快捷键配置：" + Environment.NewLine + Environment.NewLine + msg);

            return;
        }

        existing.TodayRefreshEnabled = TodayEnabled.IsOn;
        existing.TodayRefreshTime = TimeOnly.FromTimeSpan(TodayTime.Time);
        existing.AutoStartTimerOnSwitch = AutoStartSwitch.IsOn;
        existing.AllowTimerOnCompletedTodos = AllowCompletedSwitch.IsOn;

        existing.TodayDisplayName = TodayName.Text.Trim();
        existing.InboxDisplayName = InboxName.Text.Trim();

        existing.Hotkeys = mergedHotkeys;
        existing.HotkeysUserCustomized = true;

        await SettingsSvc.SaveAsync(existing);

        await ApplyReservedDisplayNamesAsync(existing);

        await mw.RefreshHotkeysFromSettingsAsync();

        await ShowMessageAsync("已保存", "设置已写入本地数据库；全局快捷键已生效。");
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
        today.DisplayName = string.IsNullOrWhiteSpace(s.TodayDisplayName) ? today.DisplayName : s.TodayDisplayName.Trim();
        inbox.DisplayName = string.IsNullOrWhiteSpace(s.InboxDisplayName) ? inbox.DisplayName : s.InboxDisplayName.Trim();
        await db.SaveChangesAsync();
    }

    private sealed class HotkeyUiRow
    {
        public required TextBox DisplayBox { get; init; }
        public required ToggleSwitch AllowBackgroundToggle { get; init; }
        public HotkeyBindingDto? Binding { get; set; }
    }
}
