using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>What one sale or refund owes under a simplified scheme and the tax the business keeps, in USD; a refund's amounts are below zero.</summary>
public record SchemeSale(string RevenueId, DateTime Date, decimal OwedUSD, decimal KeptUSD);

/// <summary>What simplified schemes such as the Quick Method or a flat rate scheme owe on each sale, and the tax they let the business keep (docs/Calculations.md Rule 1).</summary>
public static class SalesTaxSchemes
{
    /// <summary>Each sale and refund the registration's scheme counts, on the day its basis counts it, or none when it files by the regular method.</summary>
    public static IReadOnlyList<SchemeSale> PerSale(CompanyData data, TaxRegistration reg, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        return MethodOf(reg, rules) is { } method
            ? Entries(data, reg, method, rules)
                .Where(e => !e.Pending)
                .Select(e => new SchemeSale(e.RevenueId, e.Date, e.Owed * e.UsdPerUnit, e.Kept * e.UsdPerUnit))
                .ToList()
            : [];
    }

    /// <summary>The tax simplified schemes let the business keep, in USD by the day each sale or refund counts; with collectedOnly, only for sales that are paid.</summary>
    public static Dictionary<DateTime, decimal> KeptByDayUSD(CompanyData data, DateTime start, DateTime end, SalesTaxRulesService? rules = null,
        bool collectedOnly = false) =>
        Kept(data, start, end, rules, collectedOnly)
            .GroupBy(k => k.Date.Date)
            .ToDictionary(g => g.Key, g => g.Sum(k => k.KeptUSD));

    /// <summary>The tax kept in the range and the part of it the method's own credit makes up, such as the Quick Method's 1% credit, in USD by day, under the name of each scheme the company's registrations use.</summary>
    internal static Dictionary<string, Dictionary<DateTime, (decimal Kept, decimal Credit)>> KeptByMethodUSD(CompanyData data, DateTime start, DateTime end,
        SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        var byMethod = SalesTaxRegistrations.Of(data)
            .Select(reg => MethodOf(reg, rules)?.Name)
            .OfType<string>()
            .Distinct()
            .ToDictionary(name => name, _ => new Dictionary<DateTime, (decimal Kept, decimal Credit)>());
        foreach ((string method, DateTime date, decimal keptUSD, decimal creditUSD) in Kept(data, start, end, rules, collectedOnly: false))
        {
            Dictionary<DateTime, (decimal Kept, decimal Credit)> days = byMethod[method];
            (decimal kept, decimal credit) = days.GetValueOrDefault(date.Date);
            days[date.Date] = (kept + keptUSD, credit + creditUSD);
        }

        return byMethod;
    }

    private static IEnumerable<(string Method, DateTime Date, decimal KeptUSD, decimal CreditUSD)> Kept(CompanyData data, DateTime start, DateTime end,
        SalesTaxRulesService? rules, bool collectedOnly)
    {
        rules ??= SalesTaxRulesService.Shared;
        Dictionary<string, Revenue>? revenues = null;
        foreach (TaxRegistration reg in SalesTaxRegistrations.Of(data))
        {
            if (MethodOf(reg, rules) is not { } method)
            {
                continue;
            }

            revenues ??= data.Revenues.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (SchemeEntry entry in Entries(data, reg, method, rules))
            {
                if (entry.Pending || entry.Date < start || entry.Date > end)
                {
                    continue;
                }

                // Profit counts a sale once it is paid, so the tax kept on it waits as well.
                if (collectedOnly && !(revenues.GetValueOrDefault(entry.RevenueId) is { } revenue && RevenueAggregator.IsCollected(revenue)))
                {
                    continue;
                }

                yield return (method.Name, entry.Date, entry.Kept * entry.UsdPerUnit, entry.MethodCredit * entry.UsdPerUnit);
            }
        }
    }

    /// <summary>The simplified scheme the registration files under, or null for the regular method, a One Stop Shop registration or an unchecked country.</summary>
    internal static FilingMethodRule? MethodOf(TaxRegistration reg, SalesTaxRulesService rules) =>
        !reg.IsOss && SalesTaxRegistrations.RulesOf(reg, rules)?.FilingMethods.FirstOrDefault(m => m.Id == reg.FilingMethodId) is
            { Kind: not FilingMethodKind.Regular } method
            ? method
            : null;

