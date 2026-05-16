using System;

namespace TodoTracer.App.Controls;

public sealed class QuickAddSubmittedEventArgs : EventArgs
{
    public required string Title { get; init; }

    /// <summary>用户在下拉中选择的单个可选标签（未选则为 null）。</summary>
    public Guid? OptionalTagId { get; init; }
}
