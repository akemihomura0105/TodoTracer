namespace TodoTracer.Core.Models;

public sealed class SmartListTag
{
    public Guid SmartListId { get; set; }
    public SmartList SmartList { get; set; } = null!;

    public Guid TagId { get; set; }
    public Tag Tag { get; set; } = null!;
}
