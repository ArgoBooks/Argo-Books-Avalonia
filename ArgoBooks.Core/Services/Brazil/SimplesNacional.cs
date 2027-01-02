using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Brazil;

/// <summary>One tax inside the DAS and its share of the effective rate.</summary>
public sealed record SimplesShare(string Tax, decimal Percent);

/// <summary>A band of an annex: the 12-month revenue it covers, its nominal rate, the amount deducted and how the rate is shared out.</summary>
public sealed record SimplesBand(int Number, decimal UpTo, decimal Rate, decimal Deduction, IReadOnlyList<SimplesShare> Shares2026, IReadOnlyList<SimplesShare>? Shares2027);

/// <summary>A tax's part of a month's DAS.</summary>
public sealed record SimplesTax(string Tax, decimal Share, decimal EffectivePercent, decimal Amount);

/// <summary>The month's revenue whose ISS the DAS carries for one city, which the PGDAS-D declares city by city.</summary>
public sealed record SimplesIssCity(string CityCode, decimal Revenue, int Invoices);

/// <summary>A month's DAS worked out from the books, the way the PGDAS-D works it out.</summary>
public sealed record SimplesMonth(
    int Year,
    int Month,
    DateTime WindowFrom,
    DateTime WindowTo,
    decimal Rbt12,
    decimal Payroll12,
    decimal FatorR,
    SimplesAnnex Annex,
    SimplesBand Band,
    decimal EffectiveRate,
    decimal IssRate,
    decimal Revenue,
    decimal RevenueIssWithheld,
    int Invoices,
    int InvoicesIssWithheld,
    bool ReformShares,
    IReadOnlyList<SimplesTax> Taxes,
    decimal Total,
    DateTime Due,
    IReadOnlyList<SimplesIssCity> IssCities)
{
    public DateTime Period => new(Year, Month, 1);

    public decimal RevenueIssInDas => Revenue - RevenueIssWithheld;
}

/// <summary>
/// The Simples Nacional's monthly tax for a service company in Anexo III or V: the 12-month revenue (RBT12) and payroll pick the
/// annex by the Fator R and the band, the effective rate follows LC 123/2006 art. 18 § 1º-A, and revenue whose ISS the customer
/// withheld pays no ISS in the DAS (art. 21 § 4º VII).
/// </summary>
public static class SimplesNacional
{
    /// <summary>From this period CBS and IBS replace PIS and Cofins in the DAS, and the 12 months end a month earlier (Resolução CGSN 200/2026).</summary>
    public static readonly DateTime ReformStart = new(2027, 3, 1);

    public const decimal FatorRThreshold = 0.28m;

    private const decimal IssCap = 0.05m;

    /// <summary>The ISS rate a customer withholds at in the provider's first month of activity: the lowest ISS rate of Anexos III to V.</summary>
    public const decimal FirstMonthWithholdingRate = 2.00m;

    // Where the ISS share of Anexo III's faixa 5 would pass 5%, the excess goes to these taxes in these proportions (LC 123/2006 Anexo III, note).
    private static readonly SimplesShare[] IssExcess2026 = S(("IRPJ", 6.02m), ("CSLL", 5.26m), ("Cofins", 19.28m), ("PIS/Pasep", 4.18m), ("CPP", 65.26m));
    private static readonly SimplesShare[] IssExcess2027 = S(("IRPJ", 6.02m), ("CSLL", 5.26m), ("CBS", 23.20m), ("CPP", 65.26m), ("IBS", 0.26m));

    private static SimplesShare[] S(params (string Tax, decimal Percent)[] shares) => shares.Select(s => new SimplesShare(s.Tax, s.Percent)).ToArray();

