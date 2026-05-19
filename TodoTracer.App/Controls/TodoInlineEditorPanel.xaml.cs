using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using TodoTracer.App.Hosting;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Models;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Controls;

public sealed partial class TodoInlineEditorPanel : UserControl
{
    private Guid _todoId;

    private static ITodoQueryService Queries => App.CurrentHost.GetRequiredService<ITodoQueryService>();
    private static ITodoCommandService Commands => App.CurrentHost.GetRequiredService<ITodoCommandService>();
    private static IActiveTimerService Timer => App.CurrentHost.GetRequiredService<IActiveTimerService>();
    private static ITimeSegmentRepository SegmentsRepo => App.CurrentHost.GetRequiredService<ITimeSegmentRepository>();

    public TodoInlineEditorPanel()
    {
        InitializeComponent();
        Timer.StateChanged += OnTimerStateChanged;
        Unloaded += (_, _) => Timer.StateChanged -= OnTimerStateChanged;
    }

    private void OnTimerStateChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(TimingRefreshEnqueue);

    private async void TimingRefreshEnqueue() => await LoadTimingSectionsAsync();
    /// <remarks>与 <see cref="Views.TodoDetailPage.LoadSegmentsAsync"/> 相同的时间片段格式化。</remarks>
    private static string FormatSegmentLine(TimeSegment s) =>
        $"{UtcDateTimeDisplay.FormatIsoSeconds(s.StartedAtUtc)} → {(s.EndedAtUtc is { } e ? UtcDateTimeDisplay.FormatIsoSeconds(e) : "进行中")}";

    /// <remarks>与 <see cref="Views.StatisticsPage"/> 中行时长的格式化一致。</remarks>
    private static string FormatDurationStat(TimeSpan total) =>
        $"{(int)total.TotalHours:00}:{total.Minutes:00}:{total.Seconds:00}";

    private static TimeSpan SumSegmentDurations(IReadOnlyList<TimeSegment> segs)
    {
        var nowUtc = DateTime.UtcNow;
        TimeSpan sum = TimeSpan.Zero;
        foreach (var s in segs)
        {
            var end = s.EndedAtUtc ?? nowUtc;
            var d = end - s.StartedAtUtc;
            if (d > TimeSpan.Zero)
                sum += d;
        }

        return sum;
    }

    public event EventHandler? TodoDataChanged;

    public event EventHandler? RequestClose;

    public async Task LoadAsync(Guid todoId)
    {
        _todoId = todoId;
        var todo = await Queries.GetTodoAsync(_todoId);
        if (todo is null)
            return;

        TitleBox.Text = todo.Title;
        DescBox.Text = todo.Description ?? string.Empty;
        DuePicker.Date = todo.DueDate is { } d ? new DateTimeOffset(d) : DateTimeOffset.Now;
        CompletedToggle.IsChecked = todo.IsCompleted;
        ArchivedToggle.IsChecked = todo.IsArchived;

        var tags = await Queries.GetTagsAsync();
        var names = tags.Where(t => todo.TagIds.Contains(t.Id)).Select(t => t.DisplayName).ToList();
        TagChips.ItemsSource = names;

        await LoadTimingSectionsAsync();
    }

    private async Task LoadTimingSectionsAsync()
    {
        if (_todoId == Guid.Empty)
            return;

        RenderInlineTimer(Timer.Snapshot);

        var segs = await SegmentsRepo.GetSegmentsForTodoAsync(_todoId);
        var total = SumSegmentDurations(segs);
        InlineTimerTotalLine.Text =
            $"累计计时：{FormatDurationStat(total)}（{segs.Count} 段）";

        InlineSegmentsList.ItemsSource = segs
            .Select(FormatSegmentLine)
            .ToList();
    }

    /// <remarks>与 <see cref="Views.TodoDetailPage.RenderTimer"/> 同步为同一套运行时状态文案。</remarks>
    private void RenderInlineTimer(TimerStateDto snap)
    {
        InlineTimerStatus.Text = snap.IsRunning && snap.SegmentStartedAtUtc is { } segStart
            ? $"运行中：{snap.ActiveTodoTitle ?? "—"}（开始 UTC {UtcDateTimeDisplay.FormatIsoSeconds(segStart)}）"
            : "未运行";
    }

    private void RaiseDataChanged()
    {
        TodoDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnClose(object sender, RoutedEventArgs e) => RequestClose?.Invoke(this, EventArgs.Empty);

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        await Commands.UpdateTodoAsync(
            _todoId,
            TitleBox.Text,
            string.IsNullOrWhiteSpace(DescBox.Text) ? null : DescBox.Text,
            DuePicker.Date.Date,
            null);

        await Commands.SetCompletedAsync(_todoId, CompletedToggle.IsChecked == true);
        await Commands.SetArchivedAsync(_todoId, ArchivedToggle.IsChecked == true);
        await LoadAsync(_todoId);
        RaiseDataChanged();
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        await Commands.DeleteTodoAsync(_todoId);
        RaiseDataChanged();
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    private async void OnAddTag(object sender, RoutedEventArgs e)
    {
        var tags = (await Queries.GetTagsAsync()).Where(t => t.Kind != TagKind.FallbackInbox).ToList();
        var picker = new ComboBox { ItemsSource = tags, DisplayMemberPath = "DisplayName", MinWidth = 280 };
        var dlg = new ContentDialog
        {
            Title = "选择要添加的标签",
            PrimaryButtonText = "添加",
            CloseButtonText = "取消",
            Content = picker,
            XamlRoot = XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        if (picker.SelectedItem is not TagDto dto)
            return;

        await Commands.AddTagToTodoAsync(_todoId, dto.Id);
        await LoadAsync(_todoId);
        RaiseDataChanged();
    }

    private async void OnRemoveTag(object sender, RoutedEventArgs e)
    {
        var detail = await Queries.GetTodoAsync(_todoId);
        if (detail is null)
            return;

        var tags = await Queries.GetTagsAsync();
        var map = tags.Where(t => detail.TagIds.Contains(t.Id)).ToList();
        var picker = new ComboBox { ItemsSource = map, DisplayMemberPath = "DisplayName", MinWidth = 280 };
        var dlg = new ContentDialog
        {
            Title = "选择要移除的标签",
            PrimaryButtonText = "移除",
            CloseButtonText = "取消",
            Content = picker,
            XamlRoot = XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        if (picker.SelectedItem is not TagDto dto)
            return;

        await Commands.RemoveTagFromTodoAsync(_todoId, dto.Id);
        await LoadAsync(_todoId);
        RaiseDataChanged();
    }
}
