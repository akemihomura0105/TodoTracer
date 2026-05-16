using System;

namespace TodoTracer.App.Controls;

public sealed class QuickAddSubmittedEventArgs : EventArgs
{
    public required string Title { get; init; }

    /// <summary>
    /// 用户在下拉中选择的单个可选标签（未选则为 null）。
    /// 各列表页会将其与页面情境标签（如今日/看板/智能列表规则）合并后传入 <c>CreateTodoAsync(..., initialTagIds)</c>。
    /// </summary>
    public Guid? OptionalTagId { get; init; }
}
