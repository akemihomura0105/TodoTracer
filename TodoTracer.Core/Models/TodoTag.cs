namespace TodoTracer.Core.Models;

public sealed class TodoTag
{
    public Guid TodoId { get; set; }
    public Todo Todo { get; set; } = null!;

    public Guid TagId { get; set; }
    public Tag Tag { get; set; } = null!;
}
