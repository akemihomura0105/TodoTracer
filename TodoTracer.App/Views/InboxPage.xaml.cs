using System.Globalization;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using TodoTracer.App.Controls;
using TodoTracer.App.Hosting;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Views;

public sealed partial class InboxPage : Page, IQuickAddFocusTarget
{
    private const string ListContext = "未完成";

    public InboxPage()
    {
        InitializeComponent();
        CompletedExpander.RegisterPropertyChangedCallback(
            Expander.IsExpandedProperty,
            (_, _) => SyncCompletedHeaderChevron());
        SyncCompletedHeaderChevron();
        Loaded += (_, _) => _ = LoadAsync();
    }

    private static ITodoCommandService Commands => App.CurrentHost.GetRequiredService<ITodoCommandService>();
    private static ITodoQueryService Queries => App.CurrentHost.GetRequiredService<ITodoQueryService>();

    private async Task LoadAsync()
    {
        SubtitleText.Text = DateTime.Now.ToString("M月d日，dddd", CultureInfo.GetCultureInfo("zh-CN"));
        var rows = await Queries.QueryInboxAsync();
        ApplyRows(rows);
    }

    private void ApplyRows(IReadOnlyList<TodoSummaryDto> rows)
    {
        var vms = rows.Select(x => new TodoItemVm(x, ListContext)).ToList();
        ActiveList.ItemsSource = vms.Where(x => !x.IsCompleted).ToList();
        var done = vms.Where(x => x.IsCompleted).ToList();
        CompletedList.ItemsSource = done;
        CompletedHeaderText.Text = $"已完成 {done.Count}";
        CompletedExpander.Visibility = done.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SyncCompletedHeaderChevron()
    {
        var angle = CompletedExpander.IsExpanded ? 0d : -90d;
        if (CompletedHeaderChevron.RenderTransform is RotateTransform rt)
            rt.Angle = angle;
        else
            CompletedHeaderChevron.RenderTransform = new RotateTransform { Angle = angle };
    }

    private async void OnTaskRowCompleteChanged(object sender, TodoItemVm e) => await LoadAsync();

    private async void OnTaskRowTodoMutated(object sender, object e) => await LoadAsync();

    private async void OnQuickAddSubmit(object sender, QuickAddSubmittedEventArgs e)
    {
        IReadOnlyList<Guid>? tagIds = e.OptionalTagIds is { Count: > 0 } ids ? ids : null;
        _ = await Commands.CreateTodoAsync(e.Title, null, tagIds);
        await LoadAsync();
    }

    public bool TryFocusQuickAdd()
    {
        if (QuickAdd.Visibility != Visibility.Visible)
            return false;
        QuickAdd.FocusInput();
        return true;
    }
}
