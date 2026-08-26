namespace RooyanEventHandler.Domain.Common;

/// <summary>
/// Marker interface for every entity whose rows belong to exactly one tenant
/// (<c>BotInstance</c>). Spec §4: data never crosses BotInstance boundaries.
/// </summary>
/// <remarks>
/// Every customer-scoped query MUST resolve <see cref="BotInstanceId"/> from the
/// authenticated server-side context and apply it as a filter. Never trust a
/// BotInstanceId supplied only by the client (spec §23).
/// </remarks>
public interface ITenantScoped
{
    /// <summary>The tenant (customer bot instance) this row belongs to.</summary>
    Guid BotInstanceId { get; set; }
}
