namespace TodoTracer.Core;

public enum TagKind
{
    Custom = 0,
    Today = 1,
    FallbackInbox = 2,

    /// <summary>
    /// 常驻：未完待办可带此标签以从「未完成」收件箱视图隐藏（仍可在置顶入口管理）。
    /// </summary>
    Resident = 3
}
