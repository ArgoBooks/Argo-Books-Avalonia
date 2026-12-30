using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>How a figure of a filed return differs from the books now.</summary>
public enum GstChangeKind
{
    Added,
    Removed,
    Changed
}

/// <summary>A figure of a filed return that the books now give differently: a document added, removed or changed, or a total that moved.</summary>
public sealed record GstLineChange(string Key, string Label, GstChangeKind Kind, decimal? Filed, decimal? Now, bool IsDocument)
{
    public decimal? FiledTaxable { get; init; }

    public decimal? NowTaxable { get; init; }
}

/// <summary>What the business enters when it marks a GST return as filed.</summary>
public sealed record GstFilingDetails(DateTime FiledOn, string? Arn = null, string? Challan = null, string? PaidFrom = null, bool BySms = false);

/// <summary>The GST returns a business has marked as filed, the copies of the figures they were filed with, and what has changed in the books since.</summary>
public static class GstFilings
{
    /// <summary>The returns filed for the registration.</summary>
    public static IEnumerable<GstFiledReturn> Of(CompanyData data, TaxRegistration reg) =>
        data.GstFiledReturns?.Where(f => f.RegistrationId == reg.Id) ?? [];

    /// <summary>The record of a return filed for the period, or null when it isn't filed.</summary>
    public static GstFiledReturn? Find(CompanyData data, TaxRegistration reg, ScheduledReturn ret) =>
        Of(data, reg).LastOrDefault(f => string.Equals(f.ReturnId, ret.Rule.Id, StringComparison.OrdinalIgnoreCase)
            && f.PeriodStart.Date == ret.PeriodStart.Date && f.PeriodEnd.Date == ret.PeriodEnd.Date);

    /// <summary>The sales tax payment recorded for a GSTR-3B's or CMP-08's period, including one recorded on the Sales Tax page before the GST Returns page existed.</summary>
    public static SalesTaxFiling? PaymentFor(CompanyData data, TaxRegistration reg, ScheduledReturn ret, GstFiledReturn? filed = null)
    {
        if (filed?.SalesTaxFilingId is { } id)
        {
            return data.SalesTaxFilings.FirstOrDefault(f => f.Id == id);
        }

        return PaysTax(ret.Rule.Id)
            ? SalesTaxPeriods.FilingsOf(data, reg).FirstOrDefault(f => f.PeriodStart.Date == ret.PeriodStart.Date && f.PeriodEnd.Date == ret.PeriodEnd.Date)
            : null;
    }

    /// <summary>True for the returns that settle the period's tax, which the Sales Tax page's payment record stands for: GSTR-3B and CMP-08.</summary>
    public static bool PaysTax(string returnId) => returnId is "gstr-3b" or "cmp-08";

