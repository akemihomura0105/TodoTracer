using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TodoTracer.App.Hosting;
using TodoTracer.App.Views;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Controls;

public sealed partial class TaskListItemView : UserControl
{
    private bool _suppressCheck;

    public TaskListItemView()
    {
        InitializeComponent();
    }

    public TodoItemVm? ViewModel
    {
        get => (TodoItemVm?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public static readonly DependencyProperty ViewModelProperty =
        DependencyProperty.Register(nameof(ViewModel), typeof(TodoItemVm), typeof(TaskListItemView),
            new PropertyMetadata(null, (d, _) => ((TaskListItemView)d).SyncFromViewModel()));

    public event EventHandler<TodoItemVm>? CompleteStateChanged;

    private void SyncFromViewModel()
    {
        _suppressCheck = true;
        try
        {
            if (ViewModel is null)
                CompleteCheck.IsChecked = false;
            else
                CompleteCheck.IsChecked = ViewModel.IsCompleted;
            ApplyTitleChrome();
        }
        finally
        {
            _suppressCheck = false;
        }
    }

    private void ApplyTitleChrome()
    {
        if (ViewModel is null)
            return;
        TitleBlock.Opacity = ViewModel.TitleOpacity;
    }

    private async void OnCompleteCheckToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressCheck || ViewModel is null || sender is not CheckBox cb)
            return;

        var newVal = cb.IsChecked == true;
        try
        {
            var cmd = App.CurrentHost.GetRequiredService<ITodoCommandService>();
            await cmd.SetCompletedAsync(ViewModel.Id, newVal);
            ViewModel.IsCompleted = newVal;
            ApplyTitleChrome();
            CompleteStateChanged?.Invoke(this, ViewModel);
        }
        catch
        {
            _suppressCheck = true;
            cb.IsChecked = ViewModel.IsCompleted;
            ApplyTitleChrome();
            _suppressCheck = false;
        }
    }

    private void OnTitleAreaTapped(object sender, TappedRoutedEventArgs e)
    {
        if (ViewModel is null || App.MainWindowInstance is not { } mw)
            return;
        mw.NavigateToTodoDetail(ViewModel.Id);
    }
}
