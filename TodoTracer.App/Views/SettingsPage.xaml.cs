using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TodoTracer.Core;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;
using TodoTracer.Core.Settings;
using TodoTracer.Infrastructure.Data;
using Windows.System;
using WinRT.Interop;

namespace TodoTracer.App.Views;

public sealed partial class SettingsPage : Page
{
    private HotkeyAction? _recordingAction;
    private readonly Dictionary<HotkeyAction, HotkeyUiRow> _hotkeyRows = new();

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
    }

    private static IAppSettingsService SettingsSvc => App.CurrentHost.GetRequiredService<IAppSettingsService>();

    private async Task LoadAsync()
    {
        var s = await SettingsSvc.GetAsync();
        TodayEnabled.IsOn = s.TodayRefreshEnabled;
        TodayTime.Time = s.TodayRefreshTime.ToTimeSpan();
        CandidateMode.SelectedIndex = s.TimerCandidateMode switch
        {
            TimerCandidateMode.RecentN => 1,
            TimerCandidateMode.PinnedQueue => 2,
            _ => 0
        };

        RecentN.Value = s.RecentN;
        AutoStartSwitch.IsOn = s.AutoStartTimerOnSwitch;
        AllowCompletedSwitch.IsOn = s.AllowTimerOnCompletedTodos;

        TodayName.Text = s.TodayDisplayName;
        InboxName.Text = s.InboxDisplayName;

        RebuildHotkeyUi(s);
    }

    private void RebuildHotkeyUi(AppSettings s)
    {
        HotkeysPanel.Children.Clear();
        _hotkeyRows.Clear();
        var map = AppSettingsHotkeyResolver.GetEditorBindings(s);
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            _ = map.TryGetValue(action, out var binding);

            var grid = new Grid { ColumnSpacing = 8, MinHeight = 40 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = HotkeyLocalization.ActionDisplayName(action),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 0);

            var box = new TextBox { IsReadOnly = true, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(box, 1);

            var recordBtn = new Button { Content = "录制" };
            Grid.SetColumn(recordBtn, 2);
            recordBtn.Click += (_, _) => StartRecording(action);

            var clearBtn = new Button { Content = "清除" };
            Grid.SetColumn(clearBtn, 3);
            clearBtn.Click += (_, _) => ClearRow(action);

            grid.Children.Add(title);
            grid.Children.Add(box);
            grid.Children.Add(recordBtn);
            grid.Children.Add(clearBtn);

            HotkeysPanel.Children.Add(grid);
            _hotkeyRows[action] = new HotkeyUiRow { DisplayBox = box, Binding = binding };
            UpdateHotkeyDisplay(action);
        }
    }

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
    }

    private void UpdateHotkeyDisplay(HotkeyAction action)
    {
        var row = _hotkeyRows[action];
        row.DisplayBox.Text = row.Binding is { } b
            ? HotkeyFormatter.Format(b.Modifiers, b.VirtualKey)
            : "（未设置）";
    }

    private static bool IsVkDown(VirtualKey key)
    {
        var st = (int)InputKeyboardSource.GetKeyStateForCurrentThread(key);
        // CoreVirtualKeyStates.Down == 2
        return (st & 2) != 0;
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

        var mods = HotkeyModifiers.None;
        if (IsVkDown(VirtualKey.Control))
            mods |= HotkeyModifiers.Control;
        if (IsVkDown(VirtualKey.Shift))
            mods |= HotkeyModifiers.Shift;
        if (IsVkDown(VirtualKey.Menu))
            mods |= HotkeyModifiers.Alt;
        if (IsVkDown(VirtualKey.LeftWindows) || IsVkDown(VirtualKey.RightWindows))
            mods |= HotkeyModifiers.Win;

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
        row.Binding = new HotkeyBindingDto(prevId, action, mods, (uint)e.Key, null);
        UpdateHotkeyDisplay(action);

        _recordingAction = null;
        HotkeyRecordInfo.IsOpen = false;
        e.Handled = true;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var hotkeyList = _hotkeyRows.Values
            .Where(r => r.Binding != null)
            .Select(r => r.Binding!)
            .ToList();

        var dup = HotkeyConfigValidation.FindModifierKeyConflicts(hotkeyList);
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
        var applyResult = mgr.ApplyBindings(hotkeyList);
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

        var s = await SettingsSvc.GetAsync();
        s.TodayRefreshEnabled = TodayEnabled.IsOn;
        s.TodayRefreshTime = TimeOnly.FromTimeSpan(TodayTime.Time);
        s.TimerCandidateMode = CandidateMode.SelectedIndex switch
        {
            1 => TimerCandidateMode.RecentN,
            2 => TimerCandidateMode.PinnedQueue,
            _ => TimerCandidateMode.TodayIncomplete
        };

        var rv = RecentN.Value;
        s.RecentN = double.IsNaN(rv) ? 5 : (int)Math.Clamp(rv, 1, 100);
        s.AutoStartTimerOnSwitch = AutoStartSwitch.IsOn;
        s.AllowTimerOnCompletedTodos = AllowCompletedSwitch.IsOn;

        s.TodayDisplayName = TodayName.Text.Trim();
        s.InboxDisplayName = InboxName.Text.Trim();

        s.Hotkeys = hotkeyList;
        s.HotkeysUserCustomized = true;

        await SettingsSvc.SaveAsync(s);

        await ApplyReservedDisplayNamesAsync(s);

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
        public HotkeyBindingDto? Binding { get; set; }
    }
}
