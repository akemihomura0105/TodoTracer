using TodoTracer.Core.Settings;

namespace TodoTracer.Core.Services;

public interface IAppSettingsService
{
    ValueTask<AppSettings> GetAsync(CancellationToken cancellationToken = default);

    ValueTask SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
