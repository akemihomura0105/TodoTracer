using TodoTracer.Core;

namespace TodoTracer.Core.Models;

public sealed class SmartList
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public SmartListCombineMode CombineMode { get; set; }

    public ICollection<SmartListTag> Tags { get; set; } = new List<SmartListTag>();
}
