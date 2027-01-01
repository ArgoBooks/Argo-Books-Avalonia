namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What a Square sync would bring in: each location's days and the payouts, all in the seller's currency.</summary>
public sealed record SquareSyncPreview(string Currency, IReadOnlyList<SquareDay> Days, IReadOnlyList<SquarePayout> Payouts)
{
    public bool HasActivity => Days.Count > 0 || Payouts.Count > 0;
}

/// <summary>One location's completed orders on one local day, summed the way the day's sale records them.</summary>
public sealed record SquareDay(
    DateTime Date,
    string LocationName,
    int Orders,
    decimal GrossSales,
    decimal Discounts,
    decimal Refunds,
    decimal Tax,
    decimal Tips,
    decimal CardFees)
{
    /// <summary>What the day's sale keeps before tax: gross sales less discounts and refunds.</summary>
    public decimal NetSales => GrossSales - Discounts - Refunds;
}

/// <summary>Where a payout stands against the bank statements already imported.</summary>
public enum SquarePayoutMatch
{
    /// <summary>A deposit for the same amount within a few days of the arrival date is in Bank Matching.</summary>
    Matched,

    /// <summary>The bank statements imported so far end before the payout's arrival date.</summary>
    AwaitingStatement,

    /// <summary>The statements cover the arrival date but hold no deposit for the amount.</summary>
    NotFound
}

/// <summary>One Square payout to the seller's bank, with the bank line it matched when there is one.</summary>
public sealed record SquarePayout(
    string Id,
    DateTime ArrivalDate,
    decimal Amount,
    string Status,
    SquarePayoutMatch Match,
    DateTime? BankLineDate = null,
    string? BankLineDescription = null);