    /// <summary>The next id for a filed return, GST-001 on, past the highest one on file.</summary>
    public static string NextId(CompanyData data)
    {
        int highest = (data.GstFiledReturns ?? [])
            .Select(f => f.Id.StartsWith("GST-", StringComparison.Ordinal) && int.TryParse(f.Id.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        return $"GST-{highest + 1:D3}";
    }

    /// <summary>The record of a return filed with the figures it has now; a GSTR-3B or CMP-08 also gets the sales tax payment that locks the period, unless one is already recorded, and a PMT-06 gets a payment that counts as paid without locking anything.</summary>
    public static (GstFiledReturn Filed, SalesTaxFiling? Payment) Record(CompanyData data, TaxRegistration reg, ScheduledReturn ret, GstReturnFigures figures,
        GstFilingDetails details, bool nil = false, SalesTaxRulesService? rules = null)
    {
        var filed = new GstFiledReturn
        {
            Id = NextId(data),
            ReturnId = ret.Rule.Id,
            Name = ret.Rule.Name,
            RegistrationId = reg.Id,
            PeriodStart = ret.PeriodStart,
            PeriodEnd = ret.PeriodEnd,
            Frequency = ret.Rule.Due.Frequency,
            DueDate = ret.Due,
            FiledOn = details.FiledOn.Date,
            Arn = Trimmed(details.Arn),
            Challan = Trimmed(details.Challan),
            Nil = nil,
            BySms = details.BySms,
            Amount = figures.AmountKind == GstAmountKind.None ? null : figures.Amount,
            Lines = figures.Lines.Select(l => new GstFiledLine
            {
                Key = l.Key, Label = l.Label, Amount = l.Amount, Taxable = l.Taxable, Document = l.IsDocument, Facts = FiledFacts(l.Facts)
            }).ToList()
        };

        SalesTaxFiling? payment = null;
        if (PaysTax(ret.Rule.Id) && PaymentFor(data, reg, ret) == null)
        {
            payment = SalesTaxReturns.NewFiling(data, reg, new SalesTaxPeriods.Period(ret.PeriodStart, ret.PeriodEnd, ret.Due), rules);
            payment.Id = new IdGenerator(data).NextSalesTaxFilingId();
            payment.Owed = figures.Amount ?? 0m;
            payment.PaidDate = details.FiledOn.Date;
            payment.PaymentMethod = details.PaidFrom ?? string.Empty;
            payment.ConfirmationNumber = Trimmed(details.Challan) ?? Trimmed(details.Arn) ?? string.Empty;
            filed.SalesTaxFilingId = payment.Id;
        }
        else if (ret.Rule.Id == "pmt-06" && figures.Amount is > 0m and var deposit)
        {
            payment = new SalesTaxFiling
            {
                Id = new IdGenerator(data).NextSalesTaxFilingId(),
                Frequency = Enums.SalesTaxFrequency.Monthly,
                PeriodStart = ret.PeriodStart,
                PeriodEnd = ret.PeriodEnd,
                DueDate = ret.Due,
                Currency = SalesTaxRegistrations.CurrencyOf(data, reg, rules),
                RegistrationIds = [reg.Id],
                FilingMethodId = reg.FilingMethodId,
                Owed = deposit,
                PaidAhead = true,
                PaidDate = details.FiledOn.Date,
                PaymentMethod = details.PaidFrom ?? string.Empty,
                ConfirmationNumber = Trimmed(details.Challan) ?? string.Empty
            };
            filed.SalesTaxFilingId = payment.Id;
        }

        return (filed, payment);
    }

    /// <summary>Puts a filed return, and the payment made with it, into the books.</summary>
    public static void Add(CompanyData data, GstFiledReturn filed, SalesTaxFiling? payment)
    {
        (data.GstFiledReturns ??= []).Add(filed);
        if (payment != null)
        {
            data.SalesTaxFilings.RestoreRecord(payment);
        }
    }

    /// <summary>Takes a filed return, and the payment made with it, out of the books.</summary>
    public static void Remove(CompanyData data, GstFiledReturn filed, SalesTaxFiling? payment)
    {
        data.GstFiledReturns?.Remove(filed);
        if (data.GstFiledReturns is { Count: 0 })
        {
            data.GstFiledReturns = null;
        }

        if (payment != null)
        {
            data.SalesTaxFilings.RemoveRecord(payment);
        }
    }

    /// <summary>The documents added, removed or changed since a return was filed, including a GSTR-1 document reported differently, then the totals that moved, to the rupee so paise from a new exchange rate don't count.</summary>
    public static IReadOnlyList<GstLineChange> Changes(GstFiledReturn filed, GstReturnFigures now)
    {
        // A GSTR-3B's record of which purchases it claimed, and its copy of each table, are not the totals the page compares.
        var filedLines = filed.Lines.Where(l => !Gstr3bRecord(l.Key)).ToList();
        var nowLines = now.Lines.Where(l => !Gstr3bRecord(l.Key)).ToList();
        var before = filedLines.GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.Last());
        var after = nowLines.GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.Last());
        var changes = new List<GstLineChange>();
        foreach (GstReturnLine line in nowLines.Where(l => l.IsDocument))
        {
            if (!before.TryGetValue(line.Key, out var was))
            {
                changes.Add(new GstLineChange(line.Key, line.Label, GstChangeKind.Added, null, line.Amount, true) { NowTaxable = line.Taxable });
            }
            else if (Rupees(was.Amount) != Rupees(line.Amount) || Rupees(was.Taxable ?? 0m) != Rupees(line.Taxable ?? 0m)
                || !Gstr1Amendments.SameFacts(was.Facts, FiledFacts(line.Facts)))
            {
                changes.Add(new GstLineChange(line.Key, line.Label, GstChangeKind.Changed, was.Amount, line.Amount, true)
                    { FiledTaxable = was.Taxable, NowTaxable = line.Taxable });
            }
        }

        foreach (GstFiledLine line in filedLines.Where(l => l.Document && !after.ContainsKey(l.Key)))
        {
            changes.Add(new GstLineChange(line.Key, line.Label, GstChangeKind.Removed, line.Amount, null, true) { FiledTaxable = line.Taxable });
        }

        foreach (GstFiledLine line in filedLines.Where(l => !l.Document))
        {
            decimal? current = after.TryGetValue(line.Key, out var match) ? match.Amount : null;
            if (Rupees(line.Amount) != Rupees(current ?? 0m))
            {
                changes.Add(new GstLineChange(line.Key, line.Label, GstChangeKind.Changed, line.Amount, current ?? 0m, false));
            }
        }

        foreach (GstReturnLine line in nowLines.Where(l => !l.IsDocument && !before.ContainsKey(l.Key) && Rupees(l.Amount) != 0))
        {
            changes.Add(new GstLineChange(line.Key, line.Label, GstChangeKind.Changed, 0m, line.Amount, false));
        }

        return changes;
    }

