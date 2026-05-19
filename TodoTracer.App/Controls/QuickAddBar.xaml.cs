using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TodoTracer.App.Hosting;
using TodoTracer.Core;
using TodoTracer.Core.Dtos;
using TodoTracer.Core.Services;
using Windows.System;

namespace TodoTracer.App.Controls;

public sealed partial class QuickAddBar : UserControl
{
    private TagDto? _noneChoice;
    private bool _suppressTagComboChanged;

    private readonly ObservableCollection<TagDto> _selectedTags = new();

    public QuickAddBar()
    {
        InitializeComponent();
        SelectedTagsChips.ItemsSource = _selectedTags;
        Loaded += OnLoaded;
    }

    public event EventHandler<QuickAddSubmittedEventArgs>? Submit;

    private static ITodoQueryService Queries => App.CurrentHost.GetRequiredService<ITodoQueryService>();

    private void OnLoaded(object sender, RoutedEventArgs e) => _ = LoadTagsAsync();

    private async Task LoadTagsAsync()
    {
        try
        {
            var raw = await Queries.GetTagsAsync();
            var filtered = raw.Where(IsUserSelectableTag).ToList();
            var tags = TagPickerList.DeduplicatePreservingOrder(filtered);
            _noneChoice = new TagDto(Guid.Empty, TagKind.Custom, "无", 0, 0);
            var list = new List<TagDto> { _noneChoice };
            list.AddRange(tags);

            // 异步填充 ItemsSource 后保持收起；不因焦点状态恢复下拉（避免 QuickAddBar 复原后常驻展开）。
            SuppressTagComboSelectionSync(() =>
            {
                TagCombo.IsDropDownOpen = false;
                TagCombo.ItemsSource = list;
                TagCombo.SelectedItem = _noneChoice;
            });
        }
        catch
        {
            _noneChoice = new TagDto(Guid.Empty, TagKind.Custom, "无", 0, 0);
            SuppressTagComboSelectionSync(() =>
            {
                TagCombo.ItemsSource = new List<TagDto> { _noneChoice };
                TagCombo.SelectedItem = _noneChoice;
            });
        }
    }

    /// <summary>收件箱「未完成」系统标签不出现在可选列表中。</summary>
    private static bool IsUserSelectableTag(TagDto t)
    {
        if (t.Kind == TagKind.FallbackInbox)
            return false;
        if (string.Equals(t.DisplayName.Trim(), "未完成", StringComparison.Ordinal))
            return false;
        return true;
    }

    private void SuppressTagComboSelectionSync(Action action)
    {
        _suppressTagComboChanged = true;
        try
        {
            action();
        }
        finally
        {
            _suppressTagComboChanged = false;
        }
    }

    private void OnTagComboDropDownOpened(object sender, object e) => ApplyTagComboDropUpPlacement();

    /// <summary>
    /// WinUI 3 ComboBox 无公开的 DropDownPlacement；通过内部 Popup.DesiredPlacement 使列表在控件上方对齐弹出。
    /// </summary>
    private void ApplyTagComboDropUpPlacement()
    {
        void apply()
        {
            if (FindDescendantPopup(TagCombo) is { } popup)
                popup.DesiredPlacement = PopupPlacementMode.TopEdgeAlignedLeft;
        }

        apply();
        _ = TagCombo.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, apply);
    }

    private static Popup? FindDescendantPopup(DependencyObject root)
    {
        if (root is Popup p)
            return p;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var found = FindDescendantPopup(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    /// <summary>键盘上下键在未展开时主动展开列表（点击之外的明确打开方式）。</summary>
    private void OnTagComboPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((e.Key == VirtualKey.Up || e.Key == VirtualKey.Down) && !TagCombo.IsDropDownOpen)
            TagCombo.IsDropDownOpen = true;

        if (e.Key != VirtualKey.Enter)
            return;

        SubmitQuickAddIfNonEmptyTitle();
        e.Handled = true;
    }

    private void OnTagComboSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTagComboChanged)
            return;
        if (TagCombo.SelectedItem is not TagDto t)
            return;

        if (t.Id == Guid.Empty)
            _selectedTags.Clear();
        else if (!_selectedTags.Any(x => x.Id == t.Id))
            _selectedTags.Add(t);

        SuppressTagComboSelectionSync(() => TagCombo.SelectedItem = _noneChoice);
    }

    private void OnRemoveSelectedTagClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: TagDto tag })
            _selectedTags.Remove(tag);
    }

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;

        SubmitQuickAddIfNonEmptyTitle();
        e.Handled = true;
    }

    /// <summary>与标题框 Enter 一致：非空标题则创建待办并清空输入与已选标签。</summary>
    private void SubmitQuickAddIfNonEmptyTitle()
    {
        var text = Input.Text.Trim();
        if (text.Length == 0)
            return;

        IReadOnlyList<Guid>? optional = _selectedTags.Count > 0
            ? _selectedTags.Select(x => x.Id).ToList()
            : null;
        Submit?.Invoke(this, new QuickAddSubmittedEventArgs { Title = text, OptionalTagIds = optional });
        Input.Text = string.Empty;
        _selectedTags.Clear();
        TagCombo.IsDropDownOpen = false;
        SuppressTagComboSelectionSync(() => TagCombo.SelectedItem = _noneChoice);
    }

    public void FocusInput()
    {
        _ = Input.Focus(FocusState.Programmatic);
    }
}
