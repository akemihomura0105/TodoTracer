namespace TodoTracer.Core.Services;

public interface ITodayRefreshScheduler
{
    void Start();

    void Stop();

    /// <summary>Fired after a refresh transaction commits.</summary>
    event EventHandler? Refreshed;

    /// <summary>Runs the refresh workflow if due (startup catch-up included).</summary>
    Task RunIfDueAsync(CancellationToken cancellationToken = default);
}
