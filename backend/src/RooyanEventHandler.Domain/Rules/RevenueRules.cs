namespace RooyanEventHandler.Domain.Rules;

/// <summary>
/// Revenue arithmetic used by statistics (spec §5.5): revenue equals approved
/// payments minus recorded refunds.
/// </summary>
public static class RevenueRules
{
    /// <summary>
    /// Computes net revenue from approved payments and refunds.
    /// </summary>
    /// <param name="approvedPaymentsTotalRial">Sum of all approved payment amounts.</param>
    /// <param name="refundsTotalRial">Sum of all recorded refunds (IsRefunded=true).</param>
    /// <returns>Net revenue; never negative (defensive clamp).</returns>
    public static long ComputeNetRevenue(long approvedPaymentsTotalRial, long refundsTotalRial)
        => Math.Max(0, approvedPaymentsTotalRial - refundsTotalRial);
}
