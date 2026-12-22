using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One tax part's amounts on a return. A negative net is owed back to the business.</summary>
public record PartAmounts(string AgencyId, string PartId, string Name, decimal Collected, decimal Refunded, decimal ClaimedBack, decimal ReverseCharge)
{
    public decimal Net => Collected + ReverseCharge - Refunded - ClaimedBack;
}

/// <summary>What one registration owes for a period, in the currency it files in; Kept is tax a simplified scheme lets the business keep.</summary>
public record RegistrationAmounts(string Currency, IReadOnlyList<PartAmounts> Parts, decimal Owed, decimal Kept, bool Pending)
{
    /// <summary>Records in the period that carry tax but no tax parts yet, so the return can say they are left out.</summary>
    public int RecordsWithoutParts { get; init; }
}

/// <summary>What each registration owes for a period, worked out from the tax parts on its records (docs/Calculations.md Rule 1).</summary>
public static class SalesTaxReturns
{
    /// <summary>The registration's parts on sales in the period, less refunds and what purchases claim back, in its currency.</summary>
    public static RegistrationAmounts For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, bool toCents = true,
        SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        var tally = new Tally(SalesTaxRegistrations.CurrencyOf(data, reg, rules), OwedTo(data, reg, rules));

        OnInvoiceBasis(data, reg, period, tally);

