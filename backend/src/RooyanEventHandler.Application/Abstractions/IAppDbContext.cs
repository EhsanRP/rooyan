using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// EF Core facade over all aggregate roots, consumed by feature handlers.
/// Implemented by <c>Infrastructure.Persistence.AppDbContext</c>.
/// </summary>
public interface IAppDbContext
{
    /// <summary>EF database facade used for transactions and migrations checks.</summary>
    Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade Database { get; }

    /// <summary>Platform owners.</summary>
    DbSet<PlatformOwner> PlatformOwners { get; }

    /// <summary>Platform-wide key/value settings (owner scope).</summary>
    DbSet<PlatformSetting> PlatformSettings { get; }

    /// <summary>Customers.</summary>
    DbSet<Customer> Customers { get; }

    /// <summary>Tenant roots.</summary>
    DbSet<BotInstance> BotInstances { get; }

    /// <summary>Internal bot API credentials.</summary>
    DbSet<BotCredential> BotCredentials { get; }

    /// <summary>Plans.</summary>
    DbSet<Plan> Plans { get; }

    /// <summary>Per-plan features.</summary>
    DbSet<PlanFeature> PlanFeatures { get; }

    /// <summary>Subscription history.</summary>
    DbSet<Subscription> Subscriptions { get; }

    /// <summary>End users.</summary>
    DbSet<BotUser> BotUsers { get; }

    /// <summary>Admins of bots.</summary>
    DbSet<BotAdmin> BotAdmins { get; }

    /// <summary>Attendees.</summary>
    DbSet<Person> Persons { get; }

    /// <summary>Contact entries.</summary>
    DbSet<ContactMethod> ContactMethods { get; }

    /// <summary>Channel links.</summary>
    DbSet<Channel> Channels { get; }

    /// <summary>Block history.</summary>
    DbSet<BlockedUser> BlockedUsers { get; }

    /// <summary>Events.</summary>
    DbSet<Event> Events { get; }

    /// <summary>Guide sections.</summary>
    DbSet<EventGuide> EventGuides { get; }

    /// <summary>Registrations.</summary>
    DbSet<Registration> Registrations { get; }

    /// <summary>Attendee lines per registration.</summary>
    DbSet<RegistrationParticipant> RegistrationParticipants { get; }

    /// <summary>Invoices.</summary>
    DbSet<Invoice> Invoices { get; }

    /// <summary>Reservations.</summary>
    DbSet<Reservation> Reservations { get; }

    /// <summary>Payments.</summary>
    DbSet<Payment> Payments { get; }

    /// <summary>Receipt batches.</summary>
    DbSet<PaymentReceiptSubmission> ReceiptSubmissions { get; }

    /// <summary>Receipt files.</summary>
    DbSet<PaymentReceiptFile> ReceiptFiles { get; }

    /// <summary>Receiving accounts.</summary>
    DbSet<PaymentMethod> PaymentMethods { get; }

    /// <summary>Refund bookkeeping.</summary>
    DbSet<RefundRecord> RefundRecords { get; }

    /// <summary>Discount codes.</summary>
    DbSet<Discount> Discounts { get; }

    /// <summary>Discount usage history.</summary>
    DbSet<DiscountRedemption> DiscountRedemptions { get; }

    /// <summary>Broadcast jobs.</summary>
    DbSet<Broadcast> Broadcasts { get; }

    /// <summary>Broadcast recipients.</summary>
    DbSet<BroadcastRecipient> BroadcastRecipients { get; }

    /// <summary>Queued notifications.</summary>
    DbSet<Notification> Notifications { get; }

    /// <summary>Per-bot settings.</summary>
    DbSet<BotSetting> BotSettings { get; }

    /// <summary>Append-only audit trail.</summary>
    DbSet<AuditLog> AuditLogs { get; }

    /// <summary>Platform admin accounts.</summary>
    DbSet<PlatformAdminUser> PlatformAdminUsers { get; }

    /// <summary>Server-side refresh tokens.</summary>
    DbSet<RefreshToken> RefreshTokens { get; }

    /// <summary>Persists tracked changes; timestamps + soft-delete conventions applied automatically.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of affected rows.</returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
