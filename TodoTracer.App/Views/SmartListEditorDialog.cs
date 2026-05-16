using TodoTracer.Core;
using TodoTracer.Core.Dtos;

namespace TodoTracer.App.Views;

public sealed class SmartListEditorDialog : ContentDialog
{
    private readonly TextBox _name = new() { PlaceholderText = "名称", MinWidth = 320 };
    private readonly ComboBox _mode = new()
    {
        ItemsSource = new[] { "AND（全部标签）", "OR（任一标签）" },
        SelectedIndex = 0
    };

    private readonly ListView _tags = new()
    {
        SelectionMode = ListViewSelectionMode.Multiple,
        DisplayMemberPath = nameof(TagDto.DisplayName),
        MinHeight = 220,
        MinWidth = 320
    };

    public SmartListEditorDialog(IReadOnlyList<TagDto> tags)
    {
        Title = "新建智能列表";
        PrimaryButtonText = "创建";
        CloseButtonText = "取消";
        DefaultButton = ContentDialogButton.Primary;

        foreach (var t in tags)
            _tags.Items.Add(t);

        Content = new StackPanel
        {
            Spacing = 10,
            Children = { _name, _mode, new TextBlock { Text = "选择标签（可多选）", Opacity = 0.8 }, _tags }
        };
    }

    public string ListName => _name.Text?.Trim() ?? string.Empty;

    public SmartListCombineMode CombineMode => _mode.SelectedIndex == 0 ? SmartListCombineMode.And : SmartListCombineMode.Or;

    public IReadOnlyList<Guid> SelectedTagIds =>
        _tags.SelectedItems.Cast<TagDto>().Select(x => x.Id).Distinct().ToList();
}
