using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Views;

public sealed partial class TagsHubPage : Page
{
    private readonly List<HubRowVm> _rows = new();

    public TagsHubPage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
    }

    private static ITodoQueryService Queries => App.CurrentHost.GetRequiredService<ITodoQueryService>();
    private static ITodoCommandService Commands => App.CurrentHost.GetRequiredService<ITodoCommandService>();

    private async Task LoadAsync()
    {
        _rows.Clear();
        foreach (var t in await Queries.GetTagsAsync())
            _rows.Add(new HubRowVm($"标签 · {t.DisplayName}", $"{t.TodoCount} 项", HubKind.Tag, t.Id, t.Kind));

        foreach (var s in await Queries.GetSmartListsAsync())
        {
            var mode = s.CombineMode == SmartListCombineMode.And ? "AND" : "OR";
            _rows.Add(new HubRowVm($"智能 · {s.Name}", mode, HubKind.Smart, s.Id));
        }

        List.ItemsSource = _rows.ToList();

        if (App.MainWindowInstance is { } mw)
            await mw.RefreshNavigationTagsAsync();
    }

    private async void OnAddTag(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var box = new TextBox { PlaceholderText = "标签名", MinWidth = 260 };
        var dlg = new ContentDialog
        {
            Title = "新建标签",
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            Content = box,
            XamlRoot = XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        if (string.IsNullOrWhiteSpace(box.Text))
            return;

        _ = await Commands.CreateCustomTagAsync(box.Text.Trim());
        await LoadAsync();
    }

    private async void OnAddSmartList(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var dlg = new SmartListEditorDialog(await Queries.GetTagsAsync());
        dlg.XamlRoot = XamlRoot;
        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        _ = await Commands.CreateSmartListAsync(dlg.ListName, dlg.CombineMode, dlg.SelectedTagIds);
        await LoadAsync();
    }

    private async void OnRefresh(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await LoadAsync();

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not HubRowVm row || App.MainWindowInstance is not { } mw)
            return;

        if (row.Kind == HubKind.Tag)
            mw.NavigateToTagBoard(row.Id);
        else
            mw.NavigateToSmartList(row.Id);
    }

    private async void OnDeleteTagRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid tagId })
            return;

        var row = _rows.FirstOrDefault(r =>
            r.Kind == HubKind.Tag && r.Id == tagId && r.ForTagKind == TagKind.Custom);
        if (row is null)
            return;

        var dlg = new ContentDialog
        {
            Title = "删除标签",
            Content =
                $"确定要删除标签「{row.DisplayNameForConfirm}」吗？该操作不可撤销。\n\n仅包含此标签的智能列表将被一并删除；其余列表将移除对该标签的引用。仅剩该标签的待办将回到「未完成」。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        try
        {
            var deletedLists = await Commands.DeleteTagAsync(tagId);
            if (App.MainWindowInstance is { } mw)
                mw.NavigateAwayAfterTagDelete(tagId, deletedLists);

            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = await new ContentDialog
            {
                Title = "无法删除标签",
                Content = ex.Message,
                CloseButtonText = "确定",
                XamlRoot = XamlRoot
            }.ShowAsync();
        }
    }

    private sealed record HubRowVm(string Title, string Subtitle, HubKind Kind, Guid Id, TagKind? ForTagKind = null)
    {
        /// <summary>用于删除确认对话框展示的标签名（去掉前缀）。</summary>
        public string DisplayNameForConfirm =>
            Title.StartsWith("标签 · ", StringComparison.Ordinal)
                ? Title["标签 · ".Length..]
                : Title;

        public Visibility DeleteButtonVisibility =>
            Kind == HubKind.Tag && ForTagKind == TagKind.Custom ? Visibility.Visible : Visibility.Collapsed;
    }

    private enum HubKind
    {
        Tag,
        Smart
    }
}
