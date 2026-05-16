using Microsoft.Extensions.DependencyInjection;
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
            _rows.Add(new HubRowVm($"标签 · {t.DisplayName}", $"{t.TodoCount} 项", HubKind.Tag, t.Id));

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

    private sealed record HubRowVm(string Title, string Subtitle, HubKind Kind, Guid Id);

    private enum HubKind
    {
        Tag,
        Smart
    }
}
