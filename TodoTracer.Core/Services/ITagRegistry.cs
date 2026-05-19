namespace TodoTracer.Core.Services;

public interface ITagRegistry
{
    Task<Guid> GetTodayTagIdAsync(CancellationToken cancellationToken = default);

    Task<Guid> GetFallbackInboxTagIdAsync(CancellationToken cancellationToken = default);

    Task<Guid> GetResidentTagIdAsync(CancellationToken cancellationToken = default);

    Task EnsureReservedTagsAsync(CancellationToken cancellationToken = default);

    Task ValidateCustomTagNameAsync(string displayName, CancellationToken cancellationToken = default);
}
