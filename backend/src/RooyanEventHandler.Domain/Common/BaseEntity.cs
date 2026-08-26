namespace RooyanEventHandler.Domain.Common;

/// <summary>
/// Base type for every persistable entity in the system.
/// </summary>
/// <remarks>
/// <para>
/// Business rules (spec §0):
/// - Every entity uses <b>soft delete</b>: rows are never physically removed;
///   deletion sets <see cref="DeletedAt"/> and EF Core global query filters
///   exclude such rows from normal queries (see <c>AppDbContext.OnModelCreating</c>).
/// - <see cref="CreatedAt"/> / <see cref="UpdatedAt"/> are maintained centrally by the
///   <c>SaveChanges</c> override in <c>AppDbContext</c>; handlers must never set them manually.
/// </para>
/// <para>
/// Tenant-scoped entities additionally implement <see cref="ITenantScoped"/>;
/// platform-scoped entities (<c>PlatformOwner</c>, <c>Customer</c>, <c>Plan</c>,
/// <c>PlatformAdminUser</c>) do not.
/// </para>
/// </remarks>
public abstract class BaseEntity
{
    /// <summary>Primary key. Generated client-side so handlers can reference it before saving.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>UTC timestamp of row creation. Set automatically, never manually.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>UTC timestamp of the last modification. Refreshed automatically on every save.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// UTC timestamp of soft deletion, or <c>null</c> while the row is alive.
    /// A non-null value hides the row from all normal queries but keeps history intact.
    /// </summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>Convenience flag mirroring <c>DeletedAt != null</c>.</summary>
    public bool IsDeleted => DeletedAt is not null;
}