    /// <summary>One sale's or refund's scheme amounts in the registration's currency, and what one unit of that currency is in USD; MethodCredit is the part of Credit from the method's own credit percent.</summary>
    internal sealed record SchemeEntry(string RevenueId, DateTime Date, decimal Tax, decimal Remittance, decimal Credit, decimal UsdPerUnit, bool Pending,
        decimal MethodCredit = 0m)
    {
        public decimal Owed => Remittance - Credit;

        public decimal Kept => Tax - Owed;
    }

    /// <summary>Every sale and refund the registration counts, worked out under its scheme in date order so each tax year's credit runs out in turn.</summary>
    internal static List<SchemeEntry> Entries(CompanyData data, TaxRegistration reg, FilingMethodRule method, SalesTaxRulesService rules) =>
        Worked(data, reg, method, rules)
            .Select(s => new SchemeEntry(s.Sale.RevenueId ?? string.Empty, s.Sale.Date,
                s.Pieces.Sum(p => p.Tax), s.Pieces.Sum(p => p.Remittance), s.Pieces.Sum(p => p.Credit), s.UsdPerUnit, s.Pending, s.Pieces.Sum(p => p.MethodCredit)))
            .ToList();

    /// <summary>The scheme's figures on the sales and refunds in a period for each pool of parts that are one tax, such as GST with HST apart from Quebec's QST, in the registration's currency.</summary>
    internal static Dictionary<string, SchemePool> Pools(CompanyData data, TaxRegistration reg, FilingMethodRule method, SalesTaxRulesService rules,
        SalesTaxPeriods.Period period)
    {
        var pools = new Dictionary<string, SchemePool>();
        bool pending = false;
        foreach (var sale in Worked(data, reg, method, rules).Where(s => s.Sale.Date.Date >= period.Start && s.Sale.Date.Date <= period.End))
        {
            pending |= sale.Pending;
            foreach (Piece piece in sale.Pieces)
            {
                SchemePool before = pools.GetValueOrDefault(piece.Pool) ?? new SchemePool(piece.Pool, 0m, 0m, 0m, 0m);
                pools[piece.Pool] = before with
                {
                    Base = before.Base + (piece.Row != null ? piece.Base : 0m), Remittance = before.Remittance + piece.Remittance,
                    Credit = before.Credit + piece.Credit, MethodCredit = before.MethodCredit + piece.MethodCredit
                };
            }
        }

        return pending ? pools.ToDictionary(p => p.Key, p => p.Value with { Pending = true }) : pools;
    }

    private static List<(SalesTaxReturns.CountedSale Sale, List<Piece> Pieces, decimal UsdPerUnit, bool Pending)> Worked(CompanyData data, TaxRegistration reg,
        FilingMethodRule method, SalesTaxRulesService rules)
    {
        SalesTaxRules? file = SalesTaxRegistrations.RulesOf(reg, rules);
        string currency = SalesTaxRegistrations.CurrencyOf(data, reg, rules);
        Func<RecordedTaxPart, bool> owes = SalesTaxReturns.OwedTo(data, reg, rules);

        var sales = new List<(SalesTaxReturns.CountedSale Sale, List<Piece> Pieces, decimal UsdPerUnit, bool Pending)>();
        foreach (SalesTaxReturns.CountedSale sale in SalesTaxReturns.Sales(data, reg, rules).OrderBy(s => s.Date))
        {
            List<RecordedTaxPart> parts = sale.Parts.Where(owes).ToList();
            if (parts.Count == 0)
            {
                continue;
            }

            // The rate turns one unit of the record's currency into the registration's, and the scheme is worked out in that currency.
            if (sale.Unconverted || SalesTaxReturns.InCurrency(1m, sale.Currency, sale.WaitingForRate, sale.UsdPerUnit, sale.Date, currency) is not { } rate)
            {
                sales.Add((sale, [], 0m, true));
                continue;
            }

            decimal sign = sale.IsRefund ? -1m : 1m;
            List<Piece> pieces = parts.Select(p => new Piece(p.PartId, file?.Part(p.PartId)?.AgencyId ?? p.PartId, sale.Date, p.Percent,
                sign * p.Amount * rate, sign * BaseOf(method, p) * rate)).ToList();
            sales.Add((sale, pieces, rate == 0 ? 0m : sale.UsdPerUnit / rate, false));
        }

        List<Piece> all = sales.SelectMany(s => s.Pieces).ToList();
        ChooseRates(all, method, reg, RegionCodes.Normalize(data.Settings.Company.Country, data.Settings.Company.ProvinceState));
        foreach (Piece piece in all)
        {
            Remit(piece, method, reg);
        }

        TakeCredits(all, method, reg);

        return sales;
    }

