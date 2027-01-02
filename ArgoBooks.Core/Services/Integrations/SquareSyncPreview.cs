using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What a Square sync would bring in: each location's days and the payouts, all in the seller's currency.</summary>
public sealed record SquareSyncPreview(
    string Currency,
    IReadOnlyList<SquareDay> Days,
    IReadOnlyList<SquarePayout> Payouts,
    IReadOnlyList<DateTime>? ClosedDays = null,
    int TaxesAdded = 0)
{
    public bool HasActivity => Days.Count > 0 || Payouts.Count > 0;

    /// <summary>How many of the days replace a sale Square sent before, because late orders or refunds changed them.</summary>
    public int UpdatedDays => Days.Count(d => d.Detail?.Replaces == true);

    /// <summary>The preview without the days in a filed sales tax period, and how many days were left out.</summary>
    public SquareSyncPreview WithoutFiledPeriods(CompanyData data, out int leftOut)
    {
        var open = Days.Where(d => !FiledPeriodLock.IsLocked(data, d.Date)).ToList();
        leftOut = Days.Count - open.Count;
        return leftOut == 0 ? this : this with { Days = open };
    }

    /// <summary>Every amount the import converts, each at its own day, so the exchange rates can be fetched first.</summary>
    public IReadOnlyList<IncomingAmount> RateAmounts =>
        Days.SelectMany(d => new[]
            {
                new IncomingAmount(d.GrossSales - d.Discounts + d.Tax + d.RefundTax + d.Tips, Currency, d.Date),
                new IncomingAmount(d.Refunds + d.RefundTax, Currency, d.Date),
                new IncomingAmount(d.CardFees, Currency, d.Date)
            })
            .Where(a => a.Amount != 0)
            .ToList();

    public static SquareSyncPreview Empty(string currency) => new(currency, [], []);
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
    decimal CardFees,
    decimal RefundTax = 0,
    decimal ServiceCharges = 0,
    SquareDayDetail? Detail = null)
{
    /// <summary>What the day's sale keeps before tax: gross sales less discounts and refunds.</summary>
    public decimal NetSales => GrossSales - Discounts - Refunds;
}

/// <summary>What the day's sale is made of: a line per item sold and per service charge, each with the Square taxes on it.</summary>
public sealed record SquareDayDetail(
    string LocationId,
    IReadOnlyList<SquareSaleLine> Lines,
    IReadOnlyList<SquareTaxRate> Taxes,
    decimal OrderDiscount,
    decimal RefundTotal,
    string Fingerprint,
    bool Replaces = false);

/// <summary>An item or service charge the day sold, before tax, with the discount taken off it and the tax Square charged on it.</summary>
public sealed record SquareSaleLine(
    string ProductName,
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal Discount,
    IReadOnlyList<SquareLineTax> Taxes,
    bool IsServiceCharge = false)
{
    public decimal Subtotal => Quantity * UnitPrice - Discount;

    public decimal Tax => Taxes.Sum(t => t.Amount);
}

/// <summary>The part of a line's tax one Square tax charged.</summary>
public sealed record SquareLineTax(string Key, decimal Amount);

/// <summary>A tax the seller set up in Square, by its catalog id or, for a tax typed at the till, its name and rate.</summary>
public sealed record SquareTaxRate(string Key, string Name, decimal Percent);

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
    string? BankLineDescription = null,
    string? Currency = null);
