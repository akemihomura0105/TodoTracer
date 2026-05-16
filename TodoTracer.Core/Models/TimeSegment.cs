namespace TodoTracer.Core.Models;

public sealed class TimeSegment
{
    public Guid Id { get; set; }
    public Guid TodoId { get; set; }
    public Todo Todo { get; set; } = null!;

    public DateTime StartedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public string? Note { get; set; }
    public DateTime? LastHeartbeatUtc { get; set; }
}