    /// <summary>A scheme's totals for one pool in a period: the sales its rates apply to, its amount, its whole credit and the part of that credit from the method's own credit percent.</summary>
    internal sealed record SchemePool(string Pool, decimal Base, decimal Remittance, decimal Credit, decimal MethodCredit, bool Pending = false);

    /// <summary>What a scheme's rate applies to on one part: the sale with that part's tax, the sale alone, or the tax.</summary>
    private static decimal BaseOf(FilingMethodRule method, RecordedTaxPart part) => method.Base switch
    {
        FilingMethodRule.TaxExcluded => part.Taxable,
        FilingMethodRule.Tax => part.Amount,
        FilingMethodRule.TaxIncluded => part.Taxable + part.Amount,
        _ => method.Kind == FilingMethodKind.DeemedPurchaseShare ? part.Amount : part.Taxable + part.Amount
    };

    /// <summary>Picks each piece's rate row: the one for its own part, or under a dominant share such as CRA RC4058's 90% rule the one for the largest part at the rate that holds that share of the pool's sales in the reporting period.</summary>
    private static void ChooseRates(List<Piece> pieces, FilingMethodRule method, TaxRegistration reg, string? region)
    {
        string? option = OptionOf(method, reg);
        foreach (var group in pieces.GroupBy(p => (p.Pool, SalesTaxPeriods.Containing(p.Date, reg.Frequency, yearStartMonth: YearStartMonth(reg)).Start)))
        {
            string? dominant = method.DominantShare is { } share ? DominantPart(group.ToList(), share) : null;
            foreach (Piece piece in group)
            {
                // An untaxed sale isn't an eligible supply for the dominant rate, so it keeps its own row.
                piece.Row = (dominant == null || piece.Percent == 0 ? null : RowFor(method, option, region, dominant, piece.Date))
                            ?? RowFor(method, option, region, piece.PartId, piece.Date);
            }
        }
    }

    /// <summary>The largest part at the rate whose sales reach the share of the pool's sales, or null when no rate does or only one rate is present.</summary>
    private static string? DominantPart(List<Piece> pool, decimal share)
    {
        // GST and HST are one tax at rates set by province, so provinces at one rate count together, as RC4058's 90% rule counts them.
        var byRate = pool.Where(p => p.Base > 0 && p.Percent != 0).GroupBy(p => p.Percent).Select(g => (Parts: g.ToList(), Base: g.Sum(p => p.Base))).ToList();
        if (byRate.Count < 2)
        {
            return null;
        }

        var top = byRate.MaxBy(r => r.Base);
        if (top.Base < byRate.Sum(r => r.Base) * share / 100m)
        {
            return null;
        }

        return top.Parts.GroupBy(p => p.PartId)
            .Select(g => (PartId: g.Key, Base: g.Sum(p => p.Base)))
            .OrderByDescending(p => p.Base)
            .ThenBy(p => p.PartId, StringComparer.Ordinal)
            .First().PartId;
    }

