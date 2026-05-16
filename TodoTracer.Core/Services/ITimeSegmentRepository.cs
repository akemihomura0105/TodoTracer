using TodoTracer.Core.Models;

namespace TodoTracer.Core.Services;

public interface ITimeSegmentRepository
{
    Task<TimeSegment?> GetOpenSegmentAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TimeSegment>> GetOpenSegmentsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TimeSegment>> GetSegmentsForTodoAsync(Guid todoId, CancellationToken cancellationToken = default);

    Task AddAsync(TimeSegment segment, CancellationToken cancellationToken = default);

    Task UpdateAsync(TimeSegment segment, CancellationToken cancellationToken = default);

    Task DeleteAsync(TimeSegment segment, CancellationToken cancellationToken = default);
}
