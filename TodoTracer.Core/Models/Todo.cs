namespace TodoTracer.Core.Models;

public sealed class Todo
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsArchived { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public double SortOrder { get; set; }

    public ICollection<TodoTag> TodoTags { get; set; } = new List<TodoTag>();
    public ICollection<TimeSegment> TimeSegments { get; set; } = new List<TimeSegment>();
}
