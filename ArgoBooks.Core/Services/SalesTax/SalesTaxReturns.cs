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

        if (UsesCashBasis(reg, rules))
        {
            OnCashBasis(data, reg, period, tally);
        }
        else
        {
            OnInvoiceBasis(data, reg, period, tally);
        }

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
        foreach (Revenue sale in data.Revenues.Where(r => InPeriod(r.Date, period)))
        {
            CountSale(sale, tally);
        }

        CountRefunds(data, period, tally, moneyMovedOnly: false);

        // A One Stop Shop return covers sales only; purchase tax is claimed on the home return.
        if (!reg.IsOss)
        {
            CountPurchases(data, tally, e => e.Date, period);
        }
    }

    /// <summary>True when the registration counts tax when it is paid, which its filing method has to allow.</summary>
    private static bool UsesCashBasis(TaxRegistration reg, SalesTaxRulesService rules) =>
        reg.CashBasis && SalesTaxRegistrations.RulesOf(reg, rules)?.FilingMethods.FirstOrDefault(m => m.Id == reg.FilingMethodId) is { CashBasisAllowed: true };

    private static void OnCashBasis(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, Tally tally)
    {
        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        ILookup<string, Revenue> invoiced = data.Revenues
            .Where(r => !string.IsNullOrEmpty(r.InvoiceId) && invoices.ContainsKey(r.InvoiceId))
            .ToLookup(r => r.InvoiceId!);

        // An invoice's sale counts through its payments, so its linked revenue is left out here.
        foreach (Revenue sale in data.Revenues.Where(r => InPeriod(r.Date, period) && RevenueAggregator.IsCollected(r)
                     && (string.IsNullOrEmpty(r.InvoiceId) || !invoices.ContainsKey(r.InvoiceId))))
        {
            CountSale(sale, tally);
        }

        ILookup<string, Payment> payments = data.Payments.Where(p => !string.IsNullOrEmpty(p.InvoiceId)).ToLookup(p => p.InvoiceId);
        foreach (Invoice invoice in data.Invoices.Where(i => invoiced.Contains(i.Id) && payments.Contains(i.Id)))
        {
            IReadOnlyList<RecordedTaxPart> parts = invoice.TaxParts.Count > 0 ? invoice.TaxParts : invoiced[invoice.Id].First().TaxParts;
            foreach (PaidShare paid in PaidShares(invoice, parts, payments[invoice.Id]).Where(s => InPeriod(s.Payment.Date, period)))
            {
                if (paid.Unconverted)
                {
                    tally.WaitFor(paid.Parts);
                    continue;
                }

                // A payment in another currency is valued at the invoice's rate, since its parts are in the invoice's currency.
                (bool waiting, decimal usdPerUnit) = paid.InInvoiceCurrency
                    ? (paid.Payment.IsPendingConversion, UsdPerUnit(paid.Payment))
                    : (invoice.IsPendingConversion, invoice.Total == 0 ? 0m : invoice.EffectiveTotalUSD / invoice.Total);
                foreach (RecordedTaxPart part in paid.Parts)
                {
                    tally.Add(part, paid.Payment.Date, invoice.OriginalCurrency, waiting, usdPerUnit, (t, amount) => t.Collected += amount);
                }
            }
        }

        CountRefunds(data, period, tally, moneyMovedOnly: true);

        if (!reg.IsOss)
        {
            CountPurchases(data, tally, e => e.CashDate, period);
        }
    }

    /// <summary>One payment's or credit note's share of its invoice's tax parts; while Unconverted it, or an earlier record, can't be put in the invoice's currency yet, so it holds the invoice's parts only to say which returns wait for it.</summary>
    private sealed record PaidShare(Payment Payment, IReadOnlyList<RecordedTaxPart> Parts, bool InInvoiceCurrency, bool Unconverted);

    /// <summary>The invoice's tax parts shared over its payments in date order, in proportion to what is paid toward the total less the deposit, so the shares add up to the invoice's parts once it is paid.</summary>
    private static IEnumerable<PaidShare> PaidShares(Invoice invoice, IReadOnlyList<RecordedTaxPart> saleParts, IEnumerable<Payment> invoicePayments)
    {
        List<RecordedTaxPart> charged = saleParts.Where(p => !p.ReverseCharge && p.Amount != 0).ToList();
        decimal deposit = Math.Max(0m, invoice.SecurityDeposit);
        decimal owed = invoice.Total - deposit;
        if (charged.Count == 0 || owed <= 0)
        {
            yield break;
        }

        List<Payment> payments = invoicePayments.ToList();
        Dictionary<string, Payment> byId = payments.Where(p => !p.IsRefund).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        Dictionary<string, decimal> refundedFrom = new();
        decimal tax = TaxPartMath.Tax(charged);
        decimal net = 0m;
        decimal depositGivenBack = 0m;
        bool waiting = false;
        List<RecordedTaxPart> before = TaxPartMath.ScaleTo(charged, 0m);
        foreach (Payment payment in payments.Where(p => p.IsRefund || p.Amount > 0).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id))
        {
            bool sameCurrency = SameCurrency(payment.OriginalCurrency, invoice.OriginalCurrency);
            bool moneyBack = payment.IsRefund && !payment.IsCreditNote;
            // Every later figure on the invoice rests on the amounts before it, so one waiting for its rate holds back the rest.
            if (waiting || ToInvoiceCurrency(invoice, payment, sameCurrency) is not { } rate)
            {
                waiting = true;
                if (!moneyBack)
                {
                    yield return new PaidShare(payment, charged, sameCurrency, Unconverted: true);
                }

                continue;
            }

            decimal amount = Math.Abs(payment.Amount);
            if (!payment.IsRefund)
            {
                net += (amount - payment.ProcessingFee) * rate;
            }
            else
            {
                // A credit note moves no money, but the deposit it releases stops being held.
                depositGivenBack += Math.Min(payment.DepositAmount, amount) * rate;
                if (moneyBack)
                {
                    Payment? source = payment.RefundedFromPaymentId is { } id ? byId.GetValueOrDefault(id) : null;
                    decimal refundedBefore = source == null ? 0m : refundedFrom.GetValueOrDefault(source.Id);
                    decimal back = (amount - FeeReturned(source, refundedBefore, amount)) * rate;
                    if (source != null)
                    {
                        refundedFrom[source.Id] = refundedBefore + amount;
                    }

                    // A refund can't give back more of the invoice than was paid toward it, so anything beyond is a fee the customer paid on top.
                    net -= Math.Min(back, Math.Max(0m, net));
                }
            }

            // The deposit still held is paid before anything else, so it never carries tax.
            decimal towardSale = Math.Clamp(net - Math.Max(0m, deposit - depositGivenBack), 0m, owed);
            // Each payment's parts are the parts paid so far less those already counted, so rounding never leaves a cent behind.
            List<RecordedTaxPart> through = TaxPartMath.ScaleTo(charged, TaxPartMath.Round(tax * towardSale / owed));
            List<RecordedTaxPart> share = through.Select((p, i) =>
            {
                RecordedTaxPart part = p.Clone();
                part.Amount = p.Amount - before[i].Amount;
                return part;
            }).ToList();
            before = through;

            // A money refund's tax comes off on its own date with the other refunds, so here it only lowers what later payments start from.
            if (!moneyBack && (!payment.IsRefund || share.Any(p => p.Amount != 0)))
            {
                yield return new PaidShare(payment, share, sameCurrency, Unconverted: false);
            }
        }
    }

    /// <summary>What one unit of the payment's currency is in the invoice's currency, or null while it can't be converted.</summary>
    private static decimal? ToInvoiceCurrency(Invoice invoice, Payment payment, bool sameCurrency)
    {
        if (sameCurrency)
        {
            return 1m;
        }

        if (payment.IsPendingConversion || invoice.IsPendingConversion || invoice.EffectiveTotalUSD == 0)
        {
            return null;
        }

        return UsdPerUnit(payment) * invoice.Total / invoice.EffectiveTotalUSD;
    }

    /// <summary>The part of a money refund that gives back its payment's processing fee, which is returned after the rest of the payment.</summary>
    private static decimal FeeReturned(Payment? source, decimal refundedBefore, decimal refund)
    {
        if (source is not { ProcessingFee: > 0 })
        {
            return 0m;
        }

        decimal feeFree = source.Amount - source.ProcessingFee;
        decimal Beyond(decimal refunded) => Math.Clamp(refunded - feeFree, 0m, source.ProcessingFee);
        return Beyond(refundedBefore + refund) - Beyond(refundedBefore);
    }

    // A missing currency counts as USD, as the invoice's payment totals count it.
    private static bool SameCurrency(string a, string b) =>
        string.Equals(string.IsNullOrEmpty(a) ? "USD" : a, string.IsNullOrEmpty(b) ? "USD" : b, StringComparison.OrdinalIgnoreCase);

    private static void CountSale(Revenue sale, Tally tally)
    {
        // A reverse-charge part on a sale is owed by the customer, not the seller.
        foreach (RecordedTaxPart part in sale.TaxParts.Where(p => !p.ReverseCharge))
        {
            tally.Add(part, sale.Date, sale.OriginalCurrency, sale.IsPendingConversion, UsdPerUnit(sale), (t, amount) => t.Collected += amount);
        }
    }

    /// <summary>Takes off the tax refunds in the period hand back; on cash basis only those that paid money back, since a credit note or write-off comes off a sale whose unpaid tax was never counted.</summary>
    private static void CountRefunds(CompanyData data, SalesTaxPeriods.Period period, Tally tally, bool moneyMovedOnly)
    {
        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && InPeriod(p.Date, period) && !(moneyMovedOnly && p.IsCreditNote)))
        {
            foreach (RecordedTaxPart part in RefundAggregator.TaxParts(refund, SaleOf(data, refund, invoices).Parts, invoices))
            {
                tally.Add(part, refund.Date, refund.OriginalCurrency, refund.IsPendingConversion, UsdPerUnit(refund), (t, amount) => t.Refunded += amount);
            }
        }
    }

    /// <summary>Takes off what purchases counted on a day in the period claim back.</summary>
    private static void CountPurchases(CompanyData data, Tally tally, Func<Expense, DateTime?> countedOn, SalesTaxPeriods.Period period)
    {
        foreach (Expense purchase in data.Expenses.Where(e => countedOn(e) is { } day && InPeriod(day, period)))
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

    private static bool InPeriod(DateTime date, SalesTaxPeriods.Period period) => date.Date >= period.Start && date.Date <= period.End;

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

    private static decimal UsdPerUnit(Payment payment) => payment.Amount == 0 ? 0m : payment.EffectiveAmountUSD / payment.Amount;

    /// <summary>The amounts of each part a registration files, added up in its currency.</summary>
    private sealed class Tally(string currency, Func<RecordedTaxPart, bool> owes)
    {
        private readonly Dictionary<(string AgencyId, string PartId), PartTotals> _parts = new();

        public string Currency { get; } = currency;

        public bool Pending { get; private set; }

        /// <summary>Makes the return pending when any of the parts is one it owes.</summary>
        public void WaitFor(IEnumerable<RecordedTaxPart> parts) => Pending |= parts.Any(owes);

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
