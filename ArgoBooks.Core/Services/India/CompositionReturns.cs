using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>A value before tax and the GST on it by head: one row of CMP-08 or GSTR-4.</summary>
public readonly record struct GstValue(decimal Value, GstHeads Tax)
{
    public static GstValue operator +(GstValue a, GstValue b) => new(a.Value + b.Value, a.Tax + b.Tax);
}

/// <summary>A composition dealer's sales between two dates, net of credit notes and refunds: those the levy is on, and the exempt ones.</summary>
public sealed record CompositionSales(decimal Levied, decimal Exempt)
{
    public decimal Total => Levied + Exempt;

    /// <summary>True when the period has any sale or refund at all, even one that comes to nothing.</summary>
    public bool HasRecords { get; init; }

    public bool Pending { get; init; }
}

/// <summary>CMP-08 for a quarter, as table 3 of the form lays it out (CGST Rules r.62(1)(i), form in N 20/2019-CT).</summary>
/// <param name="Percent">The composition rate for the kind of business, CGST and SGST together, such as 1.</param>
/// <param name="Outward">Row 1: sales including exempt ones, with the composition tax.</param>
/// <param name="Exempt">The part of row 1's value that is exempt.</param>
/// <param name="Reverse">Row 2: purchases under reverse charge, imported services included, with the GST on them.</param>
public sealed record Cmp08Statement(DateTime PeriodStart, DateTime PeriodEnd, DateTime Due, decimal Percent, GstValue Outward, decimal Exempt, GstValue Reverse)
{
    /// <summary>Row 3. A negative total is carried to the next quarter by the portal.</summary>
    public GstHeads Payable => Outward.Tax + Reverse.Tax;

    public decimal ToPay => Math.Max(0m, Payable.Total);

    public bool HasRecords { get; init; }

    public bool Pending { get; init; }

    /// <summary>True when the registration has no composition rate for its kind of business.</summary>
    public bool NoRate { get; init; }

    /// <summary>Row 4: interest under CGST Act s.50(1) at the yearly percent, on each head's tax, for the days after the due date until it is paid.</summary>
    public GstHeads InterestOn(DateTime paidOn, decimal percent)
    {
        int days = (paidOn.Date - Due.Date).Days;
        if (days <= 0 || percent <= 0)
        {
            return default;
        }

        decimal Of(decimal tax) => tax <= 0 ? 0m : CompositionReturns.Round(tax * percent / 100m * days / 365m);
        return new GstHeads(Of(Payable.Igst), Of(Payable.Cgst), Of(Payable.Sgst));
    }
}

/// <summary>Which part of GSTR-4's table 4 a purchase goes in.</summary>
public enum Gstr4Table
{
    /// <summary>4A: from a registered supplier, other than reverse charge.</summary>
    Registered,

    /// <summary>4B: from a registered supplier, under reverse charge.</summary>
    RegisteredReverse,

    /// <summary>4C: from an unregistered supplier.</summary>
    Unregistered,

    /// <summary>4D: imported services.</summary>
    ImportedServices
}

/// <summary>One row of GSTR-4's table 4: the purchases from one supplier at one rate.</summary>
/// <param name="Rate">CGST and SGST together, or the IGST rate; 0 for 4C's one total of purchases without reverse charge.</param>
public sealed record Gstr4Purchase(Gstr4Table Table, string? Gstin, string Supplier, string? Pan, bool ReverseCharge, decimal Rate, bool InterState,
    GstValue Amount);

/// <summary>Where a quarter's CMP-08 stands for GSTR-4's table 5.</summary>
public enum Gstr4QuarterState
{
    /// <summary>The quarter hasn't ended.</summary>
    NotYet,

    /// <summary>The quarter has ended and its figures come from the books.</summary>
    Books,

    /// <summary>Its CMP-08 is filed, and the figures are the ones filed.</summary>
    Filed
}

/// <summary>One quarter of GSTR-4's table 5: the sales and reverse charge its CMP-08 paid tax on.</summary>
public sealed record Gstr4Quarter(DateTime Start, DateTime End, Gstr4QuarterState State, GstValue Outward, GstValue Reverse)
{
    public GstHeads Paid => Outward.Tax + Reverse.Tax;
}

/// <summary>One rate of GSTR-4's table 6 for sales.</summary>
public sealed record Gstr4SalesRow(decimal Rate, GstValue Amount);

