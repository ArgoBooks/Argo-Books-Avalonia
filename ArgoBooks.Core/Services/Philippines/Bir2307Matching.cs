using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Philippines;

public enum Bir2307Status
{
    Matched,
    Missing,
    Different
}

/// <summary>One customer's quarter: the tax withheld on its collections in the books beside what its BIR Form 2307 certifies.</summary>
public sealed record Bir2307Match(string CustomerId, string Customer, int Year, int Quarter, decimal Withheld, int Collections,
    IReadOnlyList<Bir2307> Certificates, decimal[] MonthlyIncome)
{
    public decimal Certified => Certificates.Sum(c => c.TaxWithheld);

    /// <summary>What the 2307 certifies less what the books show: above zero when the certificate says more.</summary>
    public decimal Difference => Certified - Withheld;

    public Bir2307Status Status => Certificates.Count == 0 ? Bir2307Status.Missing : Difference == 0 ? Bir2307Status.Matched : Bir2307Status.Different;
}

/// <summary>Matches each BIR Form 2307 a customer sends to the tax withheld on that customer's collections in the quarter it covers.</summary>
public static class Bir2307Matching
{
    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static int QuarterOf(DateTime date) => (date.Month - 1) / 3 + 1;

    /// <summary>The tax a customer withheld from one collection: its share of what the customer withholds from the invoice, as the Cash Receipts Journal counts it.</summary>
    public static decimal WithheldOn(CompanyData data, Payment payment, Invoice? invoice)
    {
        if (invoice == null || BirBooks.WithheldOn(data, invoice) is not (> 0 and var full))
            return 0m;
        decimal due = invoice.Total - full;
        return due > 0 ? Cents(full * Math.Min(1m, payment.Amount / due)) : 0m;
    }

    /// <summary>The income a collection pays before VAT, which a 2307 lists as the income payment.</summary>
    public static decimal IncomeOn(CompanyData data, Payment payment, Invoice? invoice)
    {
        if (invoice == null || invoice.Total == 0)
            return 0m;
        decimal full = BirBooks.WithheldOn(data, invoice);
        decimal due = invoice.Total - full;
        decimal share = due > 0 ? Math.Min(1m, payment.Amount / due) : 0m;
        return Cents((invoice.Total - invoice.TaxAmount) * share);
    }

    /// <summary>Every customer's quarters in the year with tax withheld in the books or a 2307 recorded, by quarter then customer.</summary>
    public static IReadOnlyList<Bir2307Match> For(CompanyData data, int year)
    {
        var rows = new Dictionary<(string Customer, int Quarter), (decimal Withheld, int Count, decimal[] Income)>();
        foreach (Payment payment in data.Payments.Where(p => !p.IsRefund && !p.IsCreditNote && p.Amount > 0 && p.Date.Year == year))
        {
            Invoice? invoice = data.Invoices.FirstOrDefault(i => i.Id == payment.InvoiceId);
            decimal withheld = WithheldOn(data, payment, invoice);
            if (withheld == 0)
                continue;
            string customerId = payment.CustomerId.Length > 0 ? payment.CustomerId : invoice?.CustomerId ?? string.Empty;
            var key = (customerId, QuarterOf(payment.Date));
            var (sum, count, income) = rows.TryGetValue(key, out var found) ? found : (0m, 0, new decimal[3]);
            income[(payment.Date.Month - 1) % 3] += IncomeOn(data, payment, invoice);
            rows[key] = (sum + withheld, count + 1, income);
        }

        var certificates = (data.Settings.Company.Philippines?.Certificates2307 ?? []).Where(c => c.Year == year).ToList();
        foreach (Bir2307 certificate in certificates)
            rows.TryAdd((certificate.CustomerId, certificate.Quarter), (0m, 0, new decimal[3]));

        return
        [
            .. rows.Select(r =>
                {
                    var customer = data.GetCustomer(r.Key.Customer);
                    string name = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? r.Key.Customer;
                    return new Bir2307Match(r.Key.Customer, name, year, r.Key.Quarter, r.Value.Withheld, r.Value.Count,
                        [.. certificates.Where(c => c.CustomerId == r.Key.Customer && c.Quarter == r.Key.Quarter)], r.Value.Income);
                })
                .OrderBy(m => m.Quarter).ThenBy(m => m.Customer, StringComparer.CurrentCulture)
        ];
    }
}