    public static IReadOnlyList<SimplesBand> AnnexIII { get; } =
    [
        new(1, 180_000m, 0.06m, 0m,
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("Cofins", 12.82m), ("PIS/Pasep", 2.78m), ("CPP", 43.40m), ("ISS", 33.50m)),
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("CBS", 15.43m), ("IBS", 0.17m), ("CPP", 43.40m), ("ISS", 33.50m))),
        new(2, 360_000m, 0.112m, 9_360m,
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("Cofins", 14.05m), ("PIS/Pasep", 3.05m), ("CPP", 43.40m), ("ISS", 32.00m)),
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("CBS", 16.91m), ("IBS", 0.19m), ("CPP", 43.40m), ("ISS", 32.00m))),
        new(3, 720_000m, 0.135m, 17_640m,
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("Cofins", 13.64m), ("PIS/Pasep", 2.96m), ("CPP", 43.40m), ("ISS", 32.50m)),
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("CBS", 16.41m), ("IBS", 0.19m), ("CPP", 43.40m), ("ISS", 32.50m))),
        new(4, 1_800_000m, 0.16m, 35_640m,
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("Cofins", 13.64m), ("PIS/Pasep", 2.96m), ("CPP", 43.40m), ("ISS", 32.50m)),
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("CBS", 16.41m), ("IBS", 0.19m), ("CPP", 43.40m), ("ISS", 32.50m))),
        new(5, 3_600_000m, 0.21m, 125_640m,
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("Cofins", 12.82m), ("PIS/Pasep", 2.78m), ("CPP", 43.40m), ("ISS", 33.50m)),
            S(("IRPJ", 4.00m), ("CSLL", 3.50m), ("CBS", 15.43m), ("IBS", 0.17m), ("CPP", 43.40m), ("ISS", 33.50m))),
        new(6, 4_800_000m, 0.33m, 648_000m,
            S(("IRPJ", 35.00m), ("CSLL", 15.00m), ("Cofins", 16.03m), ("PIS/Pasep", 3.47m), ("CPP", 30.50m)),
            S(("IRPJ", 35.09m), ("CSLL", 15.04m), ("CBS", 19.29m), ("CPP", 30.58m))),
    ];

    // LC 227/2026 publishes Anexo V's 2027 shares too; until they are read from the law, a 2027 Anexo V month has no split.
    public static IReadOnlyList<SimplesBand> AnnexV { get; } =
    [
        new(1, 180_000m, 0.155m, 0m,
            S(("IRPJ", 25.00m), ("CSLL", 15.00m), ("Cofins", 14.10m), ("PIS/Pasep", 3.05m), ("CPP", 28.85m), ("ISS", 14.00m)), null),
        new(2, 360_000m, 0.18m, 4_500m,
            S(("IRPJ", 23.00m), ("CSLL", 15.00m), ("Cofins", 14.10m), ("PIS/Pasep", 3.05m), ("CPP", 27.85m), ("ISS", 17.00m)), null),
        new(3, 720_000m, 0.195m, 9_900m,
            S(("IRPJ", 24.00m), ("CSLL", 15.00m), ("Cofins", 14.92m), ("PIS/Pasep", 3.23m), ("CPP", 23.85m), ("ISS", 19.00m)), null),
        new(4, 1_800_000m, 0.205m, 17_100m,
            S(("IRPJ", 21.00m), ("CSLL", 15.00m), ("Cofins", 15.74m), ("PIS/Pasep", 3.41m), ("CPP", 23.85m), ("ISS", 21.00m)), null),
        new(5, 3_600_000m, 0.23m, 62_100m,
            S(("IRPJ", 23.00m), ("CSLL", 12.50m), ("Cofins", 14.10m), ("PIS/Pasep", 3.05m), ("CPP", 23.85m), ("ISS", 23.50m)), null),
        new(6, 4_800_000m, 0.305m, 540_000m,
            S(("IRPJ", 35.00m), ("CSLL", 15.50m), ("Cofins", 16.44m), ("PIS/Pasep", 3.56m), ("CPP", 29.50m)), null),
    ];

    /// <summary>The twelve months whose revenue and payroll set a period's band: the twelve before it, and from March 2027 the twelve before the month before it.</summary>
    public static (DateTime From, DateTime To) Window(int year, int month)
    {
        var period = new DateTime(year, month, 1);
        var end = period >= ReformStart ? period.AddMonths(-1) : period;
        return (end.AddMonths(-12), end.AddDays(-1));
    }

    /// <summary>The first month whose twelve months the books fully cover, which is the first the page can estimate.</summary>
    public static DateTime FirstEstimable(CompanyData data)
    {
        var first = Counted(data).Select(i => i.IssueDate).DefaultIfEmpty(DateTime.Today).Min();
        var start = new DateTime(first.Year, first.Month, 1);
        var candidate = start.AddMonths(12);
        while (Window(candidate.Year, candidate.Month).From < start)
            candidate = candidate.AddMonths(1);
        return candidate;
    }

    /// <summary>The DAS due date: the 20th of the next month, or the next bank working day when the 20th is not one.</summary>
    public static DateTime DueDate(int year, int month)
    {
        var due = new DateTime(year, month, 20).AddMonths(1);
        while (due.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || BrazilHolidays.IsNational(due))
            due = due.AddDays(1);
        return due;
    }

    /// <summary>The invoices whose NFS-e stands: issued, not cancelled and not replaced.</summary>
    public static IEnumerable<Invoice> Counted(CompanyData data) =>
        data.Invoices.Where(i => i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.Cancelled
                                 && i.EInvoice is not { Status: EInvoicing.Records.EInvoiceStatus.Rejected }
                                 && i.EInvoice?.Ids.NfseCancelledAt == null && i.EInvoice?.Ids.NfseReplacedBy == null);

    public static decimal RevenueBetween(CompanyData data, DateTime from, DateTime to) =>
        Counted(data).Where(i => i.IssueDate.Date >= from && i.IssueDate.Date <= to).Sum(i => i.Subtotal);

    public static decimal PayrollBetween(CompanyData data, DateTime from, DateTime to)
    {
        var categories = data.Settings.Company.Brazil?.PayrollCategories ?? [];
        return data.Expenses.Where(e => e.Date.Date >= from && e.Date.Date <= to && CategoryOf(data, e) is { } category && categories.Contains(category))
            .Sum(e => e.Amount);
    }

    /// <summary>An expense's category, which comes from the product on its first line, as the books' reports take it.</summary>
    public static string? CategoryOf(CompanyData data, Expense expense) =>
        expense.LineItems.Select(l => string.IsNullOrEmpty(l.ProductId) ? null : data.GetProduct(l.ProductId)?.CategoryId).FirstOrDefault(c => !string.IsNullOrEmpty(c));

    public static SimplesMonth For(CompanyData data, int year, int month)
    {
        var company = data.Settings.Company.Brazil ?? new CompanyBrazil();
        var (from, to) = Window(year, month);
        var rbt12 = RevenueBetween(data, from, to);
        var payroll = PayrollBetween(data, from, to);
        var fatorR = rbt12 == 0 ? 0m : payroll / rbt12;
        var annex = !company.FatorR || fatorR >= FatorRThreshold ? SimplesAnnex.III : SimplesAnnex.V;
        var bands = annex == SimplesAnnex.III ? AnnexIII : AnnexV;
        var band = bands.FirstOrDefault(b => rbt12 <= b.UpTo) ?? bands[^1];
        var effective = rbt12 == 0 ? band.Rate : (rbt12 * band.Rate - band.Deduction) / rbt12;
        var reform = new DateTime(year, month, 1) >= ReformStart;
        var shares = (reform ? band.Shares2027 : band.Shares2026) ?? band.Shares2026;
        var issShare = shares.FirstOrDefault(s => s.Tax == "ISS")?.Percent / 100m ?? 0m;
        var issRate = Math.Min(effective * issShare, IssCap);
        var excess = effective * issShare - issRate;
        var excessShares = reform && band.Shares2027 != null ? IssExcess2027 : IssExcess2026;

        var start = new DateTime(year, month, 1);
        var invoices = Counted(data).Where(i => i.IssueDate >= start && i.IssueDate < start.AddMonths(1)).ToList();
        var revenue = invoices.Sum(i => i.Subtotal);
        var withheld = invoices.Where(i => i.Brazil?.IssWithheld == true).ToList();
        var withheldRevenue = withheld.Sum(i => i.Subtotal);
        var home = BrazilCompany.HomeCity(data);
        var issCities = invoices.Where(i => i.Brazil?.IssWithheld != true)
            .GroupBy(i => string.IsNullOrEmpty(i.Brazil?.IssCityCode) ? home : i.Brazil!.IssCityCode)
            .Select(g => new SimplesIssCity(g.Key, g.Sum(i => i.Subtotal), g.Count()))
            .OrderBy(c => c.CityCode == home ? 0 : 1).ThenByDescending(c => c.Revenue).ToList();

        var taxes = new List<SimplesTax>();
        foreach (var share in shares)
        {
            var percent = effective * share.Percent / 100m;
            if (share.Tax == "ISS")
                percent = issRate;
            else if (excess > 0)
                percent += excess * (excessShares.FirstOrDefault(s => s.Tax == share.Tax)?.Percent ?? 0m) / 100m;
            var baseAmount = share.Tax == "ISS" ? revenue - withheldRevenue : revenue;
            taxes.Add(new SimplesTax(share.Tax, share.Percent, percent, Math.Round(baseAmount * percent, 2, MidpointRounding.AwayFromZero)));
        }
        return new SimplesMonth(year, month, from, to, rbt12, payroll, fatorR, annex, band, effective, issRate, revenue, withheldRevenue,
            invoices.Count, withheld.Count, reform && band.Shares2027 != null, taxes, taxes.Sum(t => t.Amount), DueDate(year, month), issCities);
    }

    /// <summary>The ISS rate a Simples company states on an NFS-e whose ISS the customer withholds: its effective ISS rate of the month before, to two places, or 2% in its first month of activity (LC 123/2006 art. 21 § 4º I and IV).</summary>
    public static decimal WithholdingRate(CompanyData data, DateTime issued)
    {
        if (data.Settings.Company.Brazil?.SimplesSince is { } since && since.Year == issued.Year && since.Month == issued.Month)
            return FirstMonthWithholdingRate;
        var before = new DateTime(issued.Year, issued.Month, 1).AddMonths(-1);
        var month = For(data, before.Year, before.Month);
        return Math.Round(month.IssRate * 100m, 2, MidpointRounding.AwayFromZero);
    }

    public static DasPayment? Paid(CompanyData data, int year, int month) =>
        data.Settings.Company.Brazil?.DasPayments.FirstOrDefault(p => p.Year == year && p.Month == month);
}

/// <summary>Brazil's national bank holidays, which move a DAS due date to the next working day.</summary>
public static class BrazilHolidays
{
    public static bool IsNational(DateTime day) =>
        (day.Month, day.Day) is (1, 1) or (4, 21) or (5, 1) or (9, 7) or (10, 12) or (11, 2) or (11, 15) or (11, 20) or (12, 25)
        || Easter(day.Year) is var easter && (day == easter.AddDays(-48) || day == easter.AddDays(-47) || day == easter.AddDays(-2) || day == easter.AddDays(60));

    private static DateTime Easter(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }
}