/// <summary>GSTR-4 for a financial year (CGST Rules r.62(1)(ii)), laid out as GSTN's GSTR-4 (Annual) offline tool lays out its sheets.</summary>
public sealed record Gstr4Return(DateTime YearStart, DateTime YearEnd, DateTime Due, decimal Percent, IReadOnlyList<Gstr4Purchase> Purchases,
    IReadOnlyList<Gstr4Quarter> Quarters, IReadOnlyList<Gstr4SalesRow> Sales, GstValue Reverse)
{
    /// <summary>Purchases with GST whose supplier has no GSTIN in the books, which table 4A can't list.</summary>
    public int WithoutGstin { get; init; }

    public bool Pending { get; init; }

    public bool HasSales { get; init; }

    public GstHeads Payable => Sales.Aggregate(default(GstHeads), (sum, row) => sum + row.Amount.Tax) + Reverse.Tax;
}

/// <summary>Works out a composition dealer's CMP-08 and GSTR-4 from the books: sales from invoices, bills of supply and counter sales less credit notes and refunds, and purchases from expenses.</summary>
public static class CompositionReturns
{
    public const string Cmp08 = "cmp-08";
    public const string Gstr4 = "gstr-4";

    /// <summary>The composition rate for the registration's kind of business on the day, CGST and SGST together, or null when it has none.</summary>
    public static decimal? PercentFor(TaxRegistration reg, DateTime date, SalesTaxRulesService rules) =>
        MethodOf(reg, rules)?.Rates.Where(r => string.Equals(r.Option, reg.SchemeOption, StringComparison.OrdinalIgnoreCase) && r.From <= date)
            .MaxBy(r => r.From)?.Percent;

    /// <summary>The most a composition dealer may sell in a year, for its kind of business and state.</summary>
    public static decimal? LimitFor(CompanyData data, TaxRegistration reg, SalesTaxRulesService rules) =>
        MethodOf(reg, rules)?.TurnoverLimitFor(reg.SchemeOption, SalesTaxPeriods.HomeRegionOf(data, reg));

    /// <summary>Whether the levy is on exempt sales too: rule 7 puts it on a trader's taxable sales only, and on all other kinds' whole turnover in the state.</summary>
    public static bool LevyOnExempt(TaxRegistration reg) => !string.Equals(reg.SchemeOption, "trader", StringComparison.OrdinalIgnoreCase);

    /// <summary>The registration's sales between two dates, on the days the returns count them, in its currency.</summary>
    public static CompositionSales SalesBetween(CompanyData data, TaxRegistration reg, DateTime from, DateTime to, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        var period = new SalesTaxPeriods.Period(from.Date, to.Date, null);
        var form = SalesTaxFormBooks.For(data, reg, period, rules);
        decimal levied = 0m, exempt = 0m;
        bool any = false, pending = form.Pending;

        // A bad debt written off still owes the levy, as GST has no relief for one.
        foreach (FormAmount amount in form.Amounts.Where(a => a.Own && a.Kind is FormRecordKind.Sale or FormRecordKind.Refund))
        {
            decimal value = amount.Kind == FormRecordKind.Sale ? amount.BeforeTax : -amount.BeforeTax;
            any |= value != 0;
            if (IsExempt(amount.Treatment))
            {
                exempt += value;
            }
            else
            {
                levied += value;
            }
        }

        // A credit note made after its section 34(2) cut-off doesn't reduce the GST turnover, so the refund it booked is counted back.
        if (!SalesTaxReturns.UsesCashBasis(reg, rules))
        {
            string currency = SalesTaxRegistrations.CurrencyOf(data, reg, rules);
            var invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
            var catalog = new TaxCodeCatalog(data, rules);
            foreach (CorrectionNote note in CorrectionNotes.All(data).Where(n => n.Kind == DocumentKind.CreditNote && n.Status == CorrectionNoteStatus.Issued && n.WithoutGst))
            {
                decimal lines = note.Lines.Sum(l => l.Taxable);
                decimal exemptShare = lines == 0 ? 0m
                    : note.Lines.Where(l => IsExempt(catalog.Resolve(l.TaxCodeId, note.Date)?.Treatment)).Sum(l => l.Taxable) / lines;
                foreach (Payment payment in new[] { note.CreditPaymentId, note.RefundPaymentId }
                             .Select(id => id == null ? null : data.Payments.FirstOrDefault(p => p.Id == id))
                             .OfType<Payment>()
                             .Where(p => p.Date.Date >= period.Start && p.Date.Date <= period.End))
                {
                    decimal? back = SalesTaxReturns.InCurrency(RefundAggregator.SalesBeforeTax(payment, invoices), payment.OriginalCurrency,
                        payment.IsPendingConversion, SalesTaxReturns.UsdPerUnit(payment), payment.Date, currency);
                    if (back is not { } added)
                    {
                        pending = true;
                        continue;
                    }

                    exempt += added * exemptShare;
                    levied += added * (1m - exemptShare);
                }
            }
        }

        return new CompositionSales(Round(levied), Round(exempt)) { HasRecords = any, Pending = pending };
    }

