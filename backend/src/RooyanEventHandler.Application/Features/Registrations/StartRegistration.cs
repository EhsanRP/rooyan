using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.Rules;
using RooyanEventHandler.Domain.ValueObjects;

namespace RooyanEventHandler.Application.Features.Registrations;

/// <summary>
/// Starts a registration: creates the Registration row plus Person rows for the
/// main participant and companions (spec §11.2 steps 1–3).
/// </summary>
/// <remarks>
/// Business rules enforced here:
/// - Event must be Active and accept the requested participant count
///   (<see cref="CapacityRules"/>) — otherwise "EventFull"-style rejection.
/// - Phone de-duplication (owner decision): an ACTIVE Person in this tenant with
///   the same normalized phone is REUSED; name fields are refreshed, never duplicated.
/// - Telegram identity of the flow actor comes from the authenticated context,
///   never from the request body.
/// </remarks>
public sealed record StartRegistrationCommand : ICommand<StartRegistrationResult>
{
    /// <summary>Target event.</summary>
    public Guid EventId { get; init; }

    /// <summary>Main participant data.</summary>
    public ParticipantInputDto MainParticipant { get; init; } = new(string.Empty, string.Empty, string.Empty);

    /// <summary>Companion participants (may be empty).</summary>
    public List<ParticipantInputDto> Companions { get; init; } = [];
}

/// <summary>Validates input shape of the registration start.</summary>
public sealed class StartRegistrationValidator : AbstractValidator<StartRegistrationCommand>
{
    /// <summary>Builds the rule set.</summary>
    public StartRegistrationValidator()
    {
        RuleFor(x => x.EventId).NotEmpty();
        RuleFor(x => x.MainParticipant.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.MainParticipant.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.MainParticipant.PhoneNumber).NotEmpty().MaximumLength(30);
        RuleForEach(x => x.Companions).ChildRules(c =>
        {
            c.RuleFor(p => p.FirstName).NotEmpty().MaximumLength(100);
            c.RuleFor(p => p.LastName).NotEmpty().MaximumLength(100);
            c.RuleFor(p => p.PhoneNumber).NotEmpty().MaximumLength(30);
        });
    }
}

/// <summary>Handles the start step including capacity check, person dedupe, and amount calculation.</summary>
public sealed class StartRegistrationHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<StartRegistrationCommand, StartRegistrationResult>
{
    /// <inheritdoc />
    public async Task<StartRegistrationResult> Handle(StartRegistrationCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        // Registrations of ONGOING events keep working after subscription expiry —
        // only the owner's manual kill-switch stops them (expiry gates the ADMIN's
        // receipt confirmations instead, see PaymentReview).
        await features.EnsureRegistrationAllowedAsync(botId, ct);

        // Resolve the effective BotInstanceId for client bots (events stored under admin bot).
        var effectiveBotId = await ResolveEventBotIdAsync(botId, ct);

        // The acting user must belong to this tenant.
        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.TelegramUserId == ctx.TelegramUserId && u.BotInstanceId == botId, ct)
            ?? throw new ForbiddenException("Unknown user for this bot.");

