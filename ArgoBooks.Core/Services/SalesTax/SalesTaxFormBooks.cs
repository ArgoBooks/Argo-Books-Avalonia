using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Whether a record on a return is a sale, a refund of one, a bad debt written off, or a purchase.</summary>
internal enum FormRecordKind
{
    Sale,
    Refund,
    BadDebt,
    Purchase
}

/// <summary>The tax one sale, refund or purchase puts on a registration's return, in its currency and always positive; Pool names the tax its parts belong to, such as Quebec's QST apart from GST.</summary>
internal sealed record FormTax(FormRecordKind Kind, string Code, string Pool, decimal Tax, decimal Claimed, decimal ReverseCharge, decimal ReverseClaimed);

/// <summary>One sale, refund or purchase before tax on the day the return counts it, with the registration's own tax on it, or for a record without tax parts all its tax, in its currency and always positive.</summary>
internal sealed record FormAmount(FormRecordKind Kind, string Code, string? CodeId, TaxTreatment? Treatment, decimal BeforeTax, decimal Tax, bool HasParts,
    decimal Claimed = 0m, decimal ReverseCharge = 0m, decimal ReverseClaimed = 0m);

/// <summary>A registration's period record by record, as a government form needs it: the tax counted the way the Sales Tax page counts it, and the sales and purchases before tax.</summary>
internal sealed class SalesTaxFormBooks
{
    private SalesTaxFormBooks(string currency, SalesTaxPeriodBooks books)
    {
        Currency = currency;
        Books = books;
    }

    public string Currency { get; }

    /// <summary>What the Sales Tax page shows for the period, which the form's figures add up to.</summary>
    public SalesTaxPeriodBooks Books { get; }

    public RegistrationAmounts Returns => Books.Returns!;

    public WithoutPartsAmounts Loose => Books.WithoutParts!;

    public List<FormTax> Taxes { get; } = [];

    public List<FormAmount> Amounts { get; } = [];

    /// <summary>True when an amount is still waiting for its exchange rate, so it counts as 0 for now.</summary>
    public bool Pending { get; private set; }

