using System.Collections.Generic;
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

public sealed partial class TodayPage : Page, IQuickAddFocusTarget
{
    private const string ListContext = "今日";

    public TodayPage()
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
    private static ITagRegistry Tags => App.CurrentHost.GetRequiredService<ITagRegistry>();

    private async Task LoadAsync()
    {
        SubtitleText.Text = DateTime.Now.ToString("M月d日，dddd", CultureInfo.GetCultureInfo("zh-CN"));
        var rows = await Queries.QueryTodayAsync();
        ApplyRows(rows);

        var others = await Queries.QueryIncompleteExcludingTodayAsync();
        var cands = others.Select(x => new TodoItemVm(x, "点击加入今日")).ToList();
        CandidateList.ItemsSource = cands;
        CandidateEmptyHint.Visibility = cands.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
        var todayId = await Tags.GetTodayTagIdAsync();
        var tagIds = new List<Guid> { todayId };
        if (e.OptionalTagIds is { Count: > 0 } extras)
        {
            foreach (var id in extras)
            {
                if (id != todayId && !tagIds.Contains(id))
                    tagIds.Add(id);
            }
        }
        _ = await Commands.CreateTodoAsync(e.Title, null, tagIds);
        await LoadAsync();
    }

    private async void OnCandidateItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TodoItemVm vm)
            return;

        var todayId = await Tags.GetTodayTagIdAsync();
        await Commands.AddTagToTodoAsync(vm.Id, todayId);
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
