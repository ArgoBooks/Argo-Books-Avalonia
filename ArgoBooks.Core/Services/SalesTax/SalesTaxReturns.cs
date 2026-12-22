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
public record RegistrationAmounts(string Currency, IReadOnlyList<PartAmounts> Parts, decimal Owed, decimal Kept, bool Pending);

/// <summary>What each registration owes for a period, worked out from the tax parts on its records (docs/Calculations.md Rule 1).</summary>
public static class SalesTaxReturns
{
    /// <summary>
    /// The registration's parts on sales dated in the period, less refunds and credit notes in the period, less what
    /// purchases in the period claim back, each converted to the registration's currency at the record's date.
    /// </summary>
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
        return new RegistrationAmounts(tally.Currency, parts, parts.Sum(p => p.Net), 0m, tally.Pending);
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
            foreach (RecordedTaxPart part in RefundAggregator.TaxParts(refund, SaleParts(data, refund, invoices), invoices))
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

    /// <summary>The tax parts of the sale a refund gives money back on: its invoice's, or the sale's it was recorded against.</summary>
    private static IReadOnlyList<RecordedTaxPart> SaleParts(CompanyData data, Payment refund, IReadOnlyDictionary<string, Invoice> invoices)
    {
        if (!string.IsNullOrEmpty(refund.InvoiceId))
        {
            if (invoices.TryGetValue(refund.InvoiceId, out Invoice? invoice) && invoice.TaxParts.Count > 0)
            {
                return invoice.TaxParts;
            }

            return data.Revenues.FirstOrDefault(r => r.InvoiceId == refund.InvoiceId)?.TaxParts ?? [];
        }

        return string.IsNullOrEmpty(refund.RevenueId) ? [] : data.Revenues.FirstOrDefault(r => r.Id == refund.RevenueId)?.TaxParts ?? [];
    }

    private static decimal UsdPerUnit(Transaction record) => record.Total == 0 ? 0m : record.EffectiveTotalUSD / record.Total;

    /// <summary>The amounts of each part a registration files, added up in its currency.</summary>
    private sealed class Tally(string currency, Func<RecordedTaxPart, bool> owes)
    {
        private readonly Dictionary<(string AgencyId, string PartId), PartTotals> _parts = new();

        public string Currency { get; } = currency;

        public bool Pending { get; private set; }

        public IEnumerable<PartTotals> Parts => _parts.Values;

        /// <summary>
        /// Counts a part the registration owes. A record in the registration's currency counts as saved; any other
        /// converts through its USD amount at the record's date, and one still waiting for its rate makes the return pending.
        /// </summary>
        public void Add(RecordedTaxPart part, DateTime date, string recordCurrency, bool waitingForRate, decimal usdPerUnit, Action<PartTotals, decimal> count)
        {
            if (!owes(part))
            {
                return;
            }

            decimal? amount = string.Equals(recordCurrency, Currency, StringComparison.OrdinalIgnoreCase)
                ? part.Amount
                : waitingForRate ? null : FromUsd(part.Amount * usdPerUnit, date);
            if (amount is not { } converted)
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

        // The rate itself, not a converted amount, since the conversion helpers round each amount to the cent.
        private decimal? FromUsd(decimal usd, DateTime date)
        {
            if (UsdConversion.IsUsd(Currency))
            {
                return usd;
            }

            decimal rate = ExchangeRateService.Instance?.GetExchangeRate("USD", Currency, date.Date) ?? -1m;
            return rate > 0 ? usd * rate : null;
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