    /// <summary>The scheme's amount on a piece; a piece with no rate for its date owes all its tax, as under the regular method.</summary>
    private static void Remit(Piece piece, FilingMethodRule method, TaxRegistration reg)
    {
        if (piece.Row is not { } row)
        {
            piece.Remittance = piece.Tax;
            return;
        }

        if (method.Kind == FilingMethodKind.DeemedPurchaseShare)
        {
            piece.Remittance = piece.Base * (100m - row.Percent) / 100m;
            return;
        }

        bool firstYear = reg.SchemeStart is { } started && piece.Date.Date >= started.Date && piece.Date.Date < started.Date.AddYears(1);
        decimal percent = Math.Max(0m, row.Percent - (firstYear ? method.FirstYearReductionPoints ?? 0m : 0m));
        piece.Remittance = piece.Base * percent / 100m;
        piece.Credit += piece.Base * (row.UncappedCreditPercent ?? 0m) / 100m;
    }

    /// <summary>Takes the method's credit off each piece in date order, on the bases each tax year counts up to the credit limit; a refund lowers the count and gives back credit it used.</summary>
    private static void TakeCredits(List<Piece> pieces, FilingMethodRule method, TaxRegistration reg)
    {
        if (method.CreditPercent is not { } creditPercent)
        {
            return;
        }

        var counted = new Dictionary<(string Pool, DateTime Year), decimal>();
        foreach (Piece piece in pieces.Where(p => p.Row != null))
        {
            decimal? limit = piece.Row!.CreditLimit ?? method.CreditLimit;
            decimal Within(decimal bases) => limit is { } most ? Math.Clamp(bases, 0m, most) : Math.Max(0m, bases);

            var key = (piece.Pool, TaxYearStart(piece.Date, YearStartMonth(reg)));
            decimal before = counted.GetValueOrDefault(key);
            decimal after = before + piece.Base;
            counted[key] = after;
            decimal credit = creditPercent * (Within(after) - Within(before)) / 100m;
            piece.Credit += credit;
            piece.MethodCredit += credit;
        }
    }

    /// <summary>Whether the scheme has a rate for the registration's option in the region on the date; on a date it has none for, the registration files as under the regular method.</summary>
    internal static bool HasRateOn(FilingMethodRule method, TaxRegistration reg, string? region, DateTime date)
    {
        string? option = OptionOf(method, reg);
        return method.Rates.Any(r => string.Equals(r.Option, option, StringComparison.OrdinalIgnoreCase)
                                     && (r.Region == null || string.Equals(r.Region, region, StringComparison.OrdinalIgnoreCase))
                                     && r.From.Date <= date.Date);
    }

    private static SchemeRateRule? RowFor(FilingMethodRule method, string? option, string? region, string partId, DateTime date) =>
        method.Rates
            .Where(r => string.Equals(r.Option, option, StringComparison.OrdinalIgnoreCase)
                        && (r.Region == null || string.Equals(r.Region, region, StringComparison.OrdinalIgnoreCase))
                        && (r.PartId == null || r.PartId == partId)
                        && r.From.Date <= date.Date)
            .MaxBy(r => r.From);

    // A method with a single option needs no choice, so a registration that never picked one still has its rate.
    private static string? OptionOf(FilingMethodRule method, TaxRegistration reg) =>
        string.IsNullOrEmpty(reg.SchemeOption) && method.Rates.Select(r => r.Option).Distinct().Count() == 1
            ? method.Rates[0].Option
            : reg.SchemeOption;

    private static int YearStartMonth(TaxRegistration reg) => reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 1;

    private static DateTime TaxYearStart(DateTime date, int yearStartMonth) =>
        new(date.Month >= yearStartMonth ? date.Year : date.Year - 1, yearStartMonth, 1);

    /// <summary>One part of a sale or refund in the registration's currency; Pool groups the parts that are one tax, such as GST and HST, which share a credit limit.</summary>
    private sealed class Piece(string partId, string pool, DateTime date, decimal percent, decimal tax, decimal @base)
    {
        public string PartId { get; } = partId;
        public string Pool { get; } = pool;
        public DateTime Date { get; } = date;
        public decimal Percent { get; } = percent;
        public decimal Tax { get; } = tax;
        public decimal Base { get; } = @base;
        public SchemeRateRule? Row { get; set; }
        public decimal Remittance { get; set; }
        public decimal Credit { get; set; }
        public decimal MethodCredit { get; set; }
    }
}