    /// <summary>CMP-08 for the quarter of <paramref name="ret"/> from the books.</summary>
    public static Cmp08Statement Statement(CompanyData data, TaxRegistration reg, ScheduledReturn ret, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        CompositionSales sales = SalesBetween(data, reg, ret.PeriodStart, ret.PeriodEnd, rules);
        decimal? percent = PercentFor(reg, ret.PeriodStart, rules);
        GstHeads levy = Levy(LevyOnExempt(reg) ? sales.Total : sales.Levied, percent ?? 0m);
        var purchases = Purchases(data, reg, ret.PeriodStart, ret.PeriodEnd, rules);
        return new Cmp08Statement(ret.PeriodStart, ret.PeriodEnd, ret.Due, percent ?? 0m, new GstValue(sales.Total, levy), sales.Exempt, purchases.Reverse)
        {
            HasRecords = sales.HasRecords,
            Pending = sales.Pending || purchases.Pending,
            NoRate = percent == null
        };
    }

    /// <summary>CMP-08's figures for the GST Returns page and the filing record: table 3's rows, and the tax to pay in cash.</summary>
    public static GstReturnFigures Cmp08Figures(GstReturnQuery query)
    {
        Cmp08Statement statement = Statement(query.Data, query.Registration, query.Return, query.Rules);
        GstHeads reverse = statement.Reverse.Tax;
        return new GstReturnFigures
        {
            Lines =
            [
                new GstReturnLine("value.sales", "Sales, including exempt", statement.Outward.Value),
                new GstReturnLine("value.exempt", "Exempt sales", statement.Exempt),
                new GstReturnLine("sales.cgst", "CGST on sales", statement.Outward.Tax.Cgst),
                new GstReturnLine("sales.sgst", "SGST on sales", statement.Outward.Tax.Sgst),
                new GstReturnLine("value.reverse", "Purchases under reverse charge", statement.Reverse.Value),
                new GstReturnLine("reverse.igst", "IGST on reverse charge", reverse.Igst),
                new GstReturnLine("reverse.cgst", "CGST on reverse charge", reverse.Cgst),
                new GstReturnLine("reverse.sgst", "SGST on reverse charge", reverse.Sgst),
                new GstReturnLine("paid.cash", "Paid in cash", Round(statement.ToPay)),
            ],
            Amount = Round(statement.ToPay),
            AmountKind = GstAmountKind.ToPay,
            IsNil = !statement.HasRecords && statement.Reverse.Value == 0 && reverse.Total == 0,
            Problems = ProblemsOf(statement)
        };
    }

    /// <summary>A filed CMP-08's figures as it was filed, or null when its copy doesn't hold them, such as one filed before these figures were kept.</summary>
    public static Cmp08Statement? AsFiled(GstFiledReturn filed, decimal percent)
    {
        var lines = filed.Lines.GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.Last().Amount);
        if (!lines.ContainsKey("value.sales"))
        {
            return filed.Nil
                ? new Cmp08Statement(filed.PeriodStart, filed.PeriodEnd, filed.DueDate ?? filed.PeriodEnd, percent, default, 0m, default)
                : null;
        }

