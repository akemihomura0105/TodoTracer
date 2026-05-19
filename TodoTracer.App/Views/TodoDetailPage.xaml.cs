using Microsoft.Extensions.DependencyInjection;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Views;

public sealed partial class TodoDetailPage : Page
{
    private Guid _todoId;

    private static ITodoQueryService Queries => App.CurrentHost.GetRequiredService<ITodoQueryService>();
    private static ITodoCommandService Commands => App.CurrentHost.GetRequiredService<ITodoCommandService>();
    private static IActiveTimerService Timer => App.CurrentHost.GetRequiredService<IActiveTimerService>();
    private static ITimeSegmentRepository Segments => App.CurrentHost.GetRequiredService<ITimeSegmentRepository>();

    public TodoDetailPage()
    {
        InitializeComponent();
        Timer.StateChanged += (_, _) => _ = DispatcherQueue.TryEnqueue(RenderTimer);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is Guid id)
            _todoId = id;

        await LoadAsync();
        RenderTimer();
    }

    private async Task LoadAsync()
    {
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

        await LoadSegmentsAsync();
    }

    private async Task LoadSegmentsAsync()
    {
        var segs = await Segments.GetSegmentsForTodoAsync(_todoId);
        SegmentsList.ItemsSource = segs
            .Select(s =>
                $"{UtcDateTimeDisplay.FormatIsoSeconds(s.StartedAtUtc)} → {(s.EndedAtUtc is { } e ? UtcDateTimeDisplay.FormatIsoSeconds(e) : "进行中")}")
            .ToList();
    }

    private void RenderTimer()
    {
        var snap = Timer.Snapshot;
        TimerState.Text = snap.IsRunning && snap.SegmentStartedAtUtc is { } segStart
            ? $"运行中：{snap.ActiveTodoTitle}（开始 UTC {UtcDateTimeDisplay.FormatIsoSeconds(segStart)}）"
            : "未运行";
    }

    private void OnBack(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
            Frame.GoBack();
    }

    private async void OnSave(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await Commands.UpdateTodoAsync(
            _todoId,
            TitleBox.Text,
            string.IsNullOrWhiteSpace(DescBox.Text) ? null : DescBox.Text,
            DuePicker.Date.Date,
            null);

        await Commands.SetCompletedAsync(_todoId, CompletedToggle.IsChecked == true);
        await Commands.SetArchivedAsync(_todoId, ArchivedToggle.IsChecked == true);
        await LoadAsync();
    }

    private async void OnDelete(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await Commands.DeleteTodoAsync(_todoId);
        OnBack(sender, e);
    }

    private async void OnAddTag(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var tags = (await Queries.GetTagsAsync()).Where(t => t.Kind != TagKind.FallbackInbox).ToList();
        var picker = new ComboBox { ItemsSource = tags, DisplayMemberPath = "DisplayName", MinWidth = 320 };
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
        await LoadAsync();
    }

    private async void OnRemoveTag(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var detail = await Queries.GetTodoAsync(_todoId);
        if (detail is null)
            return;

        var tags = await Queries.GetTagsAsync();
        var map = tags.Where(t => detail.TagIds.Contains(t.Id)).ToList();
        var picker = new ComboBox { ItemsSource = map, DisplayMemberPath = "DisplayName", MinWidth = 320 };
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
        await LoadAsync();
    }

    private async void OnStart(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        try
        {
            await Timer.StartForTodoAsync(_todoId);
            await LoadSegmentsAsync();
            RenderTimer();
        }
        catch (Exception ex)
        {
            await new ContentDialog
            {
                Title = "无法开始计时",
                Content = ex.Message,
                CloseButtonText = "好的",
                XamlRoot = XamlRoot
            }.ShowAsync();
        }
    }

    private async void OnStop(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await Timer.StopAsync();
        await LoadSegmentsAsync();
        RenderTimer();
    }

    private async void OnToggle(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await Timer.ToggleAsync();
        await LoadSegmentsAsync();
        RenderTimer();
    }

    private async void OnNext(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await Timer.NextCandidateAsync();
        await LoadSegmentsAsync();
        RenderTimer();
    }

    private async void OnPrev(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await Timer.PreviousCandidateAsync();
        await LoadSegmentsAsync();
        RenderTimer();
    }
}