        var @event = await db.Events
            .FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == effectiveBotId, ct)
            ?? throw new NotFoundException(nameof(Event), request.EventId);

        if (@event.Status != EventStatus.Active)
        {
            throw new BusinessRuleException("EventNotAvailable", "This event is not open for registration.");
        }

        var requested = 1 + request.Companions.Count;

        // Per-registration cap from the plan (spec §17).
        await features.EnsureWithinLimitAsync(botId, FeatureKeys.MaxParticipantsPerRegistration, requested - 1, ct);

        // Period slot quota: confirmed participant slots inside the current
        // subscription window (slot-based, so sharing one phone gives no discount).
        var periodStart = await features.GetCurrentPeriodStartAsync(botId, ct);
        if (periodStart is not null)
        {
            var periodSlots = await db.Registrations
                .Where(r => r.BotInstanceId == botId &&
                            r.Status == RegistrationStatus.Confirmed &&
                            r.CreatedAt >= periodStart.Value)
                .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;
            await features.EnsureWithinLimitAsync(
                botId, FeatureKeys.MaxTotalParticipants, periodSlots + requested - 1, ct);
        }

        // Per-event participant ceiling (dormant unless the owner enables it).
        // Counted in slots on final (confirmed) registrations of this event.
        var perEventCap = await features.GetAsync(botId, FeatureKeys.MaxParticipantsPerEvent, ct);
        if (perEventCap.IsEnabled && perEventCap.LimitValue is { } perEventMax)
        {
            var eventSlots = await db.RegistrationParticipants
                .Where(rp => rp.Registration.EventId == @event.Id &&
                             rp.Registration.Status == RegistrationStatus.Confirmed &&
                             rp.DeletedAt == null)
                .CountAsync(ct);
            if (eventSlots + requested > perEventMax)
            {
                throw new BusinessRuleException("PlanLimitExceeded",
                    $"Plan limit reached for '{FeatureKeys.MaxParticipantsPerEvent}' (max {perEventMax}).");
            }
        }

        // Capacity decision — pure rule, transactional safety via command transaction.
        var confirmed = await db.Registrations
            .Where(r => r.EventId == @event.Id && r.Status == RegistrationStatus.Confirmed)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;
        var reserved = await db.Reservations
            .Where(r => r.EventId == @event.Id && r.Status == ReservationStatus.Active)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

        var decision = CapacityRules.CanAccept(@event, confirmed, reserved, requested);
        if (!decision.IsAllowed)
        {
            throw new BusinessRuleException(decision.RejectionReason!, "Event capacity does not allow this registration.");
        }

        if (decision.IsOverCapacityAcceptance)
        {
            // Latch the one-time allowance (spec §8.1).
            @event.OverCapacityClosed = true;
        }

        // Amount = price × people (spec §8.1: capacity counts people).
        var original = InvoiceRules.ComputeOriginalAmount(@event.PriceRial, requested);

        var registration = new Registration
        {
            BotInstanceId = botId,
            EventId = @event.Id,
            BotUserId = user.Id,
            Status = RegistrationStatus.CollectCompanions, // persons collected below
            ParticipantCount = requested,
            OriginalAmount = original,
            FinalAmount = original
        };

        registration.Participants.Add(await BuildParticipantRowAsync(botId, registration.Id, request.MainParticipant, isMain: true, position: 0, ct));
        for (var i = 0; i < request.Companions.Count; i++)
        {
            registration.Participants.Add(await BuildParticipantRowAsync(botId, registration.Id, request.Companions[i], isMain: false, position: i + 1, ct));
        }

        db.Registrations.Add(registration);
        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotUser, ctx.ActorId,
            "Registration.Start", "Registration", registration.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new StartRegistrationResult(registration.Id, requested, original);
    }

    /// <summary>
    /// Finds or creates the Person for one attendee line. Reuses an active row on
    /// matching normalized phone within the tenant and refreshes names.
    /// </summary>
    private async Task<RegistrationParticipant> BuildParticipantRowAsync(
        Guid botId, Guid registrationId, ParticipantInputDto input, bool isMain, int position, CancellationToken ct)
    {
        var phone = PhoneNumber.Parse(input.PhoneNumber);

        var person = await db.Persons
            .FirstOrDefaultAsync(p => p.BotInstanceId == botId &&
                                      p.DeletedAt == null &&
                                      p.PhoneNumberNormalized == phone.Normalized, ct);

        if (person is null)
        {
            person = new Person
            {
                BotInstanceId = botId,
                FirstName = input.FirstName.Trim(),
                LastName = input.LastName.Trim(),
                PhoneNumber = phone.Raw,
                PhoneNumberNormalized = phone.Normalized,
                TelegramUserId = isMain ? ctx.TelegramUserId : null
            };
            db.Persons.Add(person);
        }
        else
        {
            // Owner decision: update-on-duplicate keeps attendee history unified.
            person.FirstName = input.FirstName.Trim();
            person.LastName = input.LastName.Trim();
        }

        return new RegistrationParticipant
        {
            RegistrationId = registrationId,
            PersonId = person.Id,
            Position = position,
            IsMain = isMain
        };
    }

    /// <summary>
    /// If this bot is a client bot (has AdminBotInstanceId), return the admin bot's Id
    /// so events created by admin are visible to the client bot.
    /// </summary>
    private async Task<Guid> ResolveEventBotIdAsync(Guid botId, CancellationToken ct)
    {
        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == botId && b.DeletedAt == null, ct);
        return bot?.AdminBotInstanceId ?? botId;
    }
}


