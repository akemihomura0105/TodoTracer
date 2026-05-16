using System;
using System.Collections.Generic;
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
    private bool _tagsReady;

    public QuickAddBar()
    {
        InitializeComponent();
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
            _noneChoice = new TagDto(Guid.Empty, TagKind.Custom, "无", 0);
            var list = new List<TagDto> { _noneChoice };
            list.AddRange(tags);

            var reopen = TagCombo.IsDropDownOpen;
            TagCombo.IsDropDownOpen = false;
            TagCombo.ItemsSource = list;
            TagCombo.SelectedItem = _noneChoice;
            _tagsReady = true;
            if (reopen && TagCombo.FocusState != FocusState.Unfocused)
                TagCombo.IsDropDownOpen = true;
        }
        catch
        {
            _noneChoice = new TagDto(Guid.Empty, TagKind.Custom, "无", 0);
            TagCombo.ItemsSource = new List<TagDto> { _noneChoice };
            TagCombo.SelectedItem = _noneChoice;
            _tagsReady = true;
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

    private void OnTagComboDropDownOpened(object sender, object e) => ApplyTagComboDropUpPlacement();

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

    private void OnTagComboGotFocus(object sender, RoutedEventArgs e)
    {
        if (!_tagsReady)
            return;
        TagCombo.IsDropDownOpen = true;
    }

    private void OnTagComboPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((e.Key == VirtualKey.Up || e.Key == VirtualKey.Down) && !TagCombo.IsDropDownOpen)
            TagCombo.IsDropDownOpen = true;
    }

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;

        var text = Input.Text.Trim();
        if (text.Length > 0)
        {
            var opt = ResolveOptionalTagId();
            Submit?.Invoke(this, new QuickAddSubmittedEventArgs { Title = text, OptionalTagId = opt });
            Input.Text = string.Empty;
            TagCombo.SelectedItem = _noneChoice;
        }

        e.Handled = true;
    }

    private Guid? ResolveOptionalTagId()
    {
        if (TagCombo.SelectedItem is not TagDto t || t.Id == Guid.Empty)
            return null;
        return t.Id;
    }

    public void FocusInput()
    {
        _ = Input.Focus(FocusState.Programmatic);
    }
}
