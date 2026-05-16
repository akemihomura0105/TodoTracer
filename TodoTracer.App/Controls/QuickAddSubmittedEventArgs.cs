using System;
using System.Collections.Generic;

namespace TodoTracer.App.Controls;

public sealed class QuickAddSubmittedEventArgs : EventArgs
{
    public required string Title { get; init; }

    /// <summary>
    /// 用户在快速添加栏中选择的额外标签（可多选）；未选或全清除时为 null。
    /// 各列表页会将其与页面情境标签（如今日/看板/智能列表规则）合并后传入 <c>CreateTodoAsync(..., initialTagIds)</c>。
    /// </summary>
    public IReadOnlyList<Guid>? OptionalTagIds { get; init; }
}
