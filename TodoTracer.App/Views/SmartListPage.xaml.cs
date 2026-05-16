using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using TodoTracer.App.Controls;
using TodoTracer.App.Hosting;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Views;

public sealed partial class SmartListPage : Page, IQuickAddFocusTarget
{
    /// <summary>当前智能列表 Id（导航参数）。</summary>
    public Guid BoardSmartListId => _smartListId;

    private Guid _smartListId;
    private string _listName = "智能列表";
    private IReadOnlyList<Guid> _quickAddTagIds = Array.Empty<Guid>();

    public SmartListPage()
    {
        InitializeComponent();
        CompletedExpander.RegisterPropertyChangedCallback(
            Expander.IsExpandedProperty,
            (_, _) => SyncCompletedHeaderChevron());
        SyncCompletedHeaderChevron();
    }

    private static ITodoCommandService Commands => App.CurrentHost.GetRequiredService<ITodoCommandService>();
    private static ITodoQueryService Queries => App.CurrentHost.GetRequiredService<ITodoQueryService>();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is Guid id)
            _smartListId = id;

        var lists = await Queries.GetSmartListsAsync();
        var list = lists.FirstOrDefault(l => l.Id == _smartListId);
        _listName = list?.Name ?? "智能列表";
        _quickAddTagIds = list?.TagIds ?? Array.Empty<Guid>();
        TitleText.Text = _listName;
        SubtitleText.Text = DateTime.Now.ToString("M月d日，dddd", CultureInfo.GetCultureInfo("zh-CN"));
        QuickAdd.Visibility = _quickAddTagIds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var rows = await Queries.QuerySmartListAsync(_smartListId);
        ApplyRows(rows);
    }

    private void ApplyRows(IReadOnlyList<TodoSummaryDto> rows)
    {
        var vms = rows.Select(x => new TodoItemVm(x, _listName)).ToList();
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
        if (_quickAddTagIds.Count == 0)
            return;
        var tagIds = _quickAddTagIds.ToList();
        if (e.OptionalTagIds is { Count: > 0 } extras)
        {
            foreach (var id in extras)
            {
                if (!tagIds.Contains(id))
                    tagIds.Add(id);
            }
        }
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
