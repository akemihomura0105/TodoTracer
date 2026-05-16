namespace TodoTracer.Core.Models;

public sealed class PinnedTimerTodo
{
    public Guid TodoId { get; set; }
    public Todo Todo { get; set; } = null!;
    public int Order { get; set; }
}
