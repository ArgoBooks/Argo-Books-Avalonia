using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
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
internal sealed record FormTax(FormRecordKind Kind, string Code, string Pool, decimal Tax, decimal Claimed, decimal ReverseCharge, decimal ReverseClaimed)
{
    /// <summary>True for a refund on a sale made before the period, which some returns count as an adjustment rather than taking it off the period's sales.</summary>
    public bool Earlier { get; init; }
}

/// <summary>One sale, refund or purchase before tax on the day the return counts it, with the registration's own tax on it, or for a record without tax parts all its tax, in its currency and always positive; an invoiced sale is one amount for each tax code on its lines.</summary>
internal sealed record FormAmount(FormRecordKind Kind, string Code, string? CodeId, TaxTreatment? Treatment, decimal BeforeTax, decimal Tax, bool HasParts,
    decimal Claimed = 0m, decimal ReverseCharge = 0m, decimal ReverseClaimed = 0m)
{
    /// <summary>True when the record is the registration's: it carries a part the registration files, has a code of the registration's country that charges nothing, or has no parts and the registration takes its tax.</summary>
    public bool Own { get; init; }

    /// <summary>For a purchase, the amount the registration's tax was charged on with that tax added, or null when its parts don't show it.</summary>
    public decimal? Taxed { get; init; }

    /// <summary>True for a refund on a sale made before the period.</summary>
    public bool Earlier { get; init; }

    /// <summary>True for a purchase the books turned into a fixed asset.</summary>
    public bool Capital { get; init; }

    /// <summary>The revenue, payment or expense the amount comes from, and for a sale the invoice it was made on.</summary>
    public string? RecordId { get; init; }

    public string? InvoiceId { get; init; }
}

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
        Func<string?, SupplyPlace?, TaxRegistration?> taker = SalesTaxReturns.WithoutPartsTaker(data, rules);
        SalesTaxPeriodBooks books = SalesTaxPeriodBooks.For(data, reg, period, currency, taker, rules);
        var form = new SalesTaxFormBooks(currency, books) { Pending = books.RateMissing || books.Returns!.Pending };
        var catalog = new TaxCodeCatalog(data, rules).Remembering();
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
        Invoice? InvoiceOf(Revenue sale) => string.IsNullOrEmpty(sale.InvoiceId) ? null : invoices.GetValueOrDefault(sale.InvoiceId);
        bool BeforePeriod(Revenue? sale) => sale != null
                                            && (InvoiceOf(sale) is { SupplyDate: not null } invoice ? InvoiceParticulars.TaxPoint(invoice) : sale.Date).Date < period.Start;
        HashSet<string> capital = data.Assets.Where(a => !string.IsNullOrEmpty(a.ExpenseId)).Select(a => a.ExpenseId!).ToHashSet(StringComparer.Ordinal);

        bool Own(string? codeId, DateTime date, bool hasParts, bool ownParts, SupplyPlace? place)
        {
            if (ownParts)
            {
                return true;
            }

            ResolvedTaxCode? code = catalog.Resolve(codeId, date);
            bool here = code != null && string.Equals(code.Country, reg.Country, StringComparison.OrdinalIgnoreCase);
            return hasParts ? here && code!.Parts.Count == 0 : (code == null || here) && ReferenceEquals(taker(codeId, place), reg);
        }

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
                form.Taxes.Add(new FormTax(kind, code, pool.Key, tax, 0m, 0m, 0m) { Earlier = kind == FormRecordKind.Refund && BeforePeriod(revenue) });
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
            List<RecordedTaxPart> charged = purchase.TaxParts.Where(p => Owes(p) && !p.ReverseCharge && p.Amount != 0).ToList();
            decimal? taxed = null;
            if (!hasParts)
            {
                ownTax = Converted(purchase.TaxAmount, purchase.OriginalCurrency, purchase.IsPendingConversion, SalesTaxReturns.TaxUsdPerUnit(purchase),
                    purchase.Date);
                ownClaimed = Converted(PurchaseTax.Claimable(purchase, rule), purchase.OriginalCurrency, purchase.IsPendingConversion,
                    SalesTaxReturns.TaxUsdPerUnit(purchase), purchase.Date);
            }
            else if (charged.Count > 0 && charged.All(ShowsTaxable))
            {
                taxed = Converted(charged.Sum(p => p.Taxable), purchase.OriginalCurrency, purchase.IsPendingConversion, SalesTaxReturns.UsdPerUnit(purchase),
                    purchase.Date) + ownTax;
            }

            form.Amounts.Add(new FormAmount(FormRecordKind.Purchase, code, purchase.TaxCodeId, Treatment(purchase.TaxCodeId, purchase.Date), beforeTax,
                ownTax, hasParts, ownClaimed, ownReverse, ownReverseClaimed)
            {
                Own = Own(purchase.TaxCodeId, purchase.Date, hasParts, purchase.TaxParts.Any(Owes), purchase.SupplyPlace),
                Taxed = taxed,
                Capital = capital.Contains(purchase.Id),
                RecordId = purchase.Id
            });
        }

        void AddSale(Revenue sale, DateTime date, decimal share)
        {
            if (!Counts(sale.SupplyPlace) || share == 0)
            {
                return;
            }

            decimal usdPerUnit = SalesTaxReturns.UsdPerUnit(sale);
            bool hasParts = sale.TaxParts.Count > 0;
            List<RecordedTaxPart> own = sale.TaxParts.Where(p => Owes(p) && !p.ReverseCharge).ToList();
            foreach (SalePiece piece in Pieces(sale, InvoiceOf(sale), catalog))
            {
                decimal beforeTax = Converted((sale.Total - sale.TaxAmount) * share * piece.Share, sale.OriginalCurrency, sale.IsPendingConversion, usdPerUnit,
                    date);
                decimal ownTax = hasParts ? own.Sum(p => p.Amount * piece.ShareOf(p)) : sale.TaxAmount * piece.Share;
                decimal tax = Converted(ownTax * share, sale.OriginalCurrency, sale.IsPendingConversion, SalesTaxReturns.TaxUsdPerUnit(sale), date);
                form.Amounts.Add(new FormAmount(FormRecordKind.Sale, CodeName(piece.CodeId, date), piece.CodeId, Treatment(piece.CodeId, date), beforeTax,
                    tax, hasParts)
                {
                    Own = Own(piece.CodeId, date, hasParts, own.Any(p => piece.ShareOf(p) != 0), sale.SupplyPlace), RecordId = sale.Id, InvoiceId = sale.InvoiceId
                });
            }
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
            decimal beforeTax = RefundAggregator.SalesBeforeTax(refund, invoices, fee);
            bool hasParts = saleParts.Count > 0;
            List<RecordedTaxPart> own = RefundAggregator.TaxParts(refund, saleParts, invoices, fee).Where(Owes).ToList();
            decimal looseTax = hasParts ? 0m : RefundAggregator.TaxPortion(refund, invoices, fee);
            FormRecordKind kind = refund.IsBadDebt ? FormRecordKind.BadDebt : FormRecordKind.Refund;
            List<SalePiece> pieces = sale != null ? Pieces(sale, InvoiceOf(sale), catalog) : [SalePiece.Whole(null)];
            foreach (SalePiece piece in pieces)
            {
                decimal tax = hasParts ? own.Sum(p => p.Amount * piece.ShareOf(p)) : looseTax * piece.Share;
                form.Amounts.Add(new FormAmount(kind, CodeName(piece.CodeId, refund.Date), piece.CodeId, Treatment(piece.CodeId, refund.Date),
                    Converted(beforeTax * piece.Share, refund.OriginalCurrency, refund.IsPendingConversion, usdPerUnit, refund.Date),
                    Converted(tax, refund.OriginalCurrency, refund.IsPendingConversion, usdPerUnit, refund.Date), hasParts)
                {
                    Own = Own(piece.CodeId, refund.Date, hasParts, saleParts.Any(p => Owes(p) && !p.ReverseCharge && piece.ShareOf(p) != 0), place),
                    Earlier = kind == FormRecordKind.Refund && BeforePeriod(sale),
                    RecordId = refund.Id,
                    InvoiceId = sale?.InvoiceId
                });
            }
        }

        return form;
    }

    /// <summary>True when a part's tax is what its rate gives on its taxable amount, so the amount it was charged on is known; a tax typed over the rate's leaves it out of date.</summary>
    private static bool ShowsTaxable(RecordedTaxPart part) =>
        part.Percent != 0 && Math.Abs(TaxPartMath.Round(part.Taxable * part.Percent / 100m) - part.Amount) <= 0.01m;

    /// <summary>A sale's share under one tax code: its share of the sale before tax, and of each tax part its lines charge, by agency and part; a part no line charges is shared as the sale is.</summary>
    private sealed record SalePiece(string? CodeId, decimal Share, IReadOnlyDictionary<(string AgencyId, string PartId), decimal> PartShares)
    {
        public static SalePiece Whole(string? codeId) => new(codeId, 1m, new Dictionary<(string, string), decimal>());

        public decimal ShareOf(RecordedTaxPart part) => PartShares.TryGetValue((part.AgencyId, part.PartId), out decimal share) ? share : Share;
    }

    /// <summary>A sale split by the tax codes on its invoice's lines, each with its lines' share of the sale and of each part they charge, so a mixed invoice counts each line under its own code; one piece under the sale's code otherwise.</summary>
    private static List<SalePiece> Pieces(Revenue sale, Invoice? invoice, TaxCodeCatalog catalog)
    {
        static string? CodeOf(LineItem line) => string.IsNullOrEmpty(line.TaxCodeId) ? null : line.TaxCodeId;
        if (sale.IsKeptDeposit || invoice == null || invoice.LineItems.Select(CodeOf).Distinct().Count() < 2)
        {
            return [SalePiece.Whole(sale.TaxCodeId)];
        }

        DateTime date = InvoiceParticulars.TaxPoint(invoice);
        List<LineItem> lines = invoice.LineItems;
        decimal subtotal = InvoiceMath.Subtotal(lines);
        decimal discount = InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent);
        decimal extra = InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent) + invoice.ShippingAmount - discount;
        var groups = lines.GroupBy(CodeOf).Select(g =>
        {
            // The fee, shipping and discount are shared over the lines as the invoice shared them when it worked its tax out.
            decimal amount = g.Sum(l => l.Subtotal + extra * (subtotal > 0 ? l.Subtotal / subtotal : 1m / lines.Count));
            ResolvedTaxCode? code = catalog.Resolve(g.Key, date);
            bool charges = code != null && code.Treatment != TaxTreatment.ReverseCharge;
            decimal divisor = 100m + (charges && invoice.PricesIncludeTax ? code!.Percent : 0m);
            Dictionary<(string, string), decimal> tax = charges
                ? code!.Parts.GroupBy(p => (p.AgencyId, p.PartId)).ToDictionary(p => p.Key, p => amount * p.Sum(x => x.Percent) / divisor)
                : new Dictionary<(string, string), decimal>();
            return (CodeId: g.Key, BeforeTax: amount - (invoice.PricesIncludeTax ? tax.Values.Sum() : 0m), Tax: tax);
        }).ToList();

        decimal beforeTax = groups.Sum(g => g.BeforeTax);
        if (beforeTax == 0)
        {
            return [SalePiece.Whole(sale.TaxCodeId)];
        }

        Dictionary<(string, string), decimal> taxTotals = groups.SelectMany(g => g.Tax)
            .GroupBy(t => t.Key)
            .Select(t => (t.Key, Total: t.Sum(x => x.Value)))
            .Where(t => t.Total != 0)
            .ToDictionary(t => t.Key, t => t.Total);
        return groups.Select(g => new SalePiece(g.CodeId, g.BeforeTax / beforeTax,
            taxTotals.ToDictionary(t => t.Key, t => g.Tax.GetValueOrDefault(t.Key) / t.Value))).ToList();
    }

    /// <summary>Each sale with the day the return counts it and the share of it counted then: the invoice's tax point, or on cash basis each payment's share as the Sales Tax page counts it.</summary>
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

        foreach ((Revenue sale, DateTime date, decimal fraction, bool unconverted) in SalesTaxReturns.CashBasisSales(data, invoices).Where(s => InPeriod(s.Date)))
        {
            if (unconverted)
            {
                waiting();
                continue;
            }

            yield return (sale, date, fraction);
        }
    }
}
