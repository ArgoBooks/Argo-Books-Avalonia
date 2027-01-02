using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>A flat tax payment taken off the books, with what it takes to put it back.</summary>
public sealed class CzechFlatTaxRemoval
{
    internal CzechFlatTaxRemoval(CzechFlatTaxPayment payment, OwnerMoneyEntry? entry, List<(BankStatementLine Line, BankLineMatchStatus Status, DateTime? Date, double Confidence)> lines)
    {
        Payment = payment;
        Entry = entry;
        Lines = lines;
    }

    public CzechFlatTaxPayment Payment { get; }

    public OwnerMoneyEntry? Entry { get; }

    internal List<(BankStatementLine Line, BankLineMatchStatus Status, DateTime? Date, double Confidence)> Lines { get; }
}

/// <summary>Records the monthly flat tax payments as owner money taken out, since § 25(1)(g), (s) and (u) of the Income Tax Act keep the owner's own income tax and insurance out of business expenses.</summary>
public static class CzechFlatTaxPayments
{
    /// <summary>The currency every flat tax payment is made in.</summary>
    public const string Currency = "CZK";

    /// <summary>Records a month as paid on a day, with an owner money entry for the money that left the business; a year whose amounts are not known yet gets the date alone.</summary>
    public static CzechFlatTaxPayment MarkPaid(CompanyData data, int year, int month, decimal? amount, DateTime paidOn, string description)
    {
        var company = data.Settings.Company;
        company.Czech ??= new CompanyCzech();
        var setup = company.Czech.FlatTax ??= new CzechFlatTaxSetup();
        var payment = new CzechFlatTaxPayment { Year = year, Month = month, PaidOn = paidOn.Date, Amount = amount ?? 0m };

        if (amount is > 0m)
        {
            var entry = new OwnerMoneyEntry
            {
                Id = new IdGenerator(data).NextOwnerMoneyId(),
                Date = paidOn.Date,
                Direction = OwnerMoneyDirection.Out,
                Amount = amount.Value,
                Currency = Currency,
                Description = description,
                CreatedAt = DateTime.UtcNow
            };
            data.OwnerMoney.Add(entry);
            payment.OwnerMoneyId = entry.Id;
        }

        setup.Payments.Add(payment);
        return payment;
    }

    /// <summary>The owner money entry the payment made, or null when the owner has since deleted it.</summary>
    public static OwnerMoneyEntry? EntryOf(CompanyData data, CzechFlatTaxPayment payment) =>
        payment.OwnerMoneyId is { } id ? data.OwnerMoney.FirstOrDefault(o => o.Id == id) : null;

    /// <summary>Moves the payment, and its owner money entry, to another day.</summary>
    public static void SetDate(CompanyData data, CzechFlatTaxPayment payment, DateTime paidOn)
    {
        payment.PaidOn = paidOn.Date;
        if (EntryOf(data, payment) is { } entry)
        {
            entry.Date = paidOn.Date;
            entry.UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>Takes the payment and its owner money entry off the books, unmatching any bank line paired with the entry.</summary>
    public static CzechFlatTaxRemoval Remove(CompanyData data, CzechFlatTaxPayment payment)
    {
        var entry = EntryOf(data, payment);
        var lines = entry == null
            ? []
            : data.BankImportSessions.SelectMany(s => s.Lines)
                .Where(l => l.MatchedRecordType == BookRecordType.OwnerMoney && l.MatchedRecordId == entry.Id)
                .Select(l => (l, l.MatchStatus, l.MatchedDate, l.MatchConfidence))
                .ToList();

        data.Settings.Company.Czech?.FlatTax?.Payments.Remove(payment);
        if (entry != null)
            data.OwnerMoney.RemoveRecord(entry);
        var matching = new BankMatchingService();
        foreach (var (line, _, _, _) in lines)
            matching.RejectMatch(line);
        return new CzechFlatTaxRemoval(payment, entry, lines);
    }

    /// <summary>Puts back what <see cref="Remove"/> took off.</summary>
    public static void Restore(CompanyData data, CzechFlatTaxRemoval removal)
    {
        var company = data.Settings.Company;
        company.Czech ??= new CompanyCzech();
        var setup = company.Czech.FlatTax ??= new CzechFlatTaxSetup();
        if (!setup.Payments.Contains(removal.Payment))
            setup.Payments.Add(removal.Payment);
        if (removal.Entry is not { } entry)
            return;

        data.OwnerMoney.RestoreRecord(entry);
        foreach (var (line, status, date, confidence) in removal.Lines)
        {
            line.MatchStatus = status;
            line.MatchedRecordType = BookRecordType.OwnerMoney;
            line.MatchedRecordId = entry.Id;
            line.MatchedDate = date;
            line.MatchConfidence = confidence;
        }
    }
}
