using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TodoTracer.App.Hosting;
using TodoTracer.App.Views;
using TodoTracer.Core.Services;

namespace TodoTracer.App.Controls;

public sealed partial class TaskListItemView : UserControl
{
    private bool _suppressCheck;
    private ScrollViewer? _scrollCloseTarget;
    private TodoInlineEditorPanel? _activeEditorPanel;

    public TaskListItemView()
    {
        InitializeComponent();
        EditorFlyout.Opened += EditorFlyout_OnOpened;
        EditorFlyout.Closed += EditorFlyout_OnClosed;
        // 挂在外层 Border（RootCard）：避免内层 Grid 与 Scroll 路由导致事件到不了 RootSurface
        RootCard.AddHandler(PointerReleasedEvent,
            new PointerEventHandler(OnRowCardPointerReleased), handledEventsToo: true);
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

    public event EventHandler? TodoMutated;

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

    private async void OnDeleteMenuClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null || XamlRoot is null)
            return;

        var titlePreview = string.IsNullOrWhiteSpace(ViewModel.Title) ? "此待办" : $"「{ViewModel.Title}」";
        var dlg = new ContentDialog
        {
            Title = "删除待办",
            Content = $"确定要删除{titlePreview}吗？该操作不可撤销。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary)
            return;

        try
        {
            var cmd = App.CurrentHost.GetRequiredService<ITodoCommandService>();
            await cmd.DeleteTodoAsync(ViewModel.Id);
            TodoMutated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _ = await new ContentDialog
            {
                Title = "无法删除待办",
                Content = ex.Message,
                CloseButtonText = "确定",
                XamlRoot = XamlRoot
            }.ShowAsync();
        }
    }

    private async void OnRowCardPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, RootCard))
            return;

        var pt = e.GetCurrentPoint(RootCard);
        var kind = pt.Properties.PointerUpdateKind;

        if (ViewModel is null || XamlRoot is null)
            return;

        var originTree = e.OriginalSource as DependencyObject;
        var inCheckboxZone = originTree is not null && IsOrWithinCompleteCheck(originTree);

        if (kind != PointerUpdateKind.LeftButtonReleased)
            return;

        // 左键松开：勾选框区域内交给 CheckBox 自身，不弹出详情
        if (inCheckboxZone)
            return;

        e.Handled = true;
        await OpenInlineEditorFlyoutAsync();
    }

    private async System.Threading.Tasks.Task OpenInlineEditorFlyoutAsync()
    {
        try
        {
            var panel = new TodoInlineEditorPanel { XamlRoot = XamlRoot };
            _activeEditorPanel = panel;
            panel.TodoDataChanged += OnEditorTodoDataChanged;
            panel.RequestClose += OnEditorRequestClose;

            await panel.LoadAsync(ViewModel!.Id);
            EditorFlyout.Content = panel;
            FlyoutBase.ShowAttachedFlyout(RootSurface);
        }
        catch
        {
            // best-effort：打开失败时静默，避免打断列表交互
        }
    }

    private void OnEditorTodoDataChanged(object? sender, EventArgs e) =>
        TodoMutated?.Invoke(this, EventArgs.Empty);

    private void OnEditorRequestClose(object? sender, EventArgs e) =>
        EditorFlyout.Hide();

    private void EditorFlyout_OnOpened(object? sender, object e)
    {
        AttachScrollClose();
    }

    private void EditorFlyout_OnClosed(object? sender, object e)
    {
        DetachScrollClose();
        if (_activeEditorPanel is not null)
        {
            _activeEditorPanel.TodoDataChanged -= OnEditorTodoDataChanged;
            _activeEditorPanel.RequestClose -= OnEditorRequestClose;
            _activeEditorPanel = null;
        }

        EditorFlyout.Content = null;
    }

    private void AttachScrollClose()
    {
        DetachScrollClose();
        _scrollCloseTarget = FindAncestorScrollViewer(this);
        if (_scrollCloseTarget is not null)
            _scrollCloseTarget.ViewChanging += ScrollHost_OnViewChanging;
    }

    private void ScrollHost_OnViewChanging(object? sender, ScrollViewerViewChangingEventArgs e)
    {
        EditorFlyout.Hide();
    }

    private void DetachScrollClose()
    {
        if (_scrollCloseTarget is null)
            return;
        _scrollCloseTarget.ViewChanging -= ScrollHost_OnViewChanging;
        _scrollCloseTarget = null;
    }

    private static ScrollViewer? FindAncestorScrollViewer(DependencyObject? child)
    {
        while (child is not null)
        {
            if (child is ScrollViewer sv)
                return sv;
            child = VisualTreeHelper.GetParent(child);
        }

        return null;
    }

    private bool IsOrWithinCompleteCheck(DependencyObject node)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, CompleteCheck))
                return true;
            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }
}
