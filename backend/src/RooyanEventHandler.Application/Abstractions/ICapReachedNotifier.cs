namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Phase G3/G5: queues the "cap reached" notifications for the tenant admins
/// (via the admin bot) and the active platform owners (G5) the moment a plan
/// cap is hit EXACTLY (usage == cap, never usage &lt; cap) — independent of the
/// numeric-enforcement master switch (owner decision 2026-10-19: notification
/// is informational and fires even when enforcement is dormant).
/// </summary>
public interface ICapReachedNotifier
{
    /// <summary>
    /// Queues (best-effort, never throws) admin + owner notifications when the
    /// usage AFTER a successful action equals the effective cap of the feature.
    /// </summary>
    /// <param name="botInstanceId">Tenant (admin) bot id.</param>
    /// <param name="featureKey">Reached feature key, e.g. MaxActiveEvents.</param>
    /// <param name="usageAfter">Usage count right after the successful action.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task NotifyIfReachedAsync(
        Guid botInstanceId, string featureKey, long usageAfter, CancellationToken cancellationToken = default);
}
