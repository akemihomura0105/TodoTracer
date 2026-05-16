using Microsoft.UI.Xaml.Controls;

namespace TodoTracer.App.Views;

public sealed class AddTodoDialog : ContentDialog
{
    private readonly TextBox _title = new() { PlaceholderText = "标题", MinWidth = 320 };
    private readonly TextBox _desc = new()
    {
        PlaceholderText = "描述（可选）",
        AcceptsReturn = true,
        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
        MinHeight = 120,
        MinWidth = 320
    };

    public AddTodoDialog()
    {
        Title = "新建待办";
        PrimaryButtonText = "保存";
        CloseButtonText = "取消";
        DefaultButton = ContentDialogButton.Primary;
        Content = new StackPanel { Spacing = 10, Children = { _title, _desc } };
    }

    public string TitleText => _title.Text ?? string.Empty;
    public string? DescriptionText => string.IsNullOrWhiteSpace(_desc.Text) ? null : _desc.Text;
}