    private static bool Gstr3bRecord(string key) =>
        key.StartsWith(Gstr3b.ClaimPrefix, StringComparison.Ordinal) || key.StartsWith(Gstr3b.FormPrefix, StringComparison.Ordinal);

    /// <summary>How many changes the page counts: the documents that changed, or the totals when the return keeps no documents.</summary>
    public static int CountOf(IReadOnlyList<GstLineChange> changes) =>
        changes.Any(c => c.IsDocument) ? changes.Count(c => c.IsDocument) : changes.Count;

    private static decimal Rupees(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    internal static GstFiledFacts? FiledFacts(GstDocumentFacts? facts) => facts == null ? null : new GstFiledFacts
    {
        Table = facts.Table, Number = facts.Number, Date = facts.Date, Gstin = facts.Gstin, PlaceOfSupply = facts.PlaceOfSupply, ReverseCharge = facts.ReverseCharge,
        Lines = facts.Lines.Select(l => new GstFiledFactLine
        {
            Hsn = l.Hsn, Rate = l.Rate, Taxable = l.Taxable, Igst = l.Tax.Igst, Cgst = l.Tax.Cgst, Sgst = l.Tax.Sgst
        }).ToList()
    };
}

/// <summary>The SMS that files a nil GSTR-1, GSTR-3B or CMP-08: sent to 14409 from the mobile number registered on the GST portal, then confirmed with the code it texts back.</summary>
public static class GstNilSms
{
    public const string Number = "14409";

    /// <summary>The portal's code for a return it takes by SMS, or null for one it doesn't, such as IFF or GSTR-9.</summary>
    public static string? CodeOf(string returnId) => returnId switch
    {
        "gstr-1" => "R1",
        "gstr-3b" => "3B",
        "cmp-08" => "C8",
        _ => null
    };

    /// <summary>The message to send, such as NIL 3B 27AKXPD4821M1ZM 052026; a quarter is named by its last month.</summary>
    public static string? Message(string returnId, string? gstin, DateTime periodEnd) =>
        CodeOf(returnId) is { } code && !string.IsNullOrWhiteSpace(gstin)
            ? $"NIL {code} {gstin.Trim().ToUpperInvariant()} {periodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture)}"
            : null;

    /// <summary>The start of the confirmation, such as CNF 3B, which the 6-digit code the portal texts back follows.</summary>
    public static string? Confirmation(string returnId) => CodeOf(returnId) is { } code ? $"CNF {code}" : null;
}
