namespace TodoTracer.App.Views;

/// <summary>当前内容为带「快速添加」栏的列表页时可由全局热键请求聚焦。</summary>
public interface IQuickAddFocusTarget
{
    /// <summary>若快速添加栏存在且可向用户展示，则聚焦输入框并返回 true。</summary>
    bool TryFocusQuickAdd();
}
