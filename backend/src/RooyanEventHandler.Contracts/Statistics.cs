namespace RooyanEventHandler.Contracts.Statistics;

/// <summary>
/// Aggregate tenant statistics (spec §27 item 9 — owner-confirmed scope):
/// total income, total registrations, average registrations per event,
/// and discount usage split by private/public.
/// </summary>
public sealed record StatisticsDto(
    long TotalIncomeRial,
    long TotalRefundsRial,
    long NetIncomeRial,
    int TotalRegistrations,
    int TotalEvents,
    double AverageRegistrationsPerEvent,
    DiscountUsageSummaryDto PublicDiscountUsage,
    DiscountUsageSummaryDto PrivateDiscountUsage);

/// <summary>Usage aggregates for one discount scope.</summary>
public sealed record DiscountUsageSummaryDto(
    int TimesApplied,
    long TotalDiscountedRial);