        decimal Of(string key) => lines.GetValueOrDefault(key);
        return new Cmp08Statement(filed.PeriodStart, filed.PeriodEnd, filed.DueDate ?? filed.PeriodEnd, percent,
            new GstValue(Of("value.sales"), new GstHeads(0m, Of("sales.cgst"), Of("sales.sgst"))), Of("value.exempt"),
            new GstValue(Of("value.reverse"), new GstHeads(Of("reverse.igst"), Of("reverse.cgst"), Of("reverse.sgst"))))
        {
            HasRecords = Of("value.sales") != 0
        };
    }

    /// <summary>GSTR-4 for the year of <paramref name="ret"/> from the books, with each quarter's CMP-08 as filed, from the books once the quarter has ended, or not yet.</summary>
    public static Gstr4Return Annual(CompanyData data, TaxRegistration reg, ScheduledReturn ret, DateTime today, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        DateTime start = ret.PeriodStart.Date, end = ret.PeriodEnd.Date;
        CompositionSales sales = SalesBetween(data, reg, start, end, rules);
        decimal percent = PercentFor(reg, end, rules) ?? PercentFor(reg, start, rules) ?? 0m;
        var purchases = Purchases(data, reg, start, end, rules);

        decimal levied = LevyOnExempt(reg) ? sales.Total : sales.Levied;
        var rows = new List<Gstr4SalesRow> { new(percent, new GstValue(levied, Levy(levied, percent))) };
        if (levied != sales.Total)
        {
            rows.Add(new Gstr4SalesRow(0m, new GstValue(sales.Total - levied, default)));
        }

        var filedReturns = GstFilings.Of(data, reg).Where(f => string.Equals(f.ReturnId, Cmp08, StringComparison.OrdinalIgnoreCase)).ToList();
        var quarters = new List<Gstr4Quarter>();
        for (DateTime from = start; from <= end; from = from.AddMonths(3))
        {
            DateTime to = from.AddMonths(3).AddDays(-1);
            var quarter = new ScheduledReturn(ret.Rule, from, to, to, to);
            if (filedReturns.LastOrDefault(f => f.PeriodStart.Date == from && f.PeriodEnd.Date == to) is { } filed
                && AsFiled(filed, percent) is { } copy)
            {
                quarters.Add(new Gstr4Quarter(from, to, Gstr4QuarterState.Filed, copy.Outward, copy.Reverse));
                continue;
            }

            if (to >= today.Date)
            {
                quarters.Add(new Gstr4Quarter(from, to, Gstr4QuarterState.NotYet, default, default));
                continue;
            }

            Cmp08Statement books = Statement(data, reg, quarter, rules);
            bool paid = filedReturns.Any(f => f.PeriodStart.Date == from && f.PeriodEnd.Date == to)
                || SalesTaxPeriods.FilingsOf(data, reg).Any(f => f.PeriodStart.Date == from && f.PeriodEnd.Date == to);
            quarters.Add(new Gstr4Quarter(from, to, paid ? Gstr4QuarterState.Filed : Gstr4QuarterState.Books, books.Outward, books.Reverse));
        }

        return new Gstr4Return(start, end, ret.Due, percent, purchases.Rows, quarters, rows, purchases.Reverse)
        {
            WithoutGstin = purchases.WithoutGstin,
            Pending = sales.Pending || purchases.Pending,
            HasSales = sales.HasRecords
        };
    }

    /// <summary>GSTR-4's figures for the GST Returns page and the filing record: the year's sales, composition tax, reverse charge and purchases.</summary>
    public static GstReturnFigures Gstr4Figures(GstReturnQuery query)
    {
        var data = query.Data;
        var reg = query.Registration;
        CompositionSales sales = SalesBetween(data, reg, query.Return.PeriodStart, query.Return.PeriodEnd, query.Rules);
        decimal percent = PercentFor(reg, query.Return.PeriodEnd, query.Rules) ?? PercentFor(reg, query.Return.PeriodStart, query.Rules) ?? 0m;
        GstHeads levy = Levy(LevyOnExempt(reg) ? sales.Total : sales.Levied, percent);
        var purchases = Purchases(data, reg, query.Return.PeriodStart, query.Return.PeriodEnd, query.Rules);
        decimal Table(Gstr4Table table) => purchases.Rows.Where(r => r.Table == table).Sum(r => r.Amount.Value);
        GstHeads reverse = purchases.Reverse.Tax;
        return new GstReturnFigures
        {
            Lines =
            [
                new GstReturnLine("value.sales", "Sales, including exempt", sales.Total),
                new GstReturnLine("value.exempt", "Exempt sales", sales.Exempt),
                new GstReturnLine("sales.cgst", "CGST on sales", levy.Cgst),
                new GstReturnLine("sales.sgst", "SGST on sales", levy.Sgst),
                new GstReturnLine("value.reverse", "Purchases under reverse charge", purchases.Reverse.Value),
                new GstReturnLine("reverse.igst", "IGST on reverse charge", reverse.Igst),
                new GstReturnLine("reverse.cgst", "CGST on reverse charge", reverse.Cgst),
                new GstReturnLine("reverse.sgst", "SGST on reverse charge", reverse.Sgst),
                new GstReturnLine("purchases.4a", "Purchases from registered suppliers", Table(Gstr4Table.Registered)),
                new GstReturnLine("purchases.4b", "Reverse charge, from registered suppliers", Table(Gstr4Table.RegisteredReverse)),
                new GstReturnLine("purchases.4c", "From unregistered suppliers", Table(Gstr4Table.Unregistered)),
                new GstReturnLine("purchases.4d", "Imported services", Table(Gstr4Table.ImportedServices)),
            ],
            AmountKind = GstAmountKind.None,
            // The lower late fee of N 21/2021-CT is for a return whose central tax is nil.
            IsNil = levy.Total == 0 && reverse.Total == 0,
            Problems = ProblemsOf(sales.Pending || purchases.Pending, PercentFor(reg, query.Return.PeriodStart, query.Rules) == null)
        };
    }

    private sealed record PurchaseBook(List<Gstr4Purchase> Rows, GstValue Reverse, int WithoutGstin, bool Pending);

    /// <summary>The period's purchases as GSTR-4's table 4 sorts them, and the reverse charge on them that CMP-08's row 2 pays.</summary>
    private static PurchaseBook Purchases(CompanyData data, TaxRegistration reg, DateTime from, DateTime to, SalesTaxRulesService rules)
    {
        string currency = SalesTaxRegistrations.CurrencyOf(data, reg, rules);
        var rows = new List<Gstr4Purchase>();
        GstValue reverse = default;
        int withoutGstin = 0;
        bool pending = false;

        foreach (Expense expense in data.Expenses)
        {
            List<RecordedTaxPart> parts = expense.TaxParts.Where(p => p.AgencyId == reg.AgencyId && GstReturnBooks.HeadOf(p.PartId, p.Name) != null).ToList();
            bool reverseCharge = parts.Any(p => p.ReverseCharge);
            // Reverse charge is owed on its tax point, as GSTR-3B counts it, and other purchases go by their date.
            DateTime day = reverseCharge ? ReverseChargePurchases.TaxPoint(data, expense) : expense.Date.Date;
            if (day < from.Date || day > to.Date)
            {
                continue;
            }

            Supplier? supplier = expense.SupplierId is { } id ? data.GetSupplier(id) : null;
            List<RecordedTaxPart> charged = parts.Where(p => p.ReverseCharge == reverseCharge).ToList();

            decimal? Converted(decimal amount, decimal usdPerUnit) => amount == 0 ? 0m
                : SalesTaxReturns.InCurrency(amount, expense.OriginalCurrency, expense.IsPendingConversion, usdPerUnit, expense.Date, currency);

            Gstr4Table? table;
            if (reverseCharge)
            {
                table = !ReverseChargePurchases.IsInIndia(supplier) || IsImportedService(expense.TaxCodeId) ? Gstr4Table.ImportedServices
                    : ReverseChargePurchases.IsRegistered(supplier) ? Gstr4Table.RegisteredReverse
                    : Gstr4Table.Unregistered;
            }
            else if (!ReverseChargePurchases.IsInIndia(supplier))
            {
                table = null;
            }
            else if (charged.Any(p => p.Amount != 0))
            {
                table = ReverseChargePurchases.IsRegistered(supplier) && supplier!.India!.Gstin is { Length: > 0 } ? Gstr4Table.Registered : null;
                if (table == null)
                {
                    withoutGstin++;
                }
            }
            else
            {
                table = supplier?.India?.GstStatus == GstStatus.Unregistered ? Gstr4Table.Unregistered : null;
            }

            if (table is not { } where)
            {
                continue;
            }

            bool interState = charged.Any(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == "igst");
            if (where == Gstr4Table.Unregistered && !reverseCharge)
            {
                decimal? value = Converted(expense.Total - expense.TaxAmount, SalesTaxReturns.UsdPerUnit(expense));
                if (value == null)
                {
                    pending = true;
                    continue;
                }

                rows.Add(new Gstr4Purchase(where, null, supplier?.Name ?? string.Empty, supplier?.India?.Pan, false, 0m, false, new GstValue(Round(value.Value), default)));
                continue;
            }

            // Each rate's value counts once, though CGST and SGST each carry it.
            var slabs = charged.GroupBy(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == "igst" ? p.Percent : p.Percent * 2m).ToList();
            bool missing = false;
            foreach (var slab in slabs)
            {
                decimal taxable = slab.Max(p => p.Taxable);
                if (taxable == 0 && slabs.Count == 1 && !reverseCharge)
                {
                    taxable = expense.Total - expense.TaxAmount;
                }

                decimal taxRate = reverseCharge ? SalesTaxReturns.UsdPerUnit(expense) : SalesTaxReturns.TaxUsdPerUnit(expense);
                decimal? value = Converted(taxable, SalesTaxReturns.UsdPerUnit(expense));
                decimal? igst = Converted(slab.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == "igst").Sum(p => p.Amount), taxRate);
                decimal? cgst = Converted(slab.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == "cgst").Sum(p => p.Amount), taxRate);
                decimal? sgst = Converted(slab.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == "sgst").Sum(p => p.Amount), taxRate);
                if (value == null || igst == null || cgst == null || sgst == null)
                {
                    missing = true;
                    continue;
                }

                var amount = new GstValue(Round(value.Value), new GstHeads(Round(igst.Value), Round(cgst.Value), Round(sgst.Value)));
                rows.Add(new Gstr4Purchase(where, ReverseChargePurchases.IsRegistered(supplier) ? supplier!.India!.Gstin : null, supplier?.Name ?? string.Empty,
                    supplier?.India?.Pan, reverseCharge, slab.Key, interState, amount));
                if (reverseCharge)
                {
                    reverse += amount;
                }
            }

            pending |= missing;
        }

        // The offline tool takes one row for each supplier and rate, and one total of 4C's purchases without reverse charge.
        var merged = rows
            .GroupBy(r => (r.Table, Key: r.Table == Gstr4Table.Unregistered && !r.ReverseCharge ? "" : r.Gstin ?? r.Pan ?? r.Supplier, r.ReverseCharge, r.Rate, r.InterState))
            .Select(g => g.Count() == 1 ? g.First() : g.First() with
            {
                Supplier = g.Key.Key.Length == 0 ? string.Empty : g.First().Supplier,
                Amount = g.Aggregate(default(GstValue), (sum, r) => sum + r.Amount)
            })
            .OrderBy(r => r.Table)
            .ThenBy(r => r.Table == Gstr4Table.Unregistered && !r.ReverseCharge ? 1 : 0)
            .ThenByDescending(r => r.Amount.Value)
            .ToList();
        return new PurchaseBook(merged, reverse, withoutGstin, pending);
    }

    private static GstHeads Levy(decimal value, decimal percent)
    {
        decimal half = Round(value * percent / 200m);
        return new GstHeads(0m, half, half);
    }

    private static bool IsExempt(TaxTreatment? treatment) => treatment is TaxTreatment.Exempt or TaxTreatment.OutOfScope;

    private static bool IsImportedService(string? codeId) =>
        codeId != null && codeId.Contains("import-services", StringComparison.OrdinalIgnoreCase);

    private static FilingMethodRule? MethodOf(TaxRegistration reg, SalesTaxRulesService rules) =>
        rules.For(reg.Country)?.FilingMethods.FirstOrDefault(m => m.Id == reg.FilingMethodId);

    private static IReadOnlyList<DueText> ProblemsOf(Cmp08Statement statement) => ProblemsOf(statement.Pending, statement.NoRate);

    private static IReadOnlyList<DueText> ProblemsOf(bool pending, bool noRate)
    {
        var problems = new List<DueText>();
        if (pending)
        {
            problems.Add(new DueText("Some amounts are waiting for an exchange rate."));
        }

        if (noRate)
        {
            problems.Add(new DueText("Choose your composition rate in the GST registration."));
        }

        return problems;
    }

    internal static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
