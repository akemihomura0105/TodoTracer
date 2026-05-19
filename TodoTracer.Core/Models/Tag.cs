using TodoTracer.Core;

namespace TodoTracer.Core.Models;

public sealed class Tag
{
    public Guid Id { get; set; }
    public TagKind Kind { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? NormalizedKey { get; set; }

    /// <summary>自定义标签在侧栏「自定义标签」区块中的顺序；保留标签恒为 0。</summary>
    public double NavSidebarOrder { get; set; }

    public ICollection<TodoTag> TodoTags { get; set; } = new List<TodoTag>();
    public ICollection<SmartListTag> SmartListTags { get; set; } = new List<SmartListTag>();
}