    public static SalesTaxFormBooks For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules)
    {
        string currency = SalesTaxRegistrations.CurrencyOf(data, reg, rules);
        SalesTaxPeriodBooks books = SalesTaxPeriodBooks.For(data, reg, period, currency, SalesTaxReturns.WithoutPartsTaker(data, rules), rules);
        var form = new SalesTaxFormBooks(currency, books) { Pending = books.RateMissing || books.Returns!.Pending };
        var catalog = new TaxCodeCatalog(data, rules);
        SalesTaxRules? file = SalesTaxRegistrations.RulesOf(reg, rules);
        bool cashBasis = SalesTaxReturns.UsesCashBasis(reg, rules);
        Dictionary<string, Revenue> revenues = data.Revenues.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        IReadOnlyDictionary<string, Invoice> invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;
        bool Owes(RecordedTaxPart part) => part.AgencyId == reg.AgencyId;
        string Pool(RecordedTaxPart part) => file?.Part(part.PartId)?.AgencyId ?? part.AgencyId;
        string CodeName(string? codeId, DateTime date) => catalog.Resolve(codeId, date)?.Name ?? string.Empty;
        TaxTreatment? Treatment(string? codeId, DateTime date) => catalog.Resolve(codeId, date)?.Treatment;
        // A registration abroad files only the sales made in its country, while the home one reports every sale the business makes.
        bool Counts(SupplyPlace? place) => reg.IsHome || string.Equals(place?.Country, reg.Country, StringComparison.OrdinalIgnoreCase);

        decimal Converted(decimal amount, string recordCurrency, bool waiting, decimal usdPerUnit, DateTime date)
        {
            if (amount == 0)
            {
                return 0m;
            }

            if (SalesTaxReturns.InCurrency(amount, recordCurrency, waiting, usdPerUnit, date, currency) is { } shown)
            {
                return shown;
            }

            form.Pending = true;
            return 0m;
        }

        foreach (SalesTaxReturns.CountedSale sale in SalesTaxReturns.Sales(data, reg, rules).Where(s => InPeriod(s.Date)))
        {
            List<RecordedTaxPart> parts = sale.Parts.Where(Owes).ToList();
            if (parts.Count == 0)
            {
                continue;
            }

            if (sale.Unconverted)
            {
                form.Pending = true;
                continue;
            }

            Revenue? revenue = sale.RevenueId is { } id ? revenues.GetValueOrDefault(id) : null;
            string code = CodeName(revenue?.TaxCodeId, sale.Date);
            FormRecordKind kind = sale.Refund is { IsBadDebt: true } ? FormRecordKind.BadDebt : sale.IsRefund ? FormRecordKind.Refund : FormRecordKind.Sale;
            decimal? printedRate = sale.Home is { } home && string.Equals(home.To, currency, StringComparison.OrdinalIgnoreCase) ? home.Rate : null;
            foreach (IGrouping<string, RecordedTaxPart> pool in parts.GroupBy(Pool))
            {
                decimal tax = pool.Sum(p => printedRate is { } rate
                    ? p.Amount * rate
                    : Converted(p.Amount, sale.Currency, sale.WaitingForRate, sale.TaxUsdPerUnit ?? sale.UsdPerUnit, sale.Date));
                form.Taxes.Add(new FormTax(kind, code, pool.Key, tax, 0m, 0m, 0m));
            }
        }

        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, rules);
        foreach (Expense purchase in data.Expenses.Where(e => (cashBasis ? e.CashDate : e.Date) is { } day && InPeriod(day)))
        {
            string code = CodeName(purchase.TaxCodeId, purchase.Date);
            decimal ownTax = 0m, ownClaimed = 0m, ownReverse = 0m, ownReverseClaimed = 0m;
            foreach (IGrouping<string, RecordedTaxPart> pool in purchase.TaxParts.Where(Owes).GroupBy(Pool))
            {
                decimal tax = 0m, claimed = 0m, reverse = 0m, reverseClaimed = 0m;
                foreach (RecordedTaxPart part in pool)
                {
                    bool claims = rule.Claims(part.AgencyId, purchase, part.ReverseCharge);
                    decimal amount = Converted(part.Amount, purchase.OriginalCurrency, purchase.IsPendingConversion,
                        part.ReverseCharge ? SalesTaxReturns.UsdPerUnit(purchase) : SalesTaxReturns.TaxUsdPerUnit(purchase), purchase.Date);
                    decimal claimable = claims ? TaxPartMath.Claimed(amount, part.ClaimableShare) : 0m;
                    if (part.ReverseCharge)
                    {
                        reverse += amount;
                        reverseClaimed += claimable;
                    }
                    else
                    {
                        tax += amount;
                        claimed += claimable;
                    }
                }

                form.Taxes.Add(new FormTax(FormRecordKind.Purchase, code, pool.Key, tax, claimed, reverse, reverseClaimed));
                ownTax += tax;
                ownClaimed += claimed;
                ownReverse += reverse;
                ownReverseClaimed += reverseClaimed;
            }

            decimal beforeTax = Converted(purchase.Total - purchase.TaxAmount, purchase.OriginalCurrency, purchase.IsPendingConversion,
                SalesTaxReturns.UsdPerUnit(purchase), purchase.Date);
            bool hasParts = purchase.TaxParts.Count > 0;
            if (!hasParts)
            {
                ownTax = ownClaimed = Converted(purchase.TaxAmount, purchase.OriginalCurrency, purchase.IsPendingConversion, SalesTaxReturns.TaxUsdPerUnit(purchase),
                    purchase.Date);
            }

            form.Amounts.Add(new FormAmount(FormRecordKind.Purchase, code, purchase.TaxCodeId, Treatment(purchase.TaxCodeId, purchase.Date), beforeTax,
                ownTax, hasParts, ownClaimed, ownReverse, ownReverseClaimed));
        }

        void AddSale(Revenue sale, DateTime date, decimal share)
        {
            if (!Counts(sale.SupplyPlace) || share == 0)
            {
                return;
            }

            decimal usdPerUnit = SalesTaxReturns.UsdPerUnit(sale);
            decimal beforeTax = Converted((sale.Total - sale.TaxAmount) * share, sale.OriginalCurrency, sale.IsPendingConversion, usdPerUnit, date);
            decimal ownTax = sale.TaxParts.Count > 0 ? sale.TaxParts.Where(p => Owes(p) && !p.ReverseCharge).Sum(p => p.Amount) : sale.TaxAmount;
            decimal tax = Converted(ownTax * share, sale.OriginalCurrency, sale.IsPendingConversion, SalesTaxReturns.TaxUsdPerUnit(sale), date);
            form.Amounts.Add(new FormAmount(FormRecordKind.Sale, CodeName(sale.TaxCodeId, date), sale.TaxCodeId, Treatment(sale.TaxCodeId, date), beforeTax,
                tax, sale.TaxParts.Count > 0));
        }

        foreach ((Revenue sale, DateTime date, decimal share) in SalesOnBasis(data, cashBasis, invoices, period, () => form.Pending = true))
        {
            AddSale(sale, date, share);
        }

        Dictionary<Payment, decimal> fees = RefundAggregator.FeesReturned(data.Payments);
        foreach (Payment refund in data.Payments.Where(p => p.IsRefund && !(cashBasis && p.IsCreditNote) && InPeriod(p.Date)))
        {
            (IReadOnlyList<RecordedTaxPart> saleParts, SupplyPlace? place, string? revenueId) = SalesTaxReturns.SaleOf(data, refund, invoices);
            if (!Counts(place))
            {
                continue;
            }

            Revenue? sale = revenueId is { } id ? revenues.GetValueOrDefault(id) : null;
            decimal fee = fees.GetValueOrDefault(refund);
            decimal usdPerUnit = SalesTaxReturns.UsdPerUnit(refund);
            decimal beforeTax = Converted(RefundAggregator.SalesBeforeTax(refund, invoices, fee), refund.OriginalCurrency, refund.IsPendingConversion, usdPerUnit,
                refund.Date);
            decimal tax = Converted(RefundAggregator.TaxParts(refund, saleParts, invoices, fee).Where(Owes).Sum(p => p.Amount), refund.OriginalCurrency,
                refund.IsPendingConversion, usdPerUnit, refund.Date);
            form.Amounts.Add(new FormAmount(refund.IsBadDebt ? FormRecordKind.BadDebt : FormRecordKind.Refund, CodeName(sale?.TaxCodeId, refund.Date),
                sale?.TaxCodeId, Treatment(sale?.TaxCodeId, refund.Date), beforeTax, tax, saleParts.Count > 0));
        }

        return form;
    }

    /// <summary>Each sale with the day the return counts it and the share of it counted then: the invoice's tax point, or on cash basis each payment toward it.</summary>
    private static IEnumerable<(Revenue Sale, DateTime Date, decimal Share)> SalesOnBasis(CompanyData data, bool cashBasis,
        IReadOnlyDictionary<string, Invoice> invoices, SalesTaxPeriods.Period period, Action waiting)
    {
        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;
        if (!cashBasis)
        {
            foreach (Revenue sale in data.Revenues)
            {
                Invoice? invoice = sale.InvoiceId is { } invoiceId ? invoices.GetValueOrDefault(invoiceId) : null;
                DateTime date = invoice?.SupplyDate != null ? InvoiceParticulars.TaxPoint(invoice) : sale.Date;
                if (InPeriod(date))
                {
                    yield return (sale, date, 1m);
                }
            }

            yield break;
        }

        ILookup<string, Payment> payments = data.Payments.Where(p => !p.IsRefund && p.Amount > 0 && !string.IsNullOrEmpty(p.InvoiceId)).ToLookup(p => p.InvoiceId);
        foreach (Revenue sale in data.Revenues)
        {
            if (string.IsNullOrEmpty(sale.InvoiceId) || !invoices.TryGetValue(sale.InvoiceId, out Invoice? invoice) || !payments.Contains(invoice.Id))
            {
                if (RevenueAggregator.IsCollected(sale) && InPeriod(sale.Date))
                {
                    yield return (sale, sale.Date, 1m);
                }

                continue;
            }

            decimal owed = invoice.Total - Math.Max(0m, invoice.SecurityDeposit);
            if (owed <= 0)
            {
                continue;
            }

            // Payments go toward the invoice in date order, so together they never count more than the whole sale.
            decimal paidBefore = 0m;
            foreach (Payment payment in payments[invoice.Id].OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id))
            {
                decimal? rate = SameCurrency(payment.OriginalCurrency, invoice.OriginalCurrency) ? 1m
                    : payment.IsPendingConversion || invoice.IsPendingConversion || invoice.EffectiveTotalUSD == 0 ? null
                    : SalesTaxReturns.UsdPerUnit(payment) * invoice.Total / invoice.EffectiveTotalUSD;
                if (rate is not { } toInvoice)
                {
                    if (InPeriod(payment.Date))
                    {
                        waiting();
                    }

                    continue;
                }

                decimal paid = paidBefore + (payment.Amount - payment.ProcessingFee) * toInvoice;
                decimal share = Math.Clamp(paid / owed, 0m, 1m) - Math.Clamp(paidBefore / owed, 0m, 1m);
                paidBefore = paid;
                if (InPeriod(payment.Date))
                {
                    yield return (sale, payment.Date, share);
                }
            }
        }
    }

    private static bool SameCurrency(string a, string b) =>
        string.Equals(string.IsNullOrEmpty(a) ? "USD" : a, string.IsNullOrEmpty(b) ? "USD" : b, StringComparison.OrdinalIgnoreCase);
}