        decimal Cents(decimal amount) => toCents ? TaxPartMath.Round(amount) : amount;
        List<PartAmounts> parts = tally.Parts
            .Select(p => new PartAmounts(p.AgencyId, p.PartId, p.Name, Cents(p.Collected), Cents(p.Refunded), Cents(p.ClaimedBack), Cents(p.ReverseCharge)))
            .ToList();
        return new RegistrationAmounts(tally.Currency, parts, parts.Sum(p => p.Net), 0m, tally.Pending)
        {
            RecordsWithoutParts = CountWithoutParts(data, reg, period, rules)
        };
    }

    /// <summary>A record without parts can't be split by agency, so it is counted for the registrations in its place's country, or the home country's when it has no place.</summary>
    private static int CountWithoutParts(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules)
    {
        if (reg.IsOss)
        {
            return 0;
        }

        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;
        string? home = rules.For(data.Settings.Company.Country)?.Country ?? Countries.Find(data.Settings.Company.Country)?.Code;
        bool Ours(SupplyPlace? place) => string.Equals(place is { Country.Length: > 0 } ? place.Country : home, reg.Country, StringComparison.OrdinalIgnoreCase);

        int transactions = data.Revenues.Cast<Transaction>().Concat(data.Expenses)
            .Count(t => InPeriod(t.Date) && t.TaxAmount != 0 && t.TaxParts.Count == 0 && Ours(t.SupplyPlace));

        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        int refunds = data.Payments
            .Where(p => p.IsRefund && InPeriod(p.Date) && RefundAggregator.TaxPortion(p, invoices) != 0)
            .Count(p => SaleOf(data, p, invoices) is var sale && sale.Parts.Count == 0 && Ours(sale.Place));
        return transactions + refunds;
    }

    private static void OnInvoiceBasis(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, Tally tally)
    {
        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;

        foreach (Revenue sale in data.Revenues.Where(r => InPeriod(r.Date)))
        {
            // A reverse-charge part on a sale is owed by the customer, not the seller.
            foreach (RecordedTaxPart part in sale.TaxParts.Where(p => !p.ReverseCharge))
            {
                tally.Add(part, sale.Date, sale.OriginalCurrency, sale.IsPendingConversion, UsdPerUnit(sale), (t, amount) => t.Collected += amount);
            }
        }

        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && InPeriod(p.Date)))
        {
            decimal usdPerUnit = refund.Amount == 0 ? 0m : refund.EffectiveAmountUSD / refund.Amount;
            foreach (RecordedTaxPart part in RefundAggregator.TaxParts(refund, SaleOf(data, refund, invoices).Parts, invoices))
            {
                tally.Add(part, refund.Date, refund.OriginalCurrency, refund.IsPendingConversion, usdPerUnit, (t, amount) => t.Refunded += amount);
            }
        }

        // A One Stop Shop return covers sales only; purchase tax is claimed on the home return.
        if (reg.IsOss)
        {
            return;
        }

        foreach (Expense purchase in data.Expenses.Where(e => InPeriod(e.Date)))
        {
            foreach (RecordedTaxPart part in purchase.TaxParts)
            {
                tally.Add(part, purchase.Date, purchase.OriginalCurrency, purchase.IsPendingConversion, UsdPerUnit(purchase), (t, amount) =>
                {
                    if (part.ReverseCharge)
                    {
                        t.ReverseCharge += amount;
                    }

                    t.ClaimedBack += amount * part.ClaimableShare;
                });
            }
        }
    }

    /// <summary>Which parts the registration files: its own agency's, or for a One Stop Shop registration those of the other member countries it isn't registered in directly.</summary>
    private static Func<RecordedTaxPart, bool> OwedTo(CompanyData data, TaxRegistration reg, SalesTaxRulesService rules)
    {
        if (!reg.IsOss)
        {
            return part => part.AgencyId == reg.AgencyId;
        }

        HashSet<string> direct = SalesTaxRegistrations.Of(data).Where(r => !r.IsOss).Select(r => r.AgencyId).ToHashSet();
        string? bloc = rules.For(reg.Country)?.MemberOf;
        return part =>
        {
            string? country = SalesTaxRegistrations.CountryOf(part.AgencyId);
            return bloc != null && country != null && !direct.Contains(part.AgencyId)
                   && !string.Equals(country, reg.Country, StringComparison.OrdinalIgnoreCase)
                   && rules.For(country)?.MemberOf == bloc;
        };
    }

    /// <summary>The tax parts and place of the sale a refund gives money back on: its invoice's, or the sale's it was recorded against.</summary>
    internal static (IReadOnlyList<RecordedTaxPart> Parts, SupplyPlace? Place) SaleOf(CompanyData data, Payment refund, IReadOnlyDictionary<string, Invoice> invoices)
    {
        Revenue? revenue = !string.IsNullOrEmpty(refund.InvoiceId)
            ? data.Revenues.FirstOrDefault(r => r.InvoiceId == refund.InvoiceId)
            : string.IsNullOrEmpty(refund.RevenueId) ? null : data.Revenues.FirstOrDefault(r => r.Id == refund.RevenueId);
        Invoice? invoice = string.IsNullOrEmpty(refund.InvoiceId) ? null : invoices.GetValueOrDefault(refund.InvoiceId);

        IReadOnlyList<RecordedTaxPart> parts = invoice is { TaxParts.Count: > 0 } ? invoice.TaxParts : revenue?.TaxParts ?? [];
        return (parts, invoice?.SupplyPlace ?? revenue?.SupplyPlace);
    }

    /// <summary>An amount in the target currency: as saved when the record is in it, otherwise through its USD amount at the record's date, or null while the rate is missing.</summary>
    internal static decimal? InCurrency(decimal amount, string recordCurrency, bool waitingForRate, decimal usdPerUnit, DateTime date, string currency)
    {
        if (string.Equals(recordCurrency, currency, StringComparison.OrdinalIgnoreCase))
        {
            return amount;
        }

        if (waitingForRate)
        {
            return null;
        }

        if (UsdConversion.IsUsd(currency))
        {
            return amount * usdPerUnit;
        }

        // The rate itself, not a converted amount, since the conversion helpers round each amount to the cent.
        decimal rate = ExchangeRateService.Instance?.GetExchangeRate("USD", currency, date.Date) ?? -1m;
        return rate > 0 ? amount * usdPerUnit * rate : null;
    }

    private static decimal UsdPerUnit(Transaction record) => record.Total == 0 ? 0m : record.EffectiveTotalUSD / record.Total;

    /// <summary>The amounts of each part a registration files, added up in its currency.</summary>
    private sealed class Tally(string currency, Func<RecordedTaxPart, bool> owes)
    {
        private readonly Dictionary<(string AgencyId, string PartId), PartTotals> _parts = new();

        public string Currency { get; } = currency;

        public bool Pending { get; private set; }

        public IEnumerable<PartTotals> Parts => _parts.Values;

        /// <summary>Counts a part the registration owes; one still waiting for its rate makes the return pending.</summary>
        public void Add(RecordedTaxPart part, DateTime date, string recordCurrency, bool waitingForRate, decimal usdPerUnit, Action<PartTotals, decimal> count)
        {
            if (!owes(part))
            {
                return;
            }

            if (InCurrency(part.Amount, recordCurrency, waitingForRate, usdPerUnit, date, Currency) is not { } converted)
            {
                Pending = true;
                return;
            }

            if (!_parts.TryGetValue((part.AgencyId, part.PartId), out PartTotals? totals))
            {
                totals = new PartTotals(part.AgencyId, part.PartId, part.Name);
                _parts[(part.AgencyId, part.PartId)] = totals;
            }

            count(totals, converted);
        }
    }

    private sealed class PartTotals(string agencyId, string partId, string name)
    {
        public string AgencyId { get; } = agencyId;
        public string PartId { get; } = partId;
        public string Name { get; } = name;
        public decimal Collected { get; set; }
        public decimal Refunded { get; set; }
        public decimal ClaimedBack { get; set; }
        public decimal ReverseCharge { get; set; }
    }
}
