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

public sealed partial class TagBoardPage : Page, IQuickAddFocusTarget
{
    /// <summary>当前看板对应的标签 Id（导航参数）。</summary>
    public Guid BoardTagId => _tagId;

    private Guid _tagId;
    private string _listTitle = "标签";

    public TagBoardPage()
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
            _tagId = id;

        var tags = await Queries.GetTagsAsync();
        var tag = tags.FirstOrDefault(t => t.Id == _tagId);
        _listTitle = tag?.DisplayName ?? "标签";
        TitleText.Text = _listTitle;
        SubtitleText.Text = DateTime.Now.ToString("M月d日，dddd", CultureInfo.GetCultureInfo("zh-CN"));
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var rows = await Queries.QueryByTagAsync(_tagId);
        ApplyRows(rows);
    }

    private void ApplyRows(IReadOnlyList<TodoSummaryDto> rows)
    {
        var vms = rows.Select(x => new TodoItemVm(x, _listTitle)).ToList();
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
        var tagIds = new List<Guid> { _tagId };
        if (e.OptionalTagIds is { Count: > 0 } extras)
        {
            foreach (var id in extras)
            {
                if (id != _tagId && !tagIds.Contains(id))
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
