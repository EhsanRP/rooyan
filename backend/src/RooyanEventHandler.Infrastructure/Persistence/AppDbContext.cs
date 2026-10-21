using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Infrastructure.Persistence;

/// <summary>
/// The single EF Core database facade implementing <see cref="IAppDbContext"/>.
/// </summary>
/// <remarks>
/// Conventions applied centrally here (spec §0):
/// - Soft delete: every <see cref="BaseEntity"/> gets a global query filter on
///   DeletedAt == null; deletes issued through EF become row updates.
/// - Timestamps: CreatedAt set on add, UpdatedAt refreshed on modify.
/// - Concurrency: PostgreSQL system column xmin guards hot rows (Event,
///   Reservation, Invoice, Payment) so conflicting
///   writes throw DbUpdateConcurrencyException instead of silently overwriting.
/// - Schema shape mirrors spec §5 exactly; indexes/uniques follow spec §7.
/// </remarks>
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    /// <inheritdoc />
    public DbSet<PlatformOwner> PlatformOwners => Set<PlatformOwner>();

    /// <inheritdoc />
    public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();

    /// <inheritdoc />
    public DbSet<Customer> Customers => Set<Customer>();

    /// <inheritdoc />
    public DbSet<BotInstance> BotInstances => Set<BotInstance>();

    /// <inheritdoc />
    public DbSet<BotCredential> BotCredentials => Set<BotCredential>();

    /// <inheritdoc />
    public DbSet<Plan> Plans => Set<Plan>();

    /// <inheritdoc />
    public DbSet<PlanFeature> PlanFeatures => Set<PlanFeature>();

    /// <inheritdoc />
    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    /// <inheritdoc />
    public DbSet<BotUser> BotUsers => Set<BotUser>();

    /// <inheritdoc />
    public DbSet<BotAdmin> BotAdmins => Set<BotAdmin>();

    /// <inheritdoc />
    public DbSet<Person> Persons => Set<Person>();

    /// <inheritdoc />
    public DbSet<ContactMethod> ContactMethods => Set<ContactMethod>();

    /// <inheritdoc />
    public DbSet<Channel> Channels => Set<Channel>();

    /// <inheritdoc />
    public DbSet<BlockedUser> BlockedUsers => Set<BlockedUser>();

    /// <inheritdoc />
    public DbSet<Event> Events => Set<Event>();

    /// <inheritdoc />
    public DbSet<EventGuide> EventGuides => Set<EventGuide>();

    /// <inheritdoc />
    public DbSet<Registration> Registrations => Set<Registration>();

    /// <inheritdoc />
    public DbSet<RegistrationParticipant> RegistrationParticipants => Set<RegistrationParticipant>();

    /// <inheritdoc />
    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <inheritdoc />
    public DbSet<Reservation> Reservations => Set<Reservation>();

    /// <inheritdoc />
    public DbSet<Payment> Payments => Set<Payment>();

    /// <inheritdoc />
    public DbSet<PaymentReceiptSubmission> ReceiptSubmissions => Set<PaymentReceiptSubmission>();

    /// <inheritdoc />
    public DbSet<PaymentReceiptFile> ReceiptFiles => Set<PaymentReceiptFile>();

    /// <inheritdoc />
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();

    /// <inheritdoc />
    public DbSet<RefundRecord> RefundRecords => Set<RefundRecord>();

    /// <inheritdoc />
    public DbSet<Discount> Discounts => Set<Discount>();

    /// <inheritdoc />
    public DbSet<DiscountRedemption> DiscountRedemptions => Set<DiscountRedemption>();

    /// <inheritdoc />
    public DbSet<Broadcast> Broadcasts => Set<Broadcast>();

    /// <inheritdoc />
    public DbSet<BroadcastRecipient> BroadcastRecipients => Set<BroadcastRecipient>();

    /// <inheritdoc />
    public DbSet<Notification> Notifications => Set<Notification>();

    /// <inheritdoc />
    public DbSet<BotSetting> BotSettings => Set<BotSetting>();

    /// <inheritdoc />
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <inheritdoc />
    public DbSet<PlatformAdminUser> PlatformAdminUsers => Set<PlatformAdminUser>();

    /// <inheritdoc />
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>
    /// Applies central conventions then per-entity table/index/constraint configuration.
    /// </summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ---- Central conventions -------------------------------------------------
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clr = entityType.ClrType;

            // Soft-delete global filters for BaseEntity-derived types.
            if (typeof(BaseEntity).IsAssignableFrom(clr))
            {
                var parameter = System.Linq.Expressions.Expression.Parameter(clr, "e");
                var body = System.Linq.Expressions.Expression.Equal(
                    System.Linq.Expressions.Expression.Property(parameter, nameof(BaseEntity.DeletedAt)),
                    System.Linq.Expressions.Expression.Constant(null, typeof(DateTimeOffset?)));
                modelBuilder.Entity(clr).HasQueryFilter(
                    System.Linq.Expressions.Expression.Lambda(body, parameter));
            }
        }

        // ---- Platform tables ------------------------------------------------------
        modelBuilder.Entity<PlatformOwner>(b =>
        {
            b.HasIndex(x => x.TelegramUserId).IsUnique();
        });

        modelBuilder.Entity<Customer>(b =>
        {
            // Unique while not deleted (partial index — expressed as filtered).
            b.HasIndex(x => x.TelegramUserId)
             .HasFilter("\"DeletedAt\" IS NULL")
             .IsUnique();
        });

        modelBuilder.Entity<BotInstance>(b =>
        {
            b.Property(x => x.BotTokenEncrypted).IsRequired();
            b.HasIndex(x => x.BotUsername).HasFilter("\"DeletedAt\" IS NULL").IsUnique();
            b.HasIndex(x => x.TelegramBotId).HasFilter("\"DeletedAt\" IS NULL").IsUnique();
            b.HasOne(x => x.Customer)
             .WithMany(c => c.BotInstances)
             .HasForeignKey(x => x.CustomerId);
            b.HasOne(x => x.AdminBotInstance)
             .WithMany()
             .HasForeignKey(x => x.AdminBotInstanceId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BotCredential>(b =>
        {
            b.HasIndex(x => x.ClientId).IsUnique();
        });

        modelBuilder.Entity<Plan>(b =>
        {
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<PlanFeature>(b =>
        {
            // Filtered: repair soft-deletes stale rows before re-inserting the
            // same (PlanId, FeatureKey) pair — an unfiltered index would make
            // that re-insert collide and crash the boot seeder in a restart loop.
            b.HasIndex(x => new { x.PlanId, x.FeatureKey }).HasFilter("\"DeletedAt\" IS NULL").IsUnique();
            b.HasOne(x => x.Plan).WithMany(p => p.Features).HasForeignKey(x => x.PlanId);
        });

        modelBuilder.Entity<Subscription>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.Status });
            b.HasOne(x => x.Plan).WithMany(p => p.Subscriptions).HasForeignKey(x => x.PlanId);
        });

        // ---- Identity / access ----------------------------------------------------
        modelBuilder.Entity<BotUser>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.TelegramUserId }).IsUnique();
            b.HasIndex(x => new { x.BotInstanceId, x.IsAdminBlocked });
        });

        modelBuilder.Entity<BotAdmin>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.TelegramUserId })
             .HasFilter("\"DeletedAt\" IS NULL AND \"IsActive\" = true")
             .IsUnique();

            // Exactly one active SuperAdmin per bot — DB-level guarantee.
            b.HasIndex(x => new { x.BotInstanceId, x.Role })
             .HasFilter("\"DeletedAt\" IS NULL AND \"IsActive\" = true AND \"Role\" = 1")
             .IsUnique();
        });

        modelBuilder.Entity<Person>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.PhoneNumberNormalized })
             .HasFilter("\"DeletedAt\" IS NULL")
             .IsUnique();
            b.HasIndex(x => new { x.BotInstanceId, x.FirstName, x.LastName, x.PhoneNumberNormalized });
        });

        modelBuilder.Entity<ContactMethod>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.Type, x.SortOrder });
        });

        modelBuilder.Entity<Channel>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.SortOrder });
        });

        modelBuilder.Entity<BlockedUser>(b =>
        {
            b.HasIndex(x => new { x.BotUserId, x.IsActive });
        });

        // ---- Events ---------------------------------------------------------------
        modelBuilder.Entity<Event>(b =>
        {
            // Hot row: optimistic concurrency guard for capacity latching.
            b.Property<uint>("xmin").IsRowVersion();
            b.HasIndex(x => new { x.BotInstanceId, x.Status, x.StartsAtUtc });
            b.HasIndex(x => new { x.BotInstanceId, x.DeepLinkToken }).IsUnique();
            b.HasMany(x => x.Guides).WithOne(g => g.Event!).HasForeignKey(g => g.EventId);
        });

        modelBuilder.Entity<EventGuide>(b =>
        {
            b.HasIndex(x => new { x.EventId, x.SortOrder });
        });

        // ---- Registrations / invoices / reservations ------------------------------
        modelBuilder.Entity<Registration>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.EventId, x.Status });
            b.HasMany(x => x.Participants).WithOne(p => p.Registration!)
             .HasForeignKey(p => p.RegistrationId);
        });

        modelBuilder.Entity<RegistrationParticipant>(b =>
        {
            b.HasIndex(x => new { x.RegistrationId, x.PersonId }).IsUnique();
        });

        modelBuilder.Entity<Invoice>(b =>
        {
            b.Property<uint>("xmin").IsRowVersion();
            b.HasIndex(x => new { x.BotInstanceId, x.Status, x.ExpiresAt });
            b.HasOne(x => x.Registration).WithMany().HasForeignKey(x => x.RegistrationId);
            b.HasOne(x => x.Payment).WithOne()
             .HasForeignKey<Payment>(p => p.InvoiceId);
        });

        modelBuilder.Entity<Reservation>(b =>
        {
            b.Property<uint>("xmin").IsRowVersion();
            b.HasIndex(x => new { x.BotInstanceId, x.EventId, x.Status, x.ExpiresAt });
        });

        // ---- Payments ---------------------------------------------------------------
        modelBuilder.Entity<Payment>(b =>
        {
            b.Property<uint>("xmin").IsRowVersion();
            b.HasIndex(x => x.InvoiceId).IsUnique();          // 1:1 invoice↔payment
            b.HasIndex(x => new { x.BotInstanceId, x.Status, x.CreatedAt });
        });

        modelBuilder.Entity<PaymentReceiptSubmission>(b =>
        {
            b.HasMany(x => x.Files).WithOne()
             .HasForeignKey(f => f.SubmissionId);
            b.HasIndex(x => x.PaymentId);
        });

        modelBuilder.Entity<PaymentMethod>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.IsDefault })
             .HasFilter("\"DeletedAt\" IS NULL AND \"IsActive\" = true AND \"IsDefault\" = true")
             .IsUnique();                                   // at most one active default per bot
            b.HasIndex(x => new { x.BotInstanceId, x.CardNumber });
        });

        modelBuilder.Entity<RefundRecord>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.PaymentId });
        });

        // ---- Discounts ----------------------------------------------------------------
        modelBuilder.Entity<Discount>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.Code })
             .HasFilter("\"DeletedAt\" IS NULL AND \"IsActive\" = true")
             .IsUnique();
        });

        modelBuilder.Entity<DiscountRedemption>(b =>
        {
            b.HasIndex(x => new { x.DiscountId, x.RedeemedAt });
        });

        // ---- Messaging ------------------------------------------------------------------
        modelBuilder.Entity<Broadcast>(b =>
        {
            b.HasMany(x => x.Recipients).WithOne().HasForeignKey(r => r.BroadcastId);
        });

        modelBuilder.Entity<BroadcastRecipient>(b =>
        {
            b.HasIndex(x => new { x.BroadcastId, x.Status });
        });

        modelBuilder.Entity<Notification>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.Status, x.ScheduledAt });
        });

        modelBuilder.Entity<BotSetting>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.Key }).IsUnique();
        });

        // ---- Audit / platform auth ---------------------------------------------------------
        modelBuilder.Entity<AuditLog>(b =>
        {
            b.HasIndex(x => new { x.BotInstanceId, x.Timestamp, x.ActorType, x.Action });
        });

        modelBuilder.Entity<PlatformAdminUser>(b =>
        {
            b.HasIndex(x => x.Username).IsUnique();
        });

        modelBuilder.Entity<PlatformSetting>(b =>
        {
            b.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<RefreshToken>(b =>
        {
            b.HasIndex(x => x.TokenHash).IsUnique();
        });
    }

    /// <summary>
    /// Central save pipeline: stamps timestamps and converts hard Deletes on
    /// soft-deletable entities into DeletedAt updates (spec §0 conventions).
    /// </summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.UpdatedAt = now;
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    break;

                case EntityState.Deleted:
                    // Soft delete: intercept physical delete.
                    entry.State = EntityState.Modified;
                    entry.Entity.DeletedAt ??= now;
                    entry.Entity.UpdatedAt = now;
                    break;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
