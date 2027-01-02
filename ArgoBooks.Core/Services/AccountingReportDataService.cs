using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Service for computing accounting report data from transaction records.
/// Aggregates from Revenue, Expense, Invoice, Payment, PurchaseOrder, and InventoryItem data
/// without using a Chart of Accounts or double-entry bookkeeping.
/// </summary>
public partial class AccountingReportDataService(CompanyData? companyData, ReportFilters filters, ITranslationProvider? translationProvider = null)
{
    private readonly ITranslationProvider _translationProvider = translationProvider ?? DefaultTranslationProvider.Instance;

    /// <summary>
    /// Gets the company's configured currency code, defaulting to USD.
    /// </summary>
    private string GetCurrencyCode()
    {
        return companyData?.Settings.Localization.Currency ?? "USD";
    }

    // Lazily computed, report-wide display currency decision (see DisplayCode).
    private string? _displayCode;

    /// <summary>
    /// The single currency the whole report is rendered in (docs/Calculations.md Rule 4).
    ///
    /// Chosen ONCE per report so a printed document is never a mix of currencies:
    /// <list type="bullet">
    ///   <item>USD company => "USD" (identity, no conversion).</item>
    ///   <item>Non-USD company AND an exact-date USD->code rate is cached for EVERY date the report
    ///         converts => the company currency, converting each value at its OWN date.</item>
    ///   <item>Otherwise (any needed exact-date rate missing, or no rate service) => "USD" fallback,
    ///         showing the entire report in USD.</item>
    /// </list>
    /// </summary>
    private string DisplayCode => _displayCode ??= ResolveDisplayCode();

    private Dictionary<string, Invoice>? _invoicesById;

    private IReadOnlyDictionary<string, Invoice> InvoicesById =>
        _invoicesById ??= ProfitCalculator.BuildInvoiceLookup(companyData!.Invoices);

    private Dictionary<Payment, decimal>? _feesReturned;

    private IReadOnlyDictionary<Payment, decimal> FeesReturned => _feesReturned ??= RefundAggregator.FeesReturned(companyData!.Payments);

    private decimal RefundPreTaxUSD(Payment refund) => RefundAggregator.PreTaxPortionUSD(refund, InvoicesById, FeesReturned.GetValueOrDefault(refund));

    private PurchaseTaxRule? _purchaseTaxRule;

    private HashSet<string>? _payrollExpenseIds;

    /// <summary>Every expense a pay run recorded, which the Income Statement counts from the pay runs instead.</summary>
    private HashSet<string> PayrollExpenseIds => _payrollExpenseIds ??= PayrollBooks.ExpenseIds(companyData!);

    private PurchaseTaxRule Rule => _purchaseTaxRule ??= PurchaseTax.RuleFor(companyData, SalesTaxRules);

    /// <summary>The sales tax rules the report reads, or null for the app's shared copy.</summary>
    public SalesTaxRulesService? SalesTaxRules { get; init; }

    private Dictionary<string, decimal>? _capitalizedShares;

    /// <summary>The share of each expense that bought a fixed asset, which counts as depreciation over the years rather than as an expense now.</summary>
    private Dictionary<string, decimal> CapitalizedShares =>
        _capitalizedShares ??= AssetDepreciation.CapitalizedShares(companyData!.Expenses, companyData.Assets, Rule);

    /// <summary>An amount on a fixed asset in <see cref="DisplayCode"/>, at its purchase date unless another is given, or null when that rate is missing.</summary>
    private decimal? AssetToDisplay(FixedAsset asset, decimal amount, DateTime? date = null) =>
        amount == 0 ? 0m : DisplayCurrency.FromNative(amount, asset.Currency, DisplayCode, (date ?? asset.PurchaseDate).Date);

    /// <summary>The fixed assets' depreciation and their gains or losses on leaving the books in the report's range.</summary>
    private (decimal Depreciation, decimal GainOnDisposal, bool Pending) AssetFiguresInRange()
    {
        decimal depreciation = 0m, gain = 0m;
        var pending = false;
        foreach (var asset in companyData!.Assets)
        {
            if (AssetToDisplay(asset, AssetDepreciation.Between(asset, RangeStart, RangeEnd)) is { } booked)
                depreciation += booked;
            else
                pending = true;

            if (asset.DisposedDate is not { } gone || !IsInDateRange(gone))
                continue;
            var proceeds = AssetToDisplay(asset, asset.Proceeds, gone);
            var bookValue = AssetToDisplay(asset, AssetDepreciation.BookValueAtDisposal(asset));
            if (proceeds is { } p && bookValue is { } b)
                gain += p - b;
            else
                pending = true;
        }
        return (depreciation, gain, pending);
    }

    /// <summary>What fixed assets sold for on days from <paramref name="from"/> to <paramref name="to"/>, and whether any rate was missing.</summary>
    private (decimal Proceeds, bool Pending) AssetSaleProceeds(DateTime from, DateTime to)
    {
        decimal total = 0m;
        var pending = false;
        foreach (var asset in companyData!.Assets.Where(a => a.DisposedDate is { } gone && gone >= from && gone <= to))
        {
            if (AssetToDisplay(asset, asset.Proceeds, asset.DisposedDate) is { } proceeds)
                total += proceeds;
            else
                pending = true;
        }
        return (total, pending);
    }

    private string ResolveDisplayCode() => companyData == null
        ? "USD"
        : DisplayCurrency.Resolve(GetCurrencyCode(), DisplayCurrency.ReportDates(companyData, filters.EndDate));

    /// <summary>
    /// A USD amount in <see cref="DisplayCode"/> at its transaction's date (docs/Calculations.md Rule 4), so a
    /// total equals the sum of its rows converted at each row's own date.
    /// </summary>
    private decimal ToDisplay(decimal amountUSD, DateTime date) => DisplayCurrency.FromUSD(amountUSD, DisplayCode, date);

    /// <summary>
    /// The end date used for point-in-time valuations (inventory, balances "as of").
    /// </summary>
    private DateTime EndDateForValuation => (filters.EndDate ?? DateTime.Today).Date;

    /// <summary>
    /// Gets a subtitle indicating the currency the report is rendered in (the resolved DisplayCode,
    /// so the fallback case correctly reads "Amounts in USD").
    /// </summary>
    private string GetCurrencySubtitle()
    {
        return $"Amounts in {DisplayCode}";
    }

    private const string PendingText = "Pending";

    /// <summary>
    /// Formats a currency amount that is ALREADY in <see cref="DisplayCode"/> (conversion happens at
    /// production via <see cref="ToDisplay"/>), so this only formats; it does not convert.
    /// </summary>
    private string FormatCurrency(decimal amount)
    {
        return CurrencyInfo.FormatAmount(amount, DisplayCode);
    }

    /// <summary>
    /// Formats a currency amount, wrapping negative values in parentheses.
    /// </summary>
    private string FormatCurrencyWithSign(decimal amount)
    {
        // Rounded before the sign test, so a remainder under a cent shows as $0.00 and not ($0.00).
        var shown = Math.Round(amount, CurrencyInfo.GetByCode(DisplayCode).DecimalPlaces, MidpointRounding.AwayFromZero);
        if (shown < 0)
            return $"({FormatCurrency(-shown)})";
        return FormatCurrency(shown == 0 ? 0m : shown);
    }

    /// <summary>
    /// Checks whether a date falls within the configured filter range.
    /// </summary>
    private bool IsInDateRange(DateTime date)
    {
        // Compared by day, because a report range selects whole days while a transaction carries a time of day and a custom end date is midnight.
        if (filters.StartDate.HasValue && date.Date < filters.StartDate.Value.Date)
            return false;
        if (filters.EndDate.HasValue && date.Date > filters.EndDate.Value.Date)
            return false;
        return true;
    }

    /// <summary>
    /// The same whole days as <see cref="IsInDateRange"/>, as the [start, end] the aggregators take.
    /// An unset end is open, as an unset start is.
    /// </summary>
    private DateTime RangeStart => filters.StartDate?.Date ?? DateTime.MinValue;

    private DateTime RangeEnd => filters.EndDate is { } end && end.Date < DateTime.MaxValue.Date
        ? end.Date.AddDays(1).AddTicks(-1)
        : DateTime.MaxValue;

    /// <summary>
    /// Checks whether a date falls on or before the end date filter.
    /// Used for cumulative/balance calculations.
    /// </summary>
    private bool IsOnOrBeforeEndDate(DateTime date)
    {
        if (filters.EndDate.HasValue && date.Date > filters.EndDate.Value.Date)
            return false;
        return true;
    }

    /// <summary>
    /// Issued invoices with money still owed at the end date, and how much (USD). The balance is
    /// rebuilt from the payments dated on or before that date, because an invoice's stored status
    /// and balance are today's: one paid after the end date was still owed on it. An invoice with
    /// no payment rows (imported with only a paid amount) has no dates to rebuild from, so its
    /// stored figures stand.
    /// </summary>
    private List<(Invoice Invoice, decimal BalanceUSD)> GetReceivablesAsOfEndDate()
    {
        // A credit note comes off what was owed the way a payment does.
        var paymentsByInvoice = companyData!.Payments
            .Where(p => ((!p.IsRefund && p.Amount > 0) || p.IsCreditNote) && !string.IsNullOrEmpty(p.InvoiceId))
            .ToLookup(p => p.InvoiceId);

        var receivables = new List<(Invoice, decimal)>();
        foreach (var invoice in companyData.Invoices.Where(i => i.Status != InvoiceStatus.Cancelled
                                                                && i.Status != InvoiceStatus.Draft
                                                                && IsOnOrBeforeEndDate(i.IssueDate)))
        {
            var payments = paymentsByInvoice[invoice.Id].ToList();
            var paidByEnd = payments.Where(p => IsOnOrBeforeEndDate(p.Date)).ToList();
            decimal balanceUSD;
            if (payments.Count == 0)
            {
                balanceUSD = invoice.Status == InvoiceStatus.Paid ? 0m : invoice.EffectiveBalanceUSD;
            }
            else if (invoice.Total > 0 && paidByEnd.All(p =>
                         string.Equals(p.OriginalCurrency, invoice.OriginalCurrency, StringComparison.OrdinalIgnoreCase)))
            {
                // The share still owed in the invoice's own currency, valued at the invoice's rate.
                var owed = Math.Round(invoice.Total - paidByEnd.Sum(p => Math.Abs(p.Amount)), 2, MidpointRounding.AwayFromZero);
                balanceUSD = owed <= 0 ? 0m : invoice.EffectiveTotalUSD * Math.Min(1m, owed / invoice.Total);
            }
            else
            {
                balanceUSD = Math.Max(0m, invoice.EffectiveTotalUSD - paidByEnd.Sum(p => Math.Abs(p.EffectiveAmountUSD)));
            }

            if (Math.Round(balanceUSD, 2, MidpointRounding.AwayFromZero) > 0)
                receivables.Add((invoice, balanceUSD));
        }
        return receivables;
    }

    /// <summary>
    /// What the sales with no invoice that are not marked paid were still owed on the end date, in
    /// <see cref="DisplayCode"/>: each sale's total less the credit notes its returns gave by then.
    /// </summary>
    private decimal UnpaidSalesOwedAtEndDate()
    {
        var creditedUSD = companyData!.Returns
            .Where(r => !string.IsNullOrEmpty(r.CreditNoteId))
            .Select(r => (r.OriginalTransactionId, Note: companyData.Payments.FirstOrDefault(p => p.Id == r.CreditNoteId)))
            .Where(c => c.Note != null && IsOnOrBeforeEndDate(c.Note.Date))
            .ToLookup(c => c.OriginalTransactionId, c => Math.Abs(c.Note!.EffectiveAmountUSD));

        return companyData.Revenues
            .Where(r => !RevenueAggregator.IsCollected(r)
                        && string.IsNullOrEmpty(r.InvoiceId)
                        && IsOnOrBeforeEndDate(r.Date))
            .Sum(r => ToDisplay(Math.Max(0m, r.EffectiveTotalUSD - creditedUSD[r.Id].Sum()), r.Date));
    }

    /// <summary>
    /// Dispatches to the appropriate report generation method based on report type.
    /// </summary>
    public AccountingTableData GetReportData(AccountingReportType reportType, IncomeComparison comparison = IncomeComparison.None)
    {
        return reportType switch
        {
            AccountingReportType.IncomeStatement => GetIncomeStatementData(comparison),
            AccountingReportType.BalanceSheet => GetBalanceSheetData(),
            AccountingReportType.CashFlowStatement => GetCashFlowData(),
            AccountingReportType.GeneralLedger => GetGeneralLedgerData(),
            AccountingReportType.AccountsReceivableAging => GetARAgingData(),
            AccountingReportType.AccountsPayableAging => GetAPAgingData(),
            AccountingReportType.TaxSummary => GetTaxSummaryData(),
            AccountingReportType.PayrollRemittance => GetPayrollRemittanceData(),
            AccountingReportType.ProductSales => GetProductSalesData(),
            AccountingReportType.CustomerStatement => GetCustomerStatementData(),
            AccountingReportType.SalesByCustomer => GetSalesByCustomerData(),
            AccountingReportType.ExpensesBySupplier => GetExpensesBySupplierData(),
            AccountingReportType.PayrollSummary => GetPayrollSummaryData(),
            AccountingReportType.Rentals => GetRentalsData(),
            AccountingReportType.AssetRegister => GetAssetRegisterData(),
            AccountingReportType.TrialBalance => GetTrialBalanceData(),
            AccountingReportType.InventoryValuation => GetInventoryValuationData(),
            AccountingReportType.OpenInvoices => GetOpenInvoicesData(),
            AccountingReportType.UnpaidBills => GetUnpaidBillsData(),
            AccountingReportType.SalesTaxLiability => GetSalesTaxLiabilityData(),
            AccountingReportType.StatementOfActivities => GetStatementOfActivitiesData(),
            AccountingReportType.FunctionalExpenses => GetFunctionalExpensesData(),
            _ => new AccountingTableData { Title = "Unknown Report" }
        };
    }

    /// <summary>
    /// Resolves a category name from a product ID by looking up the product's category.
    /// </summary>
    private string GetCategoryNameForProduct(string? productId)
    {
        if (string.IsNullOrEmpty(productId) || companyData == null)
            return "Uncategorized";

        var product = companyData.GetProduct(productId);
        if (product == null || string.IsNullOrEmpty(product.CategoryId))
            return "Uncategorized";

        var category = companyData.GetCategory(product.CategoryId);
        return category?.Name ?? "Uncategorized";
    }

    /// <summary>One transaction's tax at one rate, before the Tax Summary decides which rate to list it under.</summary>
    internal readonly record struct TaxPart(decimal Rate, decimal Taxable, bool Synced, decimal Amount);

    /// <summary>Shares the transaction's recorded tax across its lines, so the Tax Summary agrees with the Balance Sheet and the tax charts.</summary>
    private List<TaxPart> TaxParts(Transaction txn)
    {
        var taxDisplay = ToDisplay(txn.EffectiveTaxAmountUSD, txn.Date);
        if (taxDisplay == 0)
            return [];

        var synced = ImportTracking.IsFromSync(txn);

        // LineItem.TaxRate is a fraction (0.08); Transaction.TaxRate is a percentage (8).
        if (!LineAllocation.HasLineTax(txn.LineItems))
            return [new TaxPart(txn.TaxRate / 100m, txn.BeforeTax(txn.Amount - txn.Discount), synced, taxDisplay)];

        var linesSubtotal = txn.LineItems.Sum(l => l.Subtotal);
        return LineAllocation.AllocateTax(txn.LineItems, taxDisplay).Shares
            .Where(s => s.AmountUSD != 0)
            .Select(s => new TaxPart(
                s.Line.TaxRate,
                txn.BeforeTax(linesSubtotal == 0 ? s.Line.Subtotal : s.Line.Subtotal - txn.Discount * s.Line.Subtotal / linesSubtotal),
                synced,
                s.AmountUSD))
            .ToList();
    }

    /// <summary>Totals tax by rate, putting a tax several rates fit under one that other lines in the report use.</summary>
    internal static Dictionary<decimal, decimal> TaxByRate(IEnumerable<TaxPart> parts, IReadOnlyCollection<TaxPart> all)
    {
        var known = all
            .Select(p => SummaryRates(p.Rate, p.Taxable, p.Synced))
            .Where(r => r.Count == 1)
            .Select(r => r[0])
            .ToHashSet();

        var byRate = new Dictionary<decimal, decimal>();
        foreach (var part in parts)
        {
            var rates = SummaryRates(part.Rate, part.Taxable, part.Synced);
            var rate = rates.Where(known.Contains).DefaultIfEmpty(rates[0]).MinBy(r => Math.Abs(r - part.Rate));
            byRate[rate] = byRate.GetValueOrDefault(rate) + part.Amount;
        }
        return byRate;
    }

    /// <summary>A synced sale's rate is its tax divided by its price, so it may go under any of the shortest rates that give that tax to the cent.</summary>
    internal static IReadOnlyList<decimal> SummaryRates(decimal rate, decimal taxableBase, bool synced)
    {
        // A rate finer than a thousandth of a percent was not typed but worked out from cents, as a spreadsheet import does, so it is treated like a synced one.
        var workedOut = synced || Math.Round(rate, 5) != rate;
        if (!workedOut || taxableBase < 0.01m)
            return [Math.Round(rate, 5)];

        // Half a cent either way allows for the seller's system rounding a half cent up or down.
        var tax = Math.Round(taxableBase * rate, 2, MidpointRounding.AwayFromZero);
        var low = (tax - 0.005m) / taxableBase;
        var high = (tax + 0.005m) / taxableBase;
        for (var places = 2; places <= 5; places++)
        {
            var step = 1m / (decimal)Math.Pow(10, places);
            var rates = new List<decimal>();
            for (var candidate = Math.Ceiling(low / step) * step; candidate <= high; candidate += step)
                rates.Add(Math.Round(candidate, places));
            if (rates.Count > 0)
                return rates.OrderBy(r => Math.Abs(r - rate)).ToList();
        }
        return [Math.Round(rate, 5)];
    }

    /// <summary>
    /// Groups transaction pre-tax totals by category, derived from line items' product IDs.
    /// Uses Subtotal (pre-tax) because sales tax is a liability, not revenue/expense.
    /// Each transaction's USD amounts are converted to DisplayCode at the transaction's OWN date
    /// (docs/Calculations.md Rule 4) before being summed, so the result is already in
    /// DisplayCode.
    /// </summary>
    private Dictionary<string, decimal> GroupTransactionsByCategory(
        IEnumerable<Transaction> transactions)
    {
        var result = new Dictionary<string, decimal>();

        foreach (var txn in transactions)
        {
            var allocation = LineAllocation.Allocate(txn, LineAllocationBasis.PreTax, ToDisplay);
            if (!allocation.IsSplit)
            {
                // No lines, or lines that add up to 0 (a 100% discount): post the transaction's own
                // pre-tax amount so it isn't dropped.
                result["Uncategorized"] = result.GetValueOrDefault("Uncategorized") + allocation.UnallocatedUSD;
                continue;
            }

            foreach (var (lineItem, lineDisplay) in allocation.Shares)
            {
                var categoryName = GetCategoryNameForProduct(lineItem.ProductId);
                result[categoryName] = result.GetValueOrDefault(categoryName) + lineDisplay;
            }
        }

        return result;
    }

    /// <summary>
    /// What each expense cost the business (<see cref="PurchaseTax.CostUSD"/>) by category, leaving out the share that bought fixed assets (§16) and tracked stock bought: it is
    /// stock until it sells, when it shows as cost of goods sold (docs/Calculations.md §14). The rest of
    /// such an expense, shipping and fees included, is spread over its other lines, or goes under
    /// Uncategorized when they can't take it, as for any transaction (§13).
    /// </summary>
    private Dictionary<string, decimal> GroupExpensesByCategory(IEnumerable<Expense> expenses,
        Func<string?, string>? categoryOf = null, string uncategorized = "Uncategorized")
    {
        categoryOf ??= GetCategoryNameForProduct;
        var result = new Dictionary<string, decimal>();

        void Add(string category, decimal amount) => result[category] = result.GetValueOrDefault(category) + amount;

        foreach (var expense in expenses)
        {
            var capitalized = CapitalizedShares.GetValueOrDefault(expense.Id);
            if (capitalized >= 1)
                continue;

            var costUSD = PurchaseTax.CostUSD(expense, Rule);
            var afterStock = costUSD - CostOfGoodsAggregator.StockPurchaseUSD(expense) - costUSD * capitalized;
            // What is left after the stock never crosses zero: a supplier credit is below zero throughout.
            var remainingUSD = !expense.LineItems.Any(li => li.IsStockPurchase) ? costUSD * (1m - capitalized)
                : costUSD < 0 ? Math.Min(0m, afterStock) : Math.Max(0m, afterStock);
            var otherLines = expense.LineItems.Where(li => !li.IsStockPurchase).ToList();
            var allocation = LineAllocation.Allocate(otherLines, ToDisplay(remainingUSD, expense.Date));
            if (allocation.IsSplit)
            {
                foreach (var (line, lineDisplay) in allocation.Shares)
                    Add(categoryOf(line.ProductId), lineDisplay);
            }
            else if (remainingUSD != 0)
            {
                Add(uncategorized, ToDisplay(remainingUSD, expense.Date));
            }
        }

        return result;
    }

    #region Income Statement

    /// <summary>
    /// Generates Income Statement data showing revenue, expenses, and net income.
    /// </summary>
    private AccountingTableData GetIncomeStatementData(IncomeComparison comparison)
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = t.IncomeStatementTitle,
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = [],
            ColumnWidthRatios = [0.65, 0.35]
        };

        if (companyData == null)
        {
            AddEmptyIncomeStatement(data, t);
            return data;
        }

        var (columns, note) = IncomeColumns(comparison);
        var showChange = comparison == IncomeComparison.LastYear && columns.Count == 2;
        // Twelve months and a total only fit across a page without their cents.
        var wholeAmounts = comparison == IncomeComparison.ByMonth && columns.Count > 1;

        string Shown(decimal amount, bool signed)
        {
            if (wholeAmounts)
            {
                var rounded = Math.Round(amount, 0, MidpointRounding.AwayFromZero);
                var whole = MoneyFormat.Format(Math.Abs(rounded), CurrencyInfo.GetByCode(DisplayCode).Symbol, 0);
                return rounded < 0 ? $"({whole})" : whole;
            }
            return signed ? FormatCurrencyWithSign(amount) : FormatCurrency(amount);
        }

        List<string> Cells(Func<IncomeFigures, decimal> amount, Func<IncomeFigures, bool>? pending = null, bool signed = true)
        {
            var cells = columns.Select(c => pending?.Invoke(c.Figures) == true ? PendingText : Shown(amount(c.Figures), signed)).ToList();
            if (showChange)
            {
                cells.Add(columns.Any(c => pending?.Invoke(c.Figures) == true)
                    ? PendingText
                    : FormatCurrencyWithSign(amount(columns[0].Figures) - amount(columns[1].Figures)));
            }
            return cells;
        }

        bool Any(Func<IncomeFigures, bool> test) => columns.Any(c => test(c.Figures));

        static bool AssetBased(IncomeFigures income) => income.AssetsPending || income.PayrollPending;
        static bool Expenses(IncomeFigures income) => AssetBased(income) || income.BadDebtsPending;
        static bool AfterCost(IncomeFigures income) => income.CostPending;
        static bool Net(IncomeFigures income) => Expenses(income) || income.CostPending;

        List<string> headers = [.. columns.Select(c => c.Header)];
        if (showChange)
            headers.Add("Change");

        if (headers.Count > 1)
        {
            // The total of a year of months is wider than any one month.
            double[] weights = [.. headers.Select((_, i) => wholeAmounts && i == headers.Count - 1 ? 1.7 : 1)];
            var labelWidth = Math.Max(0.2, 1 - weights.Sum() * 0.18);
            data.ColumnWidthRatios = [labelWidth, .. weights.Select(w => (1 - labelWidth) * w / weights.Sum())];
        }

        // Revenue section
        data.Rows.Add(new AccountingRow
        {
            Label = t.Revenue,
            RowType = AccountingRowType.SectionHeader,
            Values = headers
        });

        foreach (var category in columns.SelectMany(c => c.Figures.RevenueByCategory.Keys).Distinct().Order())
        {
            data.Rows.Add(new AccountingRow
            {
                Label = category,
                Values = Cells(i => i.RevenueByCategory.GetValueOrDefault(category), signed: false),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (Any(i => i.Refunds != 0))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Refunds",
                Values = Cells(i => -i.Refunds),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        foreach (var method in columns.SelectMany(c => c.Figures.KeptByMethod.Keys).Distinct().Order())
        {
            data.Rows.Add(new AccountingRow
            {
                Label = $"{_translationProvider.Translate("Sales tax kept under")} {method}",
                Values = Cells(i => i.KeptByMethod.GetValueOrDefault(method), signed: false),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = t.TotalRevenue,
            Values = Cells(i => i.TotalRevenue),
            RowType = AccountingRowType.SubtotalRow
        });

        if (Any(i => i.CostOfGoods != 0 || i.CostPending))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Cost of Goods Sold",
                Values = Cells(i => -i.CostOfGoods, AfterCost),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Gross Profit",
                Values = Cells(i => i.TotalRevenue - i.CostOfGoods, AfterCost),
                RowType = AccountingRowType.SubtotalRow
            });
        }

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        // Expenses section
        data.Rows.Add(new AccountingRow
        {
            Label = t.OperatingExpenses,
            RowType = AccountingRowType.SectionHeader,
            Values = [""]
        });

        foreach (var category in columns.SelectMany(c => c.Figures.ExpenseByCategory.Keys).Distinct().Order())
        {
            data.Rows.Add(new AccountingRow
            {
                Label = category,
                Values = Cells(i => i.ExpenseByCategory.GetValueOrDefault(category), signed: false),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (Any(i => i.Wages != 0 || i.EmployerContributions != 0 || i.PayrollPending))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Wages and Salaries",
                Values = Cells(i => i.Wages, i => i.PayrollPending, signed: false),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
            data.Rows.Add(new AccountingRow
            {
                Label = "Employer Payroll Contributions",
                Values = Cells(i => i.EmployerContributions, i => i.PayrollPending, signed: false),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (Any(i => i.Depreciation != 0 || i.AssetsPending))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Depreciation",
                Values = Cells(i => i.Depreciation, AssetBased),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (Any(i => i.BadDebts != 0 || i.BadDebtsPending))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Bad Debts",
                Values = Cells(i => i.BadDebts, i => i.BadDebtsPending),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = t.TotalOperatingExpenses,
            Values = Cells(i => i.TotalExpenses, Expenses),
            RowType = AccountingRowType.SubtotalRow
        });

        if (Any(i => i.GainOnDisposal != 0))
        {
            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
            data.Rows.Add(new AccountingRow
            {
                Label = !Any(i => i.GainOnDisposal < 0) ? "Gain on Sale of Assets"
                    : !Any(i => i.GainOnDisposal > 0) ? "Loss on Sale of Assets"
                    : "Gain or Loss on Sale of Assets",
                Values = Cells(i => i.GainOnDisposal, AssetBased),
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        // Net Income
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });

        data.Rows.Add(new AccountingRow
        {
            Label = t.NetIncome,
            Values = Cells(i => i.NetIncome, Net),
            RowType = AccountingRowType.GrandTotalRow
        });

        var assetNote = companyData.Assets.Count > 0
            ? "Purchases recorded as fixed assets are not counted as expenses here. Their cost is counted as depreciation over the years they are used."
            : null;
        if (assetNote != null || note != null)
            data.Footnote = string.Join(" ", new[] { note, assetNote }.Where(n => n != null));

        return data;
    }

    private sealed record IncomeColumn(string Header, IncomeFigures Figures);

    /// <summary>The columns of amounts an Income Statement shows, and a note about them when one is needed.</summary>
    private (List<IncomeColumn> Columns, string? Note) IncomeColumns(IncomeComparison comparison)
    {
        var end = EndDateForValuation;

        if (comparison == IncomeComparison.LastYear)
        {
            if (filters.StartDate is not { } start)
                return ([new IncomeColumn("Amount", IncomeInRange())], "Choose a date range with a start date to compare it with last year.");

            // A range ending on the last day of a month is compared with all of that month, so a February keeps its 29th.
            var lastEnd = end.AddDays(1).Day == 1 ? end.AddDays(1).AddYears(-1).AddDays(-1) : end.AddYears(-1);
            var lastStart = start.Date.AddYears(-1);
            return ([new IncomeColumn("This Period", IncomeInRange()), new IncomeColumn("Last Year", IncomeBetween(lastStart, lastEnd))],
                $"Last Year is {FormatStatementDate(lastStart)} to {FormatStatementDate(lastEnd)}.");
        }

        if (comparison == IncomeComparison.ByMonth)
        {
            var earliestShown = new DateTime(end.Year, end.Month, 1).AddMonths(-11);
            var first = filters.StartDate?.Date ?? FirstRecordDate(end);
            string? note = null;
            if (first < earliestShown)
            {
                first = earliestShown;
                note = "This shows the last 12 months of the date range.";
            }
            if (first > end)
                first = end;

            var format = first.Year == end.Year ? "MMM" : "MMM yy";
            var columns = new List<IncomeColumn>();
            for (var month = new DateTime(first.Year, first.Month, 1); month <= end; month = month.AddMonths(1))
            {
                var monthEnd = month.AddMonths(1).AddDays(-1);
                columns.Add(new IncomeColumn(month.ToString(format),
                    IncomeBetween(month < first ? first : month, monthEnd > end ? end : monthEnd)));
            }
            if (columns.Count > 1)
                columns.Add(new IncomeColumn("Total", IncomeBetween(first, end)));
            return (columns, note);
        }

        return ([new IncomeColumn("Amount", IncomeInRange())], null);
    }

    /// <summary>The Income Statement's figures for another date range, in this report's currency.</summary>
    private IncomeFigures IncomeBetween(DateTime start, DateTime end) =>
        new AccountingReportDataService(companyData, new ReportFilters { StartDate = start, EndDate = end }) { _displayCode = DisplayCode, SalesTaxRules = SalesTaxRules }.IncomeInRange();

    private DateTime FirstRecordDate(DateTime fallback)
    {
        // A date before 1900 is one that was never set, as in CompanyData.GetEarliestDate.
        var dates = companyData!.Revenues.Select(r => r.Date).Concat(companyData.Expenses.Select(e => e.Date)).Where(d => d.Year >= 1900).ToList();
        return dates.Count > 0 ? dates.Min().Date : fallback;
    }

    /// <summary>Everything the Income Statement adds up for the report's range, in <see cref="DisplayCode"/>.</summary>
    private sealed record IncomeFigures(
        Dictionary<string, decimal> RevenueByCategory, decimal Refunds, decimal CostOfGoods,
        Dictionary<string, decimal> ExpenseByCategory, decimal Wages, decimal EmployerContributions,
        decimal Depreciation, decimal GainOnDisposal, bool AssetsPending, bool PayrollPending, bool CostPending,
        decimal BadDebts, bool BadDebtsPending, decimal PayRunMileage, decimal PayRunTips, Dictionary<string, decimal> KeptByMethod, decimal KeptCredit)
    {
        public decimal TotalRevenue => RevenueByCategory.Values.Sum() - Refunds + KeptByMethod.Values.Sum();
        public decimal TotalExpenses => ExpenseByCategory.Values.Sum() + Wages + EmployerContributions + Depreciation + BadDebts;
        public decimal NetIncome => TotalRevenue - CostOfGoods - TotalExpenses + GainOnDisposal;
    }

    /// <summary>The expenses the Income Statement groups by category: payroll counts from its pay runs instead, so the expenses that paid it are left out.</summary>
    private List<Expense> IncomeExpenses() => companyData!.Expenses
        .Where(e => IsInDateRange(e.Date) && !PayrollExpenseIds.Contains(e.Id))
        .ToList();

    /// <summary>Where pay-run mileage is filed, or null to file it under Uncategorized like any expense whose category is gone.</summary>
    private Category? MileageCategory() => companyData!.GetCategory(companyData.Settings.MileageCategoryId ?? "");

    /// <summary>Where pay-run card tips are filed, or null to file them under Uncategorized like any expense whose category is gone.</summary>
    private Category? TipsCategory() => companyData!.GetCategory(companyData.Settings.TipsCategoryId ?? "");

    /// <summary>The category id of a product's category, or empty when it has none.</summary>
    private string GetCategoryIdForProduct(string? productId)
    {
        var categoryId = string.IsNullOrEmpty(productId) ? null : companyData?.GetProduct(productId)?.CategoryId;
        return !string.IsNullOrEmpty(categoryId) && companyData?.GetCategory(categoryId) != null ? categoryId : "";
    }

    /// <summary>The Income Statement's figures for the report's range in <paramref name="currency"/>, or flagged as needing rates when a date's rate is missing.</summary>
    public IncomeStatementFigures IncomeStatementFiguresIn(string currency)
    {
        var empty = new Dictionary<string, decimal>();
        if (companyData == null)
            return new IncomeStatementFigures(currency, false, 0, 0, 0, false, empty, 0, 0, false, 0, false, 0, 0, false, 0, false);

        if (DisplayCurrency.Resolve(currency, DisplayCurrency.RangeDates(companyData, RangeStart, RangeEnd)) != currency)
            return new IncomeStatementFigures(currency, true, 0, 0, 0, false, empty, 0, 0, false, 0, false, 0, 0, false, 0, false);

        var service = new AccountingReportDataService(companyData, filters) { _displayCode = currency, SalesTaxRules = SalesTaxRules };
        var income = service.IncomeInRange();
        var byCategoryId = service.GroupExpensesByCategory(service.IncomeExpenses(), service.GetCategoryIdForProduct, "");
        if (income.PayRunMileage != 0m)
        {
            var mileageId = service.MileageCategory()?.Id ?? "";
            byCategoryId[mileageId] = byCategoryId.GetValueOrDefault(mileageId) + income.PayRunMileage;
        }
        if (income.PayRunTips != 0m)
        {
            var tipsId = service.TipsCategory()?.Id ?? "";
            byCategoryId[tipsId] = byCategoryId.GetValueOrDefault(tipsId) + income.PayRunTips;
        }
        return new IncomeStatementFigures(
            currency, false, income.RevenueByCategory.Values.Sum(), income.Refunds, income.CostOfGoods, income.CostPending,
            byCategoryId,
            income.Wages, income.EmployerContributions, income.PayrollPending, income.BadDebts, income.BadDebtsPending,
            income.Depreciation, income.GainOnDisposal, income.AssetsPending, income.NetIncome,
            CountWaitingForRates(currency) > 0, income.KeptByMethod.Values.Sum(), income.KeptCredit,
            income.KeptByMethod.Where(m => m.Value != 0).Select(m => m.Key).Order().ToList());
    }

    /// <summary>The Balance Sheet's figures on the report's end date in <paramref name="currency"/>, or null while a rate for a day up to then is missing.</summary>
    public BalanceSheetFigures? BalanceSheetFiguresIn(string currency)
    {
        if (companyData == null)
            return null;

        var end = EndDateForValuation;
        if (DisplayCurrency.Resolve(currency, DisplayCurrency.ReportDates(companyData, end).Where(d => d.Date <= end)) != currency)
            return null;

        var b = new AccountingReportDataService(companyData, filters) { _displayCode = currency, SalesTaxRules = SalesTaxRules }.BalancesAtEnd();
        return new BalanceSheetFigures(
            b.Cash, b.AccountsReceivable, b.InventoryValue, b.NetFixedAssets,
            b.SalesTaxPayable + b.UnregisteredSalesTax + b.PayrollOwing + b.SupplierTdsOwed + b.SalesTcsOwed, b.AccountsPayable + b.SecurityDeposits, b.Loans,
            b.CashPending || b.AssetsPending || b.SalesTaxPaidPending || b.UnregisteredTaxPending || b.PayrollPending || b.LoansPending || b.SupplierTdsPending || b.SalesTcsPending);
    }

    /// <summary>How many sales, expenses and refunds in the range can't be valued in <paramref name="currency"/> yet: their own conversion is waiting, or they are dated after today and need a rate from USD.</summary>
    public int CountWaitingForRates(string currency)
    {
        if (companyData == null)
            return 0;

        var today = DateTime.Today;
        var converts = !UsdConversion.IsUsd(currency);
        bool Waiting(bool pending, DateTime date) => pending || (converts && date.Date > today);
        return companyData.Revenues.Count(r => IsInDateRange(r.Date) && Waiting(r.IsPendingConversion, r.Date))
               + IncomeExpenses().Count(e => Waiting(e.IsPendingConversion, e.Date))
               + companyData.Payments.Count(p => p.IsRefund && !p.IsBadDebt && IsInDateRange(p.Date) && Waiting(p.IsPendingConversion, p.Date));
    }

    private IncomeFigures IncomeInRange()
    {
        var revenues = companyData!.Revenues.Where(r => IsInDateRange(r.Date)).ToList();
        var expenses = IncomeExpenses();

        // Refunds come off revenue on their own date, before tax (docs/Calculations.md §8).
        var refunds = RefundAggregator.GetRefundedPreTaxInDateRangeDisplay(
            companyData.Payments, InvoicesById, RangeStart, RangeEnd, ToDisplay);

        // A written-off invoice is an expense of its pre-tax part rather than less revenue.
        var badDebts = RefundAggregator.GetBadDebtsPreTaxInDateRangeDisplay(
            companyData.Payments, InvoicesById, RangeStart, RangeEnd, ToDisplay);

        // A pay run costs its pay without tips and the employer's contributions on its pay date, in the company's currency.
        decimal wages = 0m, employer = 0m, payRunMileage = 0m, payRunTips = 0m;
        var payrollPending = false;
        foreach (var run in PayrollBooks.RecordedRuns(companyData).Where(r => IsInDateRange(r.PayDate)))
        {
            // Card tips have their own category, cash tips never passed through the business, and benefits in kind are never paid out.
            var gross = DisplayCurrency.FromNative(run.TotalGross - run.TotalCardTips - run.TotalCashTips - run.TotalNotionalPay, GetCurrencyCode(), DisplayCode, run.PayDate.Date);
            var share = DisplayCurrency.FromNative(run.TotalEmployerShare, GetCurrencyCode(), DisplayCode, run.PayDate.Date);
            var mileage = DisplayCurrency.FromNative(run.TotalMileage, GetCurrencyCode(), DisplayCode, run.PayDate.Date);
            var tips = DisplayCurrency.FromNative(run.TotalCardTips, GetCurrencyCode(), DisplayCode, run.PayDate.Date);
            if (gross is { } g && share is { } e && mileage is { } m && tips is { } t)
            {
                wages += g;
                employer += e;
                payRunMileage += m;
                payRunTips += t;
            }
            else
            {
                payrollPending = true;
            }
        }

        var (depreciation, gainOnDisposal, assetsPending) = AssetFiguresInRange();
        var kept = SalesTaxSchemes.KeptByMethodUSD(companyData, RangeStart, RangeEnd, SalesTaxRules);

        var byCategory = GroupExpensesByCategory(expenses);
        if (payRunMileage != 0m)
        {
            var mileageName = MileageCategory()?.Name ?? "Uncategorized";
            byCategory[mileageName] = byCategory.GetValueOrDefault(mileageName) + payRunMileage;
        }
        if (payRunTips != 0m)
        {
            var tipsName = TipsCategory()?.Name ?? "Uncategorized";
            byCategory[tipsName] = byCategory.GetValueOrDefault(tipsName) + payRunTips;
        }

        return new IncomeFigures(
            GroupTransactionsByCategory(revenues), refunds,
            revenues.Sum(r => ToDisplay(CostOfGoodsAggregator.CostOfGoodsSoldUSD(r), r.Date))
                - CostOfGoodsAggregator.ReturnedCostDisplay(companyData!, RangeStart, RangeEnd, collectedOnly: false, ToDisplay),
            byCategory, wages, employer, depreciation, gainOnDisposal,
            assetsPending, payrollPending,
            // A sale waiting for its stock's cost counts none yet, so the figures that subtract cost of goods sold aren't known (Calculations.md §14).
            CostOfGoodsAggregator.IsCostOfGoodsPending(revenues), badDebts,
            RefundAggregator.AnyBadDebtWaiting(companyData.Payments, RangeStart, RangeEnd), payRunMileage, payRunTips,
            kept.ToDictionary(m => m.Key, m => m.Value.Sum(day => ToDisplay(day.Value.Kept, day.Key))),
            kept.Values.Sum(days => days.Sum(day => ToDisplay(day.Value.Credit, day.Key))));
    }

    private void AddEmptyIncomeStatement(AccountingTableData data, AccountingTerms t)
    {
        data.Rows.Add(new AccountingRow { Label = t.Revenue, RowType = AccountingRowType.SectionHeader, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.TotalRevenue, Values = [FormatCurrency(0)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.OperatingExpenses, RowType = AccountingRowType.SectionHeader, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.TotalOperatingExpenses, Values = [FormatCurrency(0)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.NetIncome, Values = [FormatCurrency(0)], RowType = AccountingRowType.GrandTotalRow });
    }

    #endregion

    #region Balance Sheet

    /// <summary>
    /// Generates Balance Sheet data showing assets, liabilities, and equity.
    /// </summary>
    private AccountingTableData GetBalanceSheetData()
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = t.BalanceSheetTitle,
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = [],
            ColumnWidthRatios = [0.65, 0.35]
        };

        if (companyData == null)
        {
            AddEmptyBalanceSheet(data, t);
            return data;
        }

        var b = BalancesAtEnd();

        data.Footnote = (b.OpeningDate is not { } openingDate
                ? "Cash is estimated from recorded transactions, starting from zero, and includes money the owner put in or took out, recorded on the Owner Money page, and money borrowed and repaid, recorded on the Loans page. Enter your opening bank balance in Edit Company to start from it instead. "
                : $"Cash is the opening bank balance on {DateFormats.Format(openingDate, companyData.Settings.Localization.DateFormat)} plus the money recorded in and out since, including money the owner put in or took out, recorded on the Owner Money page, and money borrowed and repaid, recorded on the Loans page. ")
            + "Inventory valued at each item's current unit cost (cost "
            + "history is not tracked) applied to stock levels "
            + "reconstructed as of the report date. Retained earnings are the profit to date; owner's equity "
            + "is the rest, such as what the business owned before these books.";

        // Without the opening balance's rate the cash, and every total built on it, is unknown rather than zero.
        string CashBased(decimal amount) => b.CashPending ? PendingText : FormatCurrencyWithSign(amount);
        string AssetBased(decimal amount) => b.AssetsPending ? PendingText : FormatCurrencyWithSign(amount);
        string TotalBased(decimal amount) => b.CashPending || b.AssetsPending || b.PayrollPending || b.SalesTaxPaidPending || b.LoansPending ? PendingText : FormatCurrencyWithSign(amount);
        string EarningsBased(decimal amount) => b.EarningsPending ? PendingText : FormatCurrencyWithSign(amount);

        // ASSETS
        data.Rows.Add(new AccountingRow
        {
            Label = "ASSETS",
            RowType = AccountingRowType.SectionHeader,
            Values = ["Amount"]
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "Current Assets",
            RowType = AccountingRowType.SectionHeader,
            IndentLevel = 0,
            Values = [""]
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "Cash (Estimated)",
            Values = [CashBased(b.Cash)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        data.Rows.Add(new AccountingRow
        {
            Label = t.AccountsReceivable,
            Values = [FormatCurrency(b.AccountsReceivable)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        if (companyData.Inventory.Count > 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Inventory",
                Values = [FormatCurrency(b.InventoryValue)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = "Total Current Assets",
            Values = [CashBased(b.TotalCurrentAssets)],
            IndentLevel = 0,
            RowType = AccountingRowType.SubtotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        if (b.HasFixedAssets)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Fixed Assets",
                RowType = AccountingRowType.SectionHeader,
                IndentLevel = 0,
                Values = [""]
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Property and Equipment",
                Values = [AssetBased(b.FixedAssetCost)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Less Accumulated Depreciation",
                Values = [AssetBased(-b.AccumulatedDepreciation)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Total Fixed Assets",
                Values = [AssetBased(b.NetFixedAssets)],
                IndentLevel = 0,
                RowType = AccountingRowType.SubtotalRow
            });

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

            data.Footnote += " Fixed assets are shown at cost less the depreciation booked so far.";
        }

        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL ASSETS",
            Values = [TotalBased(b.TotalAssets)],
            RowType = AccountingRowType.TotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        // LIABILITIES
        data.Rows.Add(new AccountingRow
        {
            Label = "LIABILITIES",
            RowType = AccountingRowType.SectionHeader,
            Values = [""]
        });

        data.Rows.Add(new AccountingRow
        {
            Label = t.AccountsPayable,
            Values = [FormatCurrency(b.AccountsPayable)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        if (b.SalesTaxPayable != 0 || b.SalesTaxPaidPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = t.TaxPayableLabel,
                Values = [b.SalesTaxPaidPending ? PendingText : FormatCurrencyWithSign(b.SalesTaxPayable)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (b.UnregisteredSalesTax != 0 || b.UnregisteredTaxPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = _translationProvider.Translate("Tax collected for places you're not registered in"),
                Values = [b.UnregisteredTaxPending ? PendingText : FormatCurrencyWithSign(b.UnregisteredSalesTax)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (b.SecurityDeposits != 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Security Deposits",
                Values = [FormatCurrency(b.SecurityDeposits)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (b.PayrollOwing != 0 || b.PayrollPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Payroll Remittances Owing",
                Values = [b.PayrollPending ? PendingText : FormatCurrencyWithSign(b.PayrollOwing)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (Math.Round(b.SupplierTdsOwed, 2) != 0 || b.SupplierTdsPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "TDS Payable",
                Values = [b.SupplierTdsPending ? PendingText : FormatCurrencyWithSign(b.SupplierTdsOwed)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (Math.Round(b.SalesTcsOwed, 2) != 0 || b.SalesTcsPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "TCS Payable",
                Values = [b.SalesTcsPending ? PendingText : FormatCurrencyWithSign(b.SalesTcsOwed)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (b.Loans != 0 || b.LoansPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Loans",
                Values = [b.LoansPending ? PendingText : FormatCurrencyWithSign(b.Loans)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL LIABILITIES",
            Values = [b.PayrollPending || b.SalesTaxPaidPending || b.UnregisteredTaxPending || b.LoansPending || b.SupplierTdsPending || b.SalesTcsPending ? PendingText : FormatCurrencyWithSign(b.TotalLiabilities)],
            RowType = AccountingRowType.TotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        // EQUITY
        data.Rows.Add(new AccountingRow
        {
            Label = "EQUITY",
            RowType = AccountingRowType.SectionHeader,
            Values = [""]
        });

        if (b.OpeningDate != null)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Opening Balance",
                Values = [CashBased(b.OpeningCash)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (b.OwnerContributions != 0 || b.OwnerDraws != 0 || b.OwnerMoneyPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Owner Contributions",
                Values = [b.OwnerMoneyPending ? PendingText : FormatCurrencyWithSign(b.OwnerContributions)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Owner Draws",
                Values = [b.OwnerMoneyPending ? PendingText : FormatCurrencyWithSign(-b.OwnerDraws)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = "Owner's Equity",
            Values = [b.EarningsPending ? PendingText : TotalBased(b.OwnersEquity)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "Retained Earnings",
            Values = [EarningsBased(b.RetainedEarnings)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL EQUITY",
            Values = [TotalBased(b.TotalEquity)],
            RowType = AccountingRowType.TotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        // TOTAL LIABILITIES & EQUITY
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });

        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL LIABILITIES & EQUITY",
            Values = [TotalBased(b.TotalLiabilities + b.TotalEquity)],
            RowType = AccountingRowType.GrandTotalRow
        });

        return data;
    }

    /// <summary>What the Balance Sheet lists on the report's end date, in <see cref="DisplayCode"/>.</summary>
    private sealed record BalanceFigures(
        DateTime? OpeningDate, decimal OpeningCash, decimal Cash, bool CashPending,
        decimal OwnerContributions, decimal OwnerDraws, bool OwnerMoneyPending,
        decimal AccountsReceivable, decimal InventoryValue,
        bool HasFixedAssets, decimal FixedAssetCost, decimal AccumulatedDepreciation, bool AssetsPending,
        decimal AccountsPayable, decimal SalesTaxPayable, bool SalesTaxPaidPending, decimal UnregisteredSalesTax, bool UnregisteredTaxPending,
        decimal SecurityDeposits, decimal PayrollOwing, bool PayrollPending,
        decimal Loans, bool LoansPending,
        decimal SupplierTdsOwed, bool SupplierTdsPending,
        decimal SalesTcsOwed, bool SalesTcsPending,
        decimal RetainedEarnings, bool EarningsPending)
    {
        public decimal TotalCurrentAssets => Cash + AccountsReceivable + InventoryValue;
        public decimal NetFixedAssets => FixedAssetCost - AccumulatedDepreciation;
        public decimal TotalAssets => TotalCurrentAssets + NetFixedAssets;
        public decimal TotalLiabilities => AccountsPayable + SalesTaxPayable + UnregisteredSalesTax + SecurityDeposits + PayrollOwing + Loans + SupplierTdsOwed + SalesTcsOwed;
        public decimal TotalEquity => TotalAssets - TotalLiabilities;

        /// <summary>What is left after everything else, such as assets owned before these books.</summary>
        public decimal OwnersEquity => TotalEquity - OpeningCash - RetainedEarnings - OwnerContributions + OwnerDraws;
    }

    private BalanceFigures BalancesAtEnd()
    {
        // An opening balance dated after the report has not happened yet as far as the report is concerned.
        var opening = companyData!.Settings.OpeningBalance is { } ob && IsOnOrBeforeEndDate(ob.Date) ? ob : null;
        decimal? openingConverted = opening == null
            ? 0m
            : DisplayCurrency.FromNative(opening.Amount, opening.Currency, DisplayCode, opening.Date.Date);
        var cashPending = openingConverted == null;
        var openingCash = openingConverted ?? 0m;

        // The opening balance already includes everything before its date, so only what moved on or after it is added.
        var cashFrom = opening?.Date.Date ?? DateTime.MinValue;

        // Cash = Revenue (Paid, no invoice) + Payments - Expenses, all filtered by date. Uses post-tax (total) amounts because cash includes tax collected/paid.
        var cashFromRevenue = companyData.Revenues
            .Where(r => RevenueAggregator.IsCollected(r)
                        && string.IsNullOrEmpty(r.InvoiceId)
                        && r.Date >= cashFrom
                        && IsOnOrBeforeEndDate(r.Date))
            .Sum(r => ToDisplay(r.EffectiveTotalUSD, r.Date));

        // Everything except revenue-linked, which is already counted by its own Revenue row.
        var cashFromPayments = companyData.Payments
            .Where(p => string.IsNullOrEmpty(p.RevenueId) && !p.IsCreditNote && p.Date >= cashFrom && IsOnOrBeforeEndDate(p.Date))
            .Sum(p => ToDisplay(p.EffectiveAmountUSD, p.Date));

        // A bill leaves the bank on the day it is paid, not the day it arrived.
        var cashPaidForExpenses = ExpenseAggregator.SumCashPaidDisplay(companyData.Expenses, cashFrom, RangeEnd, ToDisplay);

        var (cashFromAssetSales, salesPending) = AssetSaleProceeds(cashFrom, RangeEnd);
        cashPending |= salesPending;

        // Sales tax paid with a return leaves the bank too, though it is no expense (docs/Calculations.md §17).
        var (salesTaxPaidSinceOpening, salesTaxPending) = SalesTaxPeriods.PaidBetween(companyData, cashFrom, RangeEnd, DisplayCode);
        cashPending |= salesTaxPending;

        // Money the owner put in or took out moves cash without being income or an expense (docs/Calculations.md §18).
        var (ownerContributions, ownerDraws, ownerMoneyPending) = OwnerMoneyTotals.Between(companyData, cashFrom, RangeEnd, DisplayCode);
        cashPending |= ownerMoneyPending;

        // Borrowing adds cash and the principal repaid takes it off; the interest is already in the expenses (docs/Calculations.md §19).
        var (borrowed, principalRepaid, loanCashPending) = LoanBalances.CashBetween(companyData, cashFrom, RangeEnd, DisplayCode);
        cashPending |= loanCashPending;

        // TDS kept back from a supplier's bill stays in the bank until it is paid to the government.
        var (tdsDeposited, tdsDepositPending) = SupplierTdsDeposited(cashFrom, RangeEnd);
        cashPending |= tdsDepositPending;
        cashPaidForExpenses -= SupplierTdsWithheldOnPaidBills(cashFrom, RangeEnd);

        // TCS comes in with the customer's payment and leaves when it is paid to the government.
        var (tcsDeposited, tcsDepositPending) = SalesTcsDeposited(cashFrom, RangeEnd);
        cashPending |= tcsDepositPending;

        var cash = openingCash + cashFromRevenue + cashFromPayments - cashPaidForExpenses + cashFromAssetSales - salesTaxPaidSinceOpening
                   + ownerContributions - ownerDraws + borrowed - principalRepaid - tdsDeposited - tcsDeposited;

        // Accounts Receivable = what was still owed at the end date, each balance converted at the
        // invoice's issue date, plus the sales with no invoice not yet marked paid.
        var accountsReceivable = GetReceivablesAsOfEndDate()
            .Sum(r => ToDisplay(r.BalanceUSD, r.Invoice.IssueDate))
            + UnpaidSalesOwedAtEndDate();

        // Inventory valued at current unit cost, using stock levels reconstructed as of the report end date. See docs/Calculations.md §10.
        var inventoryValue = ToDisplay(
            InventoryValuationService.TotalValueAsOf(companyData, EndDateForValuation),
            EndDateForValuation);

        // Fixed assets stay at what they cost, converted at their purchase date, less the depreciation booked so far.
        var heldAssets = companyData.Assets.Where(a => AssetDepreciation.IsHeldOn(a, EndDateForValuation)).ToList();
        decimal fixedAssetCost = 0m, accumulatedDepreciation = 0m;
        var assetsPending = false;
        foreach (var asset in heldAssets)
        {
            var cost = AssetToDisplay(asset, asset.Cost);
            var accumulated = AssetToDisplay(asset, AssetDepreciation.AccumulatedAsOf(asset, EndDateForValuation));
            if (cost is { } costShown && accumulated is { } accumulatedShown)
            {
                fixedAssetCost += costShown;
                accumulatedDepreciation += accumulatedShown;
            }
            else
            {
                assetsPending = true;
            }
        }
        // Accounts Payable = what sent purchase orders had not yet received or been billed for by the
        // end date, each converted at the order date. A draft has not been sent, so nothing is owed on it.
        var accountsPayable = companyData.PurchaseOrders
            .Sum(po => ToDisplay(PurchaseOrderPayable.OwedUSD(companyData, po, EndDateForValuation), po.OrderDate));

        // Plus the bills received by the end date and not paid by then, each at its own date's rate.
        accountsPayable += companyData.Expenses
            .Where(e => e.IsOwedOn(EndDateForValuation))
            .Sum(e => ToDisplay(OwedToSupplierUSD(e), e.Date));

        var (salesTaxPayable, salesTaxPaidPending) = SalesTaxPayableAtEnd();
        var (unregisteredTax, unregisteredTaxPending) = UnregisteredTaxAtEnd();

        // A security deposit is not earned (docs/Calculations.md §4), but the invoice total carrying it is cash or receivables from the day it is issued.
        var paymentsToDate = companyData.Payments.Where(p => IsOnOrBeforeEndDate(p.Date)).ToList();
        var revenuesToDate = companyData.Revenues.Where(r => IsOnOrBeforeEndDate(r.Date)).ToList();
        var securityDeposits = companyData.Invoices
            .Where(i => i.SecurityDeposit > 0 && i.Total > 0
                        && i.Status != InvoiceStatus.Cancelled
                        && i.Status != InvoiceStatus.Draft
                        && IsOnOrBeforeEndDate(i.IssueDate))
            .Sum(i => ToDisplay(
                SecurityDeposits.StillHeld(i, paymentsToDate, revenuesToDate) * i.EffectiveTotalUSD / i.Total,
                i.IssueDate));

        // What pay runs withheld and the employer added, until an expense records paying it to the agency.
        decimal payrollOwing = 0m;
        var payrollPending = false;
        foreach (var (amount, payDate) in PayrollBooks.OwingAsOf(companyData, EndDateForValuation))
        {
            if (DisplayCurrency.FromNative(amount, GetCurrencyCode(), DisplayCode, payDate.Date) is { } owing)
                payrollOwing += owing;
            else
                payrollPending = true;
        }

        var (loans, loansPending) = LoanBalances.OwedAt(companyData, RangeEnd, DisplayCode);

        var tdsTaken = SupplierTdsBook.Bills(companyData)
            .Where(e => IsOnOrBeforeEndDate(e.Date))
            .Sum(e => ToDisplay(e.EffectiveTotalUSD - OwedToSupplierUSD(e), e.Date));
        var (tdsPaid, tdsPaidPending) = SupplierTdsDeposited(DateTime.MinValue, RangeEnd);

        var tcsCollected = SalesTcsBook.Sales(companyData)
            .Where(i => IsOnOrBeforeEndDate(i.IssueDate))
            .Sum(i => ToDisplay(SalesTcs.Collected(i, i.EffectiveTotalUSD), i.IssueDate));
        var (tcsPaid, tcsPaidPending) = SalesTcsDeposited(DateTime.MinValue, RangeEnd);

        // Retained earnings are the profit to date, as the Income Statement counts it from the first record to the end date.
        var earnings = new AccountingReportDataService(companyData, new ReportFilters { EndDate = filters.EndDate }) { SalesTaxRules = SalesTaxRules }.IncomeInRange();
        var retainedEarnings = earnings.NetIncome;
        var earningsPending = earnings.AssetsPending || earnings.PayrollPending || earnings.CostPending || earnings.BadDebtsPending;

        return new BalanceFigures(
            opening?.Date, openingCash, cash, cashPending,
            ownerContributions, ownerDraws, ownerMoneyPending,
            accountsReceivable, inventoryValue,
            heldAssets.Count > 0, fixedAssetCost, accumulatedDepreciation, assetsPending,
            accountsPayable, salesTaxPayable, salesTaxPaidPending, unregisteredTax, unregisteredTaxPending,
            securityDeposits, payrollOwing, payrollPending,
            loans, loansPending,
            tdsTaken - tdsPaid, tdsPaidPending,
            tcsCollected - tcsPaid, tcsPaidPending,
            retainedEarnings, earningsPending);
    }

    /// <summary>What a bill owes the supplier, in USD: its total less the TDS kept back for the government.</summary>
    private static decimal OwedToSupplierUSD(Expense expense) => expense.EffectiveTotalUSD - SupplierTdsBook.Withheld(expense, expense.EffectiveTotalUSD);

    /// <summary>The TDS kept back from the bills paid between the dates, which never left the bank with them.</summary>
    private decimal SupplierTdsWithheldOnPaidBills(DateTime from, DateTime to) =>
        SupplierTdsBook.Bills(companyData!)
            .Where(e => e.CashDate is { } paid && paid >= from && paid <= to)
            .Sum(e => ToDisplay(e.EffectiveTotalUSD - OwedToSupplierUSD(e), e.Date));

    /// <summary>The supplier TDS paid to the government between the dates, each payment at its own day's rate.</summary>
    private (decimal Paid, bool Pending) SupplierTdsDeposited(DateTime from, DateTime to) =>
        RupeeDeposits(SupplierTdsBook.DepositsBetween(companyData!, from, to));

    /// <summary>The TCS paid to the government between the dates, each payment at its own day's rate.</summary>
    private (decimal Paid, bool Pending) SalesTcsDeposited(DateTime from, DateTime to) =>
        RupeeDeposits(SalesTcsBook.DepositsBetween(companyData!, from, to));

    private (decimal Paid, bool Pending) RupeeDeposits(IEnumerable<SupplierTdsDeposit> deposits)
    {
        decimal paid = 0m;
        var pending = false;
        foreach (var deposit in deposits)
        {
            if (DisplayCurrency.FromNative(deposit.Tax, SupplierTds.Rupees, DisplayCode, deposit.PaidOn.Date) is { } shown)
                paid += shown;
            else
                pending = true;
        }
        return (paid, pending);
    }

    /// <summary>Sales tax still owed on the end date: what each registration owes to then less returns paid, or with no registrations the tax collected less refunded and claimed back (docs/Calculations.md §17).</summary>
    private (decimal Payable, bool Pending) SalesTaxPayableAtEnd()
    {
        if (SalesTaxRegistrations.Of(companyData!).Count > 0)
        {
            var (periods, _) = RegisteredLiabilityPeriods(EndDateForValuation);
            return (periods.Sum(p => p.Owed - (p.Paid ?? 0m)), periods.Any(p => p.Paid == null));
        }

        var taxCollected = companyData!.Revenues
            .Where(r => IsOnOrBeforeEndDate(r.Date))
            .Sum(r => ToDisplay(r.EffectiveTaxAmountUSD, r.Date));
        var taxRefunded = RefundAggregator.GetRefundedTaxInDateRangeDisplay(
            companyData.Payments, InvoicesById, DateTime.MinValue, RangeEnd, ToDisplay);
        var taxPaidOnExpenses = companyData.Expenses
            .Where(e => IsOnOrBeforeEndDate(e.Date))
            .Sum(e => ToDisplay(PurchaseTax.ClaimableUSD(e, Rule), e.Date));
        // What returns already paid is no longer owed, and nor are the fractions of a cent their periods held, since a return reports whole cents.
        var (salesTaxPaid, pending) = SalesTaxPeriods.PaidBetween(companyData, DateTime.MinValue, RangeEnd, DisplayCode);
        var filedFractions = companyData.SalesTaxFilings
            .Where(f => !f.PaidAhead && IsOnOrBeforeEndDate(f.PaidDate))
            .Select(f => new SalesTaxPeriods.Period(f.PeriodStart, f.PeriodEnd, f.DueDate))
            .Sum(p => SalesTaxPeriods.For(companyData, p, ToDisplay, toCents: false).Net - SalesTaxPeriods.For(companyData, p, ToDisplay).Net);
        return (taxCollected - taxRefunded - taxPaidOnExpenses - salesTaxPaid - filedFractions, pending);
    }

    /// <summary>Tax collected to the end date on parts owed to an agency none of the registrations files, which no return reports but the business still holds (docs/Calculations.md §17).</summary>
    private (decimal Amount, bool Pending) UnregisteredTaxAtEnd()
    {
        if (SalesTaxRegistrations.Of(companyData!).Count == 0)
            return (0m, false);

        var amounts = SalesTaxReturns.Unregistered(companyData!, new SalesTaxPeriods.Period(DateTime.MinValue, EndDateForValuation, null), DisplayCode,
            toCents: false, SalesTaxRules);
        return (amounts.Owed, amounts.Pending);
    }

    private void AddEmptyBalanceSheet(AccountingTableData data, AccountingTerms t)
    {
        data.Rows.Add(new AccountingRow { Label = "ASSETS", RowType = AccountingRowType.SectionHeader, Values = ["Amount"] });
        data.Rows.Add(new AccountingRow { Label = "Current Assets", RowType = AccountingRowType.SectionHeader, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "Cash (Estimated)", Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = t.AccountsReceivable, Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = "Total Current Assets", Values = [FormatCurrency(0)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "TOTAL ASSETS", Values = [FormatCurrency(0)], RowType = AccountingRowType.TotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "LIABILITIES", RowType = AccountingRowType.SectionHeader, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.AccountsPayable, Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = "TOTAL LIABILITIES", Values = [FormatCurrency(0)], RowType = AccountingRowType.TotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "EQUITY", RowType = AccountingRowType.SectionHeader, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "Retained Earnings", Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = "TOTAL EQUITY", Values = [FormatCurrency(0)], RowType = AccountingRowType.TotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "TOTAL LIABILITIES & EQUITY", Values = [FormatCurrency(0)], RowType = AccountingRowType.GrandTotalRow });
    }

    #endregion

    #region Cash Flow Statement

    /// <summary>
    /// Generates Cash Flow Statement data showing operating activities.
    /// </summary>
    private AccountingTableData GetCashFlowData()
    {
        var data = new AccountingTableData
        {
            Title = "Cash Flow Statement",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = [],
            ColumnWidthRatios = [0.65, 0.35]
        };

        if (companyData == null)
        {
            AddEmptyCashFlow(data);
            return data;
        }

        // Operating Activities Exclude invoice-linked revenue to avoid double counting with Payments.
        var cashFromSales = companyData.Revenues
            .Where(r => RevenueAggregator.IsCollected(r)
                        && string.IsNullOrEmpty(r.InvoiceId)
                        && IsInDateRange(r.Date))
            .Sum(r => ToDisplay(r.EffectiveTotalUSD, r.Date));

        // Everything except revenue-linked, matching cashFromSales above and the balance
        // sheet's cashFromPayments. See the note there on why this tests RevenueId.
        var cashFromInvoicePayments = companyData.Payments
            .Where(p => string.IsNullOrEmpty(p.RevenueId) && !p.IsCreditNote && IsInDateRange(p.Date))
            .Sum(p => ToDisplay(p.EffectiveAmountUSD, p.Date));

        // The share of an expense that bought a fixed asset is an investment rather than a running cost. Both count a bill on the day it was paid.
        var cashPaidForAssets = companyData.Expenses
            .Where(e => e.CashDate is { } paid && IsInDateRange(paid) && CapitalizedShares.ContainsKey(e.Id))
            .Sum(e => ToDisplay(PurchaseTax.CostUSD(e, Rule) * CapitalizedShares[e.Id], e.Date));
        var cashPaidForExpenses = ExpenseAggregator.SumCashPaidDisplay(companyData.Expenses, RangeStart, RangeEnd, ToDisplay)
                                  - cashPaidForAssets - SupplierTdsWithheldOnPaidBills(RangeStart, RangeEnd);
        var (tdsDeposited, tdsPending) = SupplierTdsDeposited(RangeStart, RangeEnd);
        var (tcsDeposited, tcsPending) = SalesTcsDeposited(RangeStart, RangeEnd);
        var (cashFromAssetSales, salesPending) = AssetSaleProceeds(RangeStart, RangeEnd);

        var (salesTaxPaidInRange, salesTaxPending) = SalesTaxPeriods.PaidBetween(companyData, RangeStart, RangeEnd, DisplayCode);
        var totalOperating = cashFromSales + cashFromInvoicePayments - cashPaidForExpenses - salesTaxPaidInRange - tdsDeposited - tcsDeposited;
        var totalInvesting = cashFromAssetSales - cashPaidForAssets;

        var (ownerIn, ownerOut, ownerPending) = OwnerMoneyTotals.Between(companyData, RangeStart, RangeEnd, DisplayCode);
        var (loanBorrowed, loanRepaid, loanPending) = LoanBalances.CashBetween(companyData, RangeStart, RangeEnd, DisplayCode);
        var totalFinancing = ownerIn - ownerOut + loanBorrowed - loanRepaid;

        var netChange = totalOperating + totalInvesting + totalFinancing;
        string SalesBased(decimal amount) => salesPending ? PendingText : FormatCurrencyWithSign(amount);
        string OwnerBased(decimal amount) => ownerPending ? PendingText : FormatCurrencyWithSign(amount);
        string LoanBased(decimal amount) => loanPending ? PendingText : FormatCurrencyWithSign(amount);
        string FinancingBased(decimal amount) => ownerPending || loanPending ? PendingText : FormatCurrencyWithSign(amount);
        var showOwnerRows = ownerIn != 0 || ownerOut != 0 || ownerPending;
        var showLoanRows = loanBorrowed != 0 || loanRepaid != 0 || loanPending;

        // Operating section
        data.Rows.Add(new AccountingRow
        {
            Label = "OPERATING ACTIVITIES",
            RowType = AccountingRowType.SectionHeader,
            Values = ["Amount"]
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "Cash from Sales",
            Values = [FormatCurrency(cashFromSales)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "Cash from Invoice Payments",
            Values = [FormatCurrency(cashFromInvoicePayments)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        data.Rows.Add(new AccountingRow
        {
            Label = "Cash Paid for Expenses",
            Values = [FormatCurrencyWithSign(-cashPaidForExpenses)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        });

        if (salesTaxPaidInRange != 0 || salesTaxPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Sales Tax Paid",
                Values = [salesTaxPending ? PendingText : FormatCurrencyWithSign(-salesTaxPaidInRange)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (tdsDeposited != 0 || tdsPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "TDS Paid to the Government",
                Values = [tdsPending ? PendingText : FormatCurrencyWithSign(-tdsDeposited)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (tcsDeposited != 0 || tcsPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "TCS Paid to the Government",
                Values = [tcsPending ? PendingText : FormatCurrencyWithSign(-tcsDeposited)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = "Net Cash from Operating Activities",
            Values = [salesTaxPending || tdsPending || tcsPending ? PendingText : FormatCurrencyWithSign(totalOperating)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        if (cashPaidForAssets != 0 || cashFromAssetSales != 0 || salesPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "INVESTING ACTIVITIES",
                RowType = AccountingRowType.SectionHeader,
                Values = [""]
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Purchase of Fixed Assets",
                Values = [FormatCurrencyWithSign(-cashPaidForAssets)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Sale of Fixed Assets",
                Values = [SalesBased(cashFromAssetSales)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });

            data.Rows.Add(new AccountingRow
            {
                Label = "Net Cash from Investing Activities",
                Values = [SalesBased(totalInvesting)],
                RowType = AccountingRowType.SubtotalRow
            });

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        }

        if (showOwnerRows || showLoanRows)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "FINANCING ACTIVITIES",
                RowType = AccountingRowType.SectionHeader,
                Values = [""]
            });

            if (showOwnerRows)
            {
                data.Rows.Add(new AccountingRow
                {
                    Label = "Owner Contributions",
                    Values = [OwnerBased(ownerIn)],
                    IndentLevel = 1,
                    RowType = AccountingRowType.DataRow
                });

                data.Rows.Add(new AccountingRow
                {
                    Label = "Owner Draws",
                    Values = [OwnerBased(-ownerOut)],
                    IndentLevel = 1,
                    RowType = AccountingRowType.DataRow
                });
            }

            if (showLoanRows)
            {
                data.Rows.Add(new AccountingRow
                {
                    Label = "Loans Received",
                    Values = [LoanBased(loanBorrowed)],
                    IndentLevel = 1,
                    RowType = AccountingRowType.DataRow
                });

                data.Rows.Add(new AccountingRow
                {
                    Label = "Loan Principal Repaid",
                    Values = [LoanBased(-loanRepaid)],
                    IndentLevel = 1,
                    RowType = AccountingRowType.DataRow
                });
            }

            data.Rows.Add(new AccountingRow
            {
                Label = "Net Cash from Financing Activities",
                Values = [FinancingBased(totalFinancing)],
                RowType = AccountingRowType.SubtotalRow
            });

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        }

        // Net change
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });

        data.Rows.Add(new AccountingRow
        {
            Label = "NET CHANGE IN CASH",
            Values = [salesTaxPending || tdsPending || tcsPending || ownerPending || loanPending ? PendingText : SalesBased(netChange)],
            RowType = AccountingRowType.GrandTotalRow
        });

        return data;
    }

    private void AddEmptyCashFlow(AccountingTableData data)
    {
        data.Rows.Add(new AccountingRow { Label = "OPERATING ACTIVITIES", RowType = AccountingRowType.SectionHeader, Values = ["Amount"] });
        data.Rows.Add(new AccountingRow { Label = "Cash from Sales", Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = "Cash from Invoice Payments", Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = "Cash Paid for Expenses", Values = [FormatCurrency(0)], IndentLevel = 1, RowType = AccountingRowType.DataRow });
        data.Rows.Add(new AccountingRow { Label = "Net Cash from Operating Activities", Values = [FormatCurrency(0)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = "NET CHANGE IN CASH", Values = [FormatCurrency(0)], RowType = AccountingRowType.GrandTotalRow });
    }

    #endregion

    #region General Ledger

    /// <summary>
    /// Generates General Ledger data showing all transactions chronologically, grouped by category.
    /// </summary>
    private AccountingTableData GetGeneralLedgerData()
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = "General Ledger",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Date", "Description", "Ref", "Debit", "Credit", "Balance"],
            ColumnWidthRatios = [0.12, 0.3, 0.14, 0.14, 0.14, 0.16]
        };

        if (companyData == null)
            return data;

        // Build a list of all ledger entries grouped by category
        var entries = new Dictionary<string, List<LedgerEntry>>();

        // Revenue transactions (credits), all amounts in USD
        foreach (var rev in companyData.Revenues.Where(r => IsInDateRange(r.Date)))
        {
            var allocation = LineAllocation.Allocate(rev, LineAllocationBasis.PreTax, ToDisplay);
            // No lines, or lines that add up to 0 (a 100% discount) post the transaction's own
            // amount, so the entry is not dropped from the ledger.
            if (allocation.IsSplit)
            {
                foreach (var (li, lineDisplay) in allocation.Shares)
                {
                    AddLedgerEntry(entries, GetCategoryNameForProduct(li.ProductId), new LedgerEntry
                    {
                        Date = rev.Date,
                        Description = li.Description.Length > 0 ? li.Description : rev.Description,
                        Reference = rev.Id,
                        Debit = 0,
                        Credit = lineDisplay
                    });
                }
            }
            else
            {
                AddLedgerEntry(entries, t.RevenueCategory, new LedgerEntry
                {
                    Date = rev.Date,
                    Description = rev.Description,
                    Reference = rev.Id,
                    Debit = 0,
                    Credit = allocation.UnallocatedUSD
                });
            }
        }

        // Expense transactions (debits), all amounts in USD
        foreach (var exp in companyData.Expenses.Where(e => IsInDateRange(e.Date)))
        {
            var payroll = PayrollExpenseIds.Contains(exp.Id);
            var allocation = LineAllocation.Allocate(exp.LineItems, ToDisplay(PurchaseTax.CostUSD(exp, Rule), exp.Date));
            if (allocation.IsSplit)
            {
                foreach (var (li, lineDisplay) in allocation.Shares)
                {
                    AddLedgerEntry(entries, payroll ? "Payroll" : GetCategoryNameForProduct(li.ProductId), new LedgerEntry
                    {
                        Date = exp.Date,
                        Description = li.Description.Length > 0 ? li.Description : exp.Description,
                        Reference = exp.Id,
                        Debit = lineDisplay,
                        Credit = 0
                    });
                }
            }
            else
            {
                AddLedgerEntry(entries, payroll ? "Payroll" : t.ExpensesCategory, new LedgerEntry
                {
                    Date = exp.Date,
                    Description = exp.Description,
                    Reference = exp.Id,
                    Debit = allocation.UnallocatedUSD,
                    Credit = 0
                });
            }
        }

        // Payments (credits to AR / debits to cash).
        foreach (var pmt in companyData.Payments.Where(p => IsInDateRange(p.Date)))
        {
            var customerName = companyData.GetCustomer(pmt.CustomerId)?.Name ?? "Unknown";
            var amount = ToDisplay(pmt.EffectiveAmountUSD, pmt.Date);
            // A credit note moves no money, so it only comes off revenue below.
            if (!pmt.IsCreditNote)
            {
                AddLedgerEntry(entries, t.PaymentsReceivedCategory, new LedgerEntry
                {
                    Date = pmt.Date,
                    Description = $"Payment from {customerName}",
                    Reference = pmt.Id,
                    Debit = pmt.IsRefund ? 0 : amount,
                    Credit = pmt.IsRefund ? -amount : 0
                });
            }

            // A refund also comes off revenue on its own date, before tax (docs/Calculations.md §8).
            if (pmt.IsBadDebt)
            {
                AddLedgerEntry(entries, "Bad Debts", new LedgerEntry
                {
                    Date = pmt.Date,
                    Description = $"Written off for {customerName}",
                    Reference = pmt.Id,
                    Debit = ToDisplay(RefundPreTaxUSD(pmt), pmt.Date),
                    Credit = 0
                });
            }
            else if (pmt.IsRefund)
            {
                AddLedgerEntry(entries, t.RevenueCategory, new LedgerEntry
                {
                    Date = pmt.Date,
                    Description = pmt.IsCreditNote ? $"Credit note for {customerName}" : $"Refund to {customerName}",
                    Reference = pmt.Id,
                    Debit = ToDisplay(RefundPreTaxUSD(pmt), pmt.Date),
                    Credit = 0
                });
            }
        }

        // Owner money is neither income nor an expense, so its two groups are kept apart from any category with the same name (docs/Calculations.md §18).
        var ownerEntries = new Dictionary<string, List<LedgerEntry>>();
        foreach (var own in companyData.OwnerMoney.Where(e => IsInDateRange(e.Date)))
        {
            var shown = DisplayCurrency.FromNative(own.Amount, own.Currency, DisplayCode, own.Date.Date);
            // Without a rate the entry's own amount only decides which column shows Pending.
            var amount = shown ?? own.Amount;
            var moneyIn = own.Direction == OwnerMoneyDirection.In;
            AddLedgerEntry(ownerEntries, moneyIn ? "Owner Contributions" : "Owner Draws", new LedgerEntry
            {
                Date = own.Date,
                Description = own.Description,
                Reference = own.Id,
                Debit = moneyIn ? 0 : amount,
                Credit = moneyIn ? amount : 0,
                Pending = shown == null
            });
        }

        // Loans are neither income nor an expense either, so they get a group of their own apart from any category called Loans (docs/Calculations.md §19).
        var loanEntries = new Dictionary<string, List<LedgerEntry>>();
        var loansById = companyData.Loans.ToDictionary(l => l.Id);
        foreach (var entry in companyData.LoanEntries.Where(e => e.Kind != LoanEntryKind.Opening && IsInDateRange(e.Date)))
        {
            if (!loansById.TryGetValue(entry.LoanId, out var loan)) continue;
            var borrowed = entry.Kind == LoanEntryKind.Borrowed;
            // An interest-only payment repays no principal, so it has nothing to list.
            if (!borrowed && entry.Principal == 0m) continue;
            var native = borrowed ? entry.Amount : entry.Principal;
            var shown = DisplayCurrency.FromNative(native, loan.Currency, DisplayCode, entry.Date.Date);
            // Without a rate the entry's own amount only decides which column shows Pending.
            var amount = shown ?? native;
            AddLedgerEntry(loanEntries, "Loans", new LedgerEntry
            {
                Date = entry.Date,
                Description = !string.IsNullOrEmpty(entry.Description)
                    ? entry.Description
                    : borrowed ? $"{_translationProvider.Translate("Borrowed")} - {loan.Name}" : $"{_translationProvider.Translate("Payment")} - {loan.Name}",
                Reference = entry.Id,
                Debit = borrowed ? 0 : amount,
                Credit = borrowed ? amount : 0,
                Pending = shown == null
            });
        }

        // Render grouped entries
        foreach (var group in entries.OrderBy(g => g.Key).Concat(ownerEntries.OrderBy(g => g.Key)).Concat(loanEntries))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = group.Key.ToUpperInvariant(),
                RowType = AccountingRowType.SectionHeader,
                Values = ["", "", "", "", ""]
            });

            var sortedEntries = group.Value.OrderBy(e => e.Date).ToList();
            var runningBalance = 0m;
            var balancePending = false;

            foreach (var entry in sortedEntries)
            {
                // A negative debit, such as a supplier credit, is a credit, so each entry shows on the side its net amount falls.
                var net = entry.Debit - entry.Credit;
                runningBalance += net;
                balancePending |= entry.Pending;

                data.Rows.Add(new AccountingRow
                {
                    Label = entry.Date.ToString(Data.DateFormats.Short),
                    Values =
                    [
                        entry.Description,
                        entry.Reference,
                        net > 0 ? (entry.Pending ? PendingText : FormatCurrency(net)) : "",
                        net < 0 ? (entry.Pending ? PendingText : FormatCurrency(-net)) : "",
                        balancePending ? PendingText : FormatCurrencyWithSign(runningBalance)
                    ],
                    RowType = AccountingRowType.DataRow
                });
            }

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = ["", "", "", "", ""] });
        }

        return data;
    }

    /// <summary>
    /// Helper to add a ledger entry to the grouped dictionary.
    /// </summary>
    private static void AddLedgerEntry(Dictionary<string, List<LedgerEntry>> entries, string category, LedgerEntry entry)
    {
        if (!entries.ContainsKey(category))
            entries[category] = [];
        entries[category].Add(entry);
    }

    /// <summary>
    /// Internal record for building general ledger data.
    /// </summary>
    private class LedgerEntry
    {
        public DateTime Date { get; init; }
        public string Description { get; init; } = "";
        public string Reference { get; init; } = "";
        public decimal Debit { get; init; }
        public decimal Credit { get; init; }

        /// <summary>Whether the amount is waiting for an exchange rate.</summary>
        public bool Pending { get; init; }
    }

    #endregion

    #region Sales by Product

    /// <summary>
    /// Generates Sales by Product data: units, gross revenue, and average sale
    /// price per product, ranked by revenue. Uses accrual basis (all invoiced
    /// revenue) to match the other formal reports. See docs/Calculations.md §13.
    /// </summary>
    private AccountingTableData GetProductSalesData()
    {
        var data = new AccountingTableData
        {
            Title = "Sales by Product",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Product", "Units", "Revenue", "Avg price"],
            ColumnWidthRatios = [0.42, 0.16, 0.22, 0.20]
        };

        if (companyData == null)
            return data;

        // ToDisplay converts each line item at its transaction's own date (Calculations.md Rule 4), so the returned USD figures are already in DisplayCode.
        var products = ProductSalesService.GetProductSales(
            companyData,
            RangeStart,
            RangeEnd,
            cashBasis: false,
            toDisplay: ToDisplay);

        if (products.Count == 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "No product sales in this period",
                RowType = AccountingRowType.DataRow,
                Values = ["", "", ""]
            });
            return data;
        }

        foreach (var p in products)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = p.ProductName,
                Values =
                [
                    FormatUnits(p.UnitsSold),
                    FormatCurrency(p.RevenueUSD),
                    FormatCurrency(p.AvgSalePriceUSD)
                ],
                RowType = AccountingRowType.DataRow
            });
        }

        var totalUnits = products.Sum(p => p.UnitsSold);
        var totalRevenue = products.Sum(p => p.RevenueUSD);
        var overallAvg = totalUnits > 0 ? totalRevenue / totalUnits : 0;

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values =
            [
                FormatUnits(totalUnits),
                FormatCurrency(totalRevenue),
                FormatCurrency(overallAvg)
            ],
            RowType = AccountingRowType.GrandTotalRow
        });

        data.Footnote = "Revenue includes the tax charged on each sale.";
        return data;
    }

    private static string FormatUnits(decimal units) => units.ToString("0.##");

    #endregion

    #region Accounts Receivable Aging

    /// <summary>
    /// Generates Accounts Receivable Aging data showing outstanding invoices grouped by customer and aging bucket.
    /// </summary>
    private AccountingTableData GetARAgingData()
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = t.ARAgingTitle,
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = [t.CustomerColumn, "Current", "1-30 Days", "31-60 Days", "61-90 Days", "90+ Days", "Total"],
            ColumnWidthRatios = [0.25, 0.125, 0.125, 0.125, 0.125, 0.125, 0.125]
        };

        if (companyData == null)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "TOTAL",
                Values = [FormatCurrency(0), FormatCurrency(0), FormatCurrency(0), FormatCurrency(0), FormatCurrency(0), FormatCurrency(0)],
                RowType = AccountingRowType.TotalRow
            });
            return data;
        }

        // Age receivables "as of" the report's end date (matching the Balance Sheet), not today.
        var asOf = EndDateForValuation;

        // The same invoices and balances as the invoiced part of the Balance Sheet's Accounts Receivable.
        var byCustomer = GetReceivablesAsOfEndDate()
            .GroupBy(r => r.Invoice.CustomerId)
            .OrderBy(g => companyData.GetCustomer(g.Key)?.Name ?? "Unknown");

        var totalCurrent = 0m;
        var total1to30 = 0m;
        var total31to60 = 0m;
        var total61to90 = 0m;
        var total90Plus = 0m;
        var grandTotal = 0m;

        foreach (var group in byCustomer)
        {
            var customerName = companyData.GetCustomer(group.Key)?.Name ?? "Unknown";
            var current = 0m;
            var days1to30 = 0m;
            var days31to60 = 0m;
            var days61to90 = 0m;
            var days90Plus = 0m;

            foreach (var (invoice, balanceUSD) in group)
            {
                var daysPastDue = (asOf - invoice.DueDate.Date).Days;
                // Convert each open invoice's balance at its issue date (Calculations.md Rule 4).
                var balance = ToDisplay(balanceUSD, invoice.IssueDate);

                if (daysPastDue <= 0)
                    current += balance;
                else if (daysPastDue <= 30)
                    days1to30 += balance;
                else if (daysPastDue <= 60)
                    days31to60 += balance;
                else if (daysPastDue <= 90)
                    days61to90 += balance;
                else
                    days90Plus += balance;
            }

            var customerTotal = current + days1to30 + days31to60 + days61to90 + days90Plus;

            data.Rows.Add(new AccountingRow
            {
                Label = customerName,
                Values =
                [
                    FormatCurrency(current),
                    FormatCurrency(days1to30),
                    FormatCurrency(days31to60),
                    FormatCurrency(days61to90),
                    FormatCurrency(days90Plus),
                    FormatCurrency(customerTotal)
                ],
                RowType = AccountingRowType.DataRow
            });

            totalCurrent += current;
            total1to30 += days1to30;
            total31to60 += days31to60;
            total61to90 += days61to90;
            total90Plus += days90Plus;
            grandTotal += customerTotal;
        }

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", "", ""] });

        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values =
            [
                FormatCurrency(totalCurrent),
                FormatCurrency(total1to30),
                FormatCurrency(total31to60),
                FormatCurrency(total61to90),
                FormatCurrency(total90Plus),
                FormatCurrency(grandTotal)
            ],
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    #endregion

    #region Accounts Payable Aging

    /// <summary>
    /// The bills still owed on the report's end date, by supplier and by how far past due, adding up to
    /// the bills in the Balance Sheet's Accounts Payable. Purchase orders not yet received are left out:
    /// they are owed on delivery, so they have no due date to age by.
    /// </summary>
    private AccountingTableData GetAPAgingData()
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = t.APAgingTitle,
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Supplier", "Current", "1-30 Days", "31-60 Days", "61-90 Days", "90+ Days", "Total"],
            ColumnWidthRatios = [0.25, 0.125, 0.125, 0.125, 0.125, 0.125, 0.125]
        };

        var asOf = EndDateForValuation;
        var bySupplier = (companyData?.Expenses ?? [])
            .Where(e => e.IsOwedOn(asOf))
            .GroupBy(e => e.SupplierId ?? "")
            .Select(g => (Name: BillSupplierName(g.Key), Known: !string.IsNullOrEmpty(g.Key) && companyData!.GetSupplier(g.Key) != null, Bills: g.ToList()))
            .OrderBy(s => s.Known ? 0 : 1)
            .ThenBy(s => s.Name)
            .ToList();

        var totals = new decimal[6];
        foreach (var supplier in bySupplier)
        {
            var buckets = new decimal[6];
            foreach (var bill in supplier.Bills)
            {
                var daysPastDue = (asOf.Date - bill.DueDate!.Value.Date).Days;
                var bucket = daysPastDue <= 0 ? 0 : daysPastDue <= 30 ? 1 : daysPastDue <= 60 ? 2 : daysPastDue <= 90 ? 3 : 4;
                // Converted at the bill's own date, as the Balance Sheet does (Calculations.md Rule 4).
                var owed = ToDisplay(OwedToSupplierUSD(bill), bill.Date);
                buckets[bucket] += owed;
                buckets[5] += owed;
            }

            for (var i = 0; i < 6; i++)
                totals[i] += buckets[i];

            data.Rows.Add(new AccountingRow
            {
                Label = supplier.Name,
                Values = buckets.Select(FormatCurrency).ToList(),
                RowType = AccountingRowType.DataRow
            });
        }

        if (bySupplier.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No unpaid bills", Values = ["", "", "", "", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values = totals.Select(FormatCurrency).ToList(),
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    private string BillSupplierName(string supplierId) =>
        string.IsNullOrEmpty(supplierId)
            ? "(Bills with no supplier)"
            : companyData?.GetSupplier(supplierId)?.Name ?? "(Supplier no longer on file)";

    #endregion

    #region Trial Balance

    /// <summary>
    /// Every account with its debit or credit balance: the Balance Sheet's accounts on the end date, and the
    /// Income Statement's for the date range. The profit from before the range sits in Retained Earnings at
    /// Start of Period. Owner's Equity is worked out last, as on the Balance Sheet, so the columns always agree.
    /// </summary>
    private AccountingTableData GetTrialBalanceData()
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = "Trial Balance",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Account", "Debit", "Credit"],
            ColumnWidthRatios = [0.5, 0.25, 0.25]
        };

        decimal debits = 0m, credits = 0m;
        var anyPending = false;

        void Section(string title, params (string Label, decimal Amount, bool Pending)[] accounts)
        {
            var shown = accounts.Where(a => a.Pending || Math.Round(a.Amount, 2, MidpointRounding.AwayFromZero) != 0).ToList();
            if (shown.Count == 0)
                return;

            data.Rows.Add(new AccountingRow { Label = title, RowType = AccountingRowType.SectionHeader, Values = ["", ""] });
            foreach (var (label, amount, pending) in shown)
            {
                anyPending |= pending;
                if (amount >= 0) debits += amount;
                else credits -= amount;

                // A positive balance is a debit and a negative one a credit, so an overdrawn bank account lands on the credit side.
                var text = pending ? PendingText : FormatCurrency(Math.Abs(amount));
                data.Rows.Add(new AccountingRow
                {
                    Label = label,
                    IndentLevel = 1,
                    Values = amount >= 0 ? [text, ""] : ["", text]
                });
            }
        }

        if (companyData != null)
        {
            var b = BalancesAtEnd();
            var income = IncomeInRange();
            var incomePending = income.AssetsPending || income.PayrollPending || income.CostPending || income.BadDebtsPending;
            var equityPending = b.CashPending || b.AssetsPending || b.PayrollPending || b.SalesTaxPaidPending || b.UnregisteredTaxPending || b.LoansPending || b.SupplierTdsPending || b.SalesTcsPending
                                || b.EarningsPending || incomePending;

            Section("ASSETS",
                ("Cash (Estimated)", b.Cash, b.CashPending),
                (t.AccountsReceivable, b.AccountsReceivable, false),
                ("Inventory", b.InventoryValue, false),
                ("Property and Equipment", b.FixedAssetCost, b.AssetsPending),
                ("Accumulated Depreciation", -b.AccumulatedDepreciation, b.AssetsPending));

            Section("LIABILITIES",
                (t.AccountsPayable, -b.AccountsPayable, false),
                (t.TaxPayableLabel, -b.SalesTaxPayable, b.SalesTaxPaidPending),
                (_translationProvider.Translate("Tax collected for places you're not registered in"), -b.UnregisteredSalesTax, b.UnregisteredTaxPending),
                ("Security Deposits", -b.SecurityDeposits, false),
                ("Payroll Remittances Owing", -b.PayrollOwing, b.PayrollPending),
                ("TDS Payable", -b.SupplierTdsOwed, b.SupplierTdsPending),
                ("TCS Payable", -b.SalesTcsOwed, b.SalesTcsPending),
                ("Loans", -b.Loans, b.LoansPending));

            Section("EQUITY",
                ("Opening Balance", -b.OpeningCash, b.CashPending),
                ("Owner Contributions", -b.OwnerContributions, b.OwnerMoneyPending),
                ("Owner Draws", b.OwnerDraws, b.OwnerMoneyPending),
                ("Owner's Equity", -b.OwnersEquity, equityPending),
                ("Retained Earnings at Start of Period", income.NetIncome - b.RetainedEarnings, b.EarningsPending || incomePending));

            Section(t.Revenue,
            [
                .. income.RevenueByCategory.OrderBy(k => k.Key).Select(k => (k.Key, -k.Value, false)),
                ("Refunds", income.Refunds, false)
            ]);

            Section(t.OperatingExpenses,
            [
                ("Cost of Goods Sold", income.CostOfGoods, income.CostPending),
                .. income.ExpenseByCategory.OrderBy(k => k.Key).Select(k => (k.Key, k.Value, false)),
                ("Wages and Salaries", income.Wages, income.PayrollPending),
                ("Employer Payroll Contributions", income.EmployerContributions, income.PayrollPending),
                ("Depreciation", income.Depreciation, income.AssetsPending),
                ("Bad Debts", income.BadDebts, income.BadDebtsPending),
                (income.GainOnDisposal > 0 ? "Gain on Sale of Assets" : "Loss on Sale of Assets", -income.GainOnDisposal, income.AssetsPending)
            ]);

            data.Footnote = "Argo Books works these balances out from your records. Owner's Equity is the amount left over, so the two columns always agree and do not prove the records are complete.";
        }

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values = anyPending ? [PendingText, PendingText] : [FormatCurrency(debits), FormatCurrency(credits)],
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    #endregion

    #region Inventory Valuation

    /// <summary>
    /// Each item in stock on the report's end date and what it is worth, adding up to the Balance Sheet's
    /// Inventory. See docs/Calculations.md §10.
    /// </summary>
    private AccountingTableData GetInventoryValuationData()
    {
        var asOf = EndDateForValuation;
        var data = new AccountingTableData
        {
            Title = "Inventory Valuation",
            Subtitle = $"As of {FormatStatementDate(asOf)} · {GetCurrencySubtitle()}",
            ColumnHeaders = ["Item", "SKU", "Location", "On Hand", "Unit Cost", "Value"],
            ColumnWidthRatios = [0.3, 0.14, 0.18, 0.1, 0.14, 0.14],
            Footnote = "Valued at each item's current unit cost, since cost history is not tracked."
        };

        var items = companyData == null
            ? []
            : InventoryValuationService.ItemsAsOf(companyData, asOf)
                .Where(i => i.Quantity != 0)
                .Select(i => (Name: companyData.GetProduct(i.Item.ProductId)?.Name ?? "(Product no longer on file)", Stock: i))
                .OrderBy(i => i.Name)
                .ToList();

        foreach (var (name, stock) in items)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = name,
                Values =
                [
                    stock.Item.Sku,
                    companyData!.GetLocation(stock.Item.LocationId)?.Name ?? "",
                    stock.Quantity.ToString("0.##"),
                    FormatCurrency(ToDisplay(stock.Item.UnitCost, asOf)),
                    FormatCurrencyWithSign(ToDisplay(stock.Value, asOf))
                ],
                RowType = AccountingRowType.DataRow
            });
        }

        if (items.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No stock on this date", Values = ["", "", "", "", ""] });

        var total = companyData == null ? 0m : ToDisplay(InventoryValuationService.TotalValueAsOf(companyData, asOf), asOf);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values = ["", "", "", "", FormatCurrencyWithSign(total)],
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    #endregion

    #region Open Invoices

    /// <summary>Each invoice still owed on the report's end date, oldest due first, adding up to the Accounts Receivable Aging total and the invoiced part of the Balance Sheet's Accounts Receivable.</summary>
    private AccountingTableData GetOpenInvoicesData()
    {
        var t = GetAccountingTerms();
        var asOf = EndDateForValuation;
        var data = new AccountingTableData
        {
            Title = "Open Invoices",
            Subtitle = $"As of {FormatStatementDate(asOf)} · {GetCurrencySubtitle()}",
            ColumnHeaders = ["Invoice", t.CustomerColumn, "Issued", "Due", "Days Overdue", "Total", "Balance"],
            ColumnWidthRatios = [0.15, 0.21, 0.13, 0.13, 0.1, 0.14, 0.14]
        };

        var open = companyData == null
            ? []
            : GetReceivablesAsOfEndDate().OrderBy(r => r.Invoice.DueDate).ThenBy(r => r.Invoice.IssueDate).ToList();

        decimal totalInvoiced = 0m, totalOwed = 0m;
        foreach (var (invoice, balanceUSD) in open)
        {
            // Converted at the issue date, as the Balance Sheet does (Calculations.md Rule 4).
            var total = ToDisplay(invoice.EffectiveTotalUSD, invoice.IssueDate);
            var balance = ToDisplay(balanceUSD, invoice.IssueDate);
            totalInvoiced += total;
            totalOwed += balance;

            data.Rows.Add(new AccountingRow
            {
                Label = string.IsNullOrEmpty(invoice.InvoiceNumber) ? invoice.Id : invoice.InvoiceNumber,
                Values =
                [
                    companyData!.GetCustomer(invoice.CustomerId)?.Name ?? "Unknown",
                    FormatStatementDate(invoice.IssueDate),
                    FormatStatementDate(invoice.DueDate),
                    Math.Max(0, (asOf - invoice.DueDate.Date).Days).ToString(),
                    FormatCurrency(total),
                    FormatCurrency(balance)
                ],
                RowType = AccountingRowType.DataRow
            });
        }

        if (open.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No open invoices", Values = ["", "", "", "", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values = ["", "", "", "", FormatCurrency(totalInvoiced), FormatCurrency(totalOwed)],
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    #endregion

    #region Unpaid Bills

    /// <summary>
    /// Each bill still owed on the report's end date, oldest due first, adding up to the total of the
    /// Accounts Payable Aging report.
    /// </summary>
    private AccountingTableData GetUnpaidBillsData()
    {
        var asOf = EndDateForValuation;
        var data = new AccountingTableData
        {
            Title = "Unpaid Bills",
            Subtitle = $"As of {FormatStatementDate(asOf)} · {GetCurrencySubtitle()}",
            ColumnHeaders = ["Bill", "Supplier", "Bill Date", "Due", "Days Overdue", "Amount"],
            ColumnWidthRatios = [0.17, 0.27, 0.14, 0.14, 0.12, 0.16],
            Footnote = "Purchase orders not yet received are left out, because they have no due date until they arrive."
        };

        var bills = (companyData?.Expenses ?? [])
            .Where(e => e.IsOwedOn(asOf))
            .OrderBy(e => e.DueDate)
            .ThenBy(e => e.Date)
            .ToList();

        var total = 0m;
        foreach (var bill in bills)
        {
            // Converted at the bill's own date, as the Balance Sheet does (Calculations.md Rule 4).
            var owed = ToDisplay(OwedToSupplierUSD(bill), bill.Date);
            total += owed;

            data.Rows.Add(new AccountingRow
            {
                Label = bill.Id,
                Values =
                [
                    BillSupplierName(bill.SupplierId ?? ""),
                    FormatStatementDate(bill.Date),
                    FormatStatementDate(bill.DueDate!.Value),
                    Math.Max(0, (asOf - bill.DueDate.Value.Date).Days).ToString(),
                    FormatCurrency(owed)
                ],
                RowType = AccountingRowType.DataRow
            });
        }

        if (bills.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No unpaid bills", Values = ["", "", "", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values = ["", "", "", "", FormatCurrency(total)],
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    #endregion

    #region Sales Tax Liability

    /// <summary>Each filing period's owed and paid to the end date, earlier periods brought forward as one line, so the total is the Balance Sheet's payable (docs/Calculations.md §17).</summary>
    private AccountingTableData GetSalesTaxLiabilityData()
    {
        var data = new AccountingTableData
        {
            Title = GetAccountingTerms().TaxPayableLabel.Replace(" Payable", " Liability"),
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Period", "Due", "Collected", "Claimed Back", "Owed", "Paid", "Balance"],
            ColumnWidthRatios = [0.2, 0.14, 0.14, 0.14, 0.13, 0.12, 0.13]
        };

        var periods = new List<LiabilityPeriod>();
        decimal broughtForward = 0m;
        var broughtForwardPending = false;

        if (companyData != null)
        {
            var end = EndDateForValuation;
            var chosen = companyData.Settings.Company.SalesTaxFrequency;
            var registered = SalesTaxRegistrations.Of(companyData).Count > 0;
            var (all, waitingForRate) = registered ? RegisteredLiabilityPeriods(end) : CompanyWideLiabilityPeriods(end, chosen ?? SalesTaxFrequency.Quarterly);

            foreach (var period in all)
            {
                if (filters.StartDate is { } start && period.End.Date < start.Date)
                {
                    broughtForward += period.Owed - (period.Paid ?? 0m);
                    broughtForwardPending |= period.Paid == null;
                    continue;
                }

                periods.Add(period);
            }

            var notes = new[]
            {
                !registered && chosen == null ? "Shown by quarter. Choose how often you file on the Sales Tax page to match your returns." : null,
                waitingForRate ? "Some transactions are waiting for an exchange rate and are not counted until it arrives." : null
            };
            if (notes.Any(n => n != null))
                data.Footnote = string.Join(" ", notes.Where(n => n != null));
        }

        if (broughtForward != 0 || broughtForwardPending)
            data.Rows.Add(new AccountingRow { Label = "Brought forward", Values = ["", "", "", "", "", broughtForwardPending ? PendingText : FormatCurrencyWithSign(broughtForward)] });

        foreach (var period in periods)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = period.Name,
                Values =
                [
                    period.Due is { } due ? FormatStatementDate(due) : "",
                    FormatCurrencyWithSign(period.Collected),
                    FormatCurrencyWithSign(period.ClaimedBack),
                    FormatCurrencyWithSign(period.Owed),
                    period.Paid is { } paid ? FormatCurrencyWithSign(paid) : PendingText,
                    period.Paid is { } left ? FormatCurrencyWithSign(period.Owed - left) : PendingText
                ],
                RowType = AccountingRowType.DataRow
            });
        }

        // No return reports tax owed where the business isn't registered, so it is a line of its own, as on the Balance Sheet.
        var (unregistered, unregisteredPending) = companyData == null ? (0m, false) : UnregisteredTaxAtEnd();
        if (unregistered != 0 || unregisteredPending)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = _translationProvider.Translate("Tax collected for places you're not registered in"),
                Values = ["", "", "", "", "", unregisteredPending ? PendingText : FormatCurrencyWithSign(unregistered)],
                RowType = AccountingRowType.DataRow
            });
        }

        if (periods.Count == 0 && broughtForward == 0 && !broughtForwardPending && unregistered == 0 && !unregisteredPending)
            data.Rows.Add(new AccountingRow { Label = "No sales tax in this period", Values = ["", "", "", "", "", ""] });

        var pendingTotal = broughtForwardPending || unregisteredPending || periods.Any(p => p.Paid == null);
        string Total(decimal amount) => pendingTotal ? PendingText : FormatCurrencyWithSign(amount);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "TOTAL",
            Values =
            [
                "",
                Total(periods.Sum(p => p.Collected)),
                Total(periods.Sum(p => p.ClaimedBack)),
                Total(periods.Sum(p => p.Owed)),
                Total(periods.Sum(p => p.Paid ?? 0m)),
                Total(broughtForward + unregistered + periods.Sum(p => p.Owed - (p.Paid ?? 0m)))
            ],
            RowType = AccountingRowType.TotalRow
        });

        return data;
    }

    /// <summary>A period in the Sales Tax Liability report in the display currency: one registration's, or one return filed for several; Paid is null while its rate is missing.</summary>
    private sealed record LiabilityPeriod(string Name, DateTime Start, DateTime End, DateTime? Due, decimal Collected, decimal ClaimedBack, decimal Owed, decimal? Paid);

    /// <summary>The company's periods up to <paramref name="end"/> as one return at <paramref name="frequency"/>, for a company with no registrations yet.</summary>
    private (List<LiabilityPeriod> Periods, bool WaitingForRate) CompanyWideLiabilityPeriods(DateTime end, SalesTaxFrequency frequency)
    {
        var periods = new List<LiabilityPeriod>();
        var waitingForRate = false;
        // A return paid after the end date has not happened yet as far as the report is concerned.
        var filings = companyData!.SalesTaxFilings.Where(f => !f.PaidAhead && f.PaidDate.Date <= end).ToList();
        var standIn = SalesTaxPeriods.CompanyWide(companyData, frequency, SalesTaxRules);
        foreach (var row in SalesTaxPeriods.RowsBetween(companyData, standIn, FirstRecordDate(end), end, filings, SalesTaxRules))
        {
            var period = row.Filing == null && row.Period.End > end ? row.Period with { End = end } : row.Period;
            // A filed period reports whole cents and an open one keeps its fractions, as the Balance Sheet counts them.
            var amounts = SalesTaxPeriods.For(companyData, period, ToDisplay, toCents: row.Filing != null);
            var paid = row.Filing is { } filing
                ? DisplayCurrency.FromNative(filing.Amount, filing.Currency, DisplayCode, filing.PaidDate.Date)
                : 0m;
            waitingForRate |= SalesTaxPeriods.IsWaitingForRate(companyData, period);
            periods.Add(new LiabilityPeriod(SalesTaxPeriods.NameOf(period, row.Frequency), period.Start, period.End, period.DueDate,
                amounts.Collected - amounts.Refunded, amounts.ClaimedBack, amounts.Net, paid));
        }
        return (periods.OrderBy(p => p.Start).ToList(), waitingForRate);
    }

    /// <summary>Each registration's periods to <paramref name="end"/> in the display currency, each return paid by then once and owing what each of its registrations owes.</summary>
    private (List<LiabilityPeriod> Periods, bool WaitingForRate) RegisteredLiabilityPeriods(DateTime end)
    {
        var registrations = SalesTaxRegistrations.Of(companyData!);
        var dates = companyData!.Revenues.Select(r => r.Date).Concat(companyData.Expenses.Select(e => e.Date)).Concat(companyData.Payments.Select(p => p.Date))
            .Where(d => d.Year >= 1900).ToList();
        var from = dates.Count > 0 ? dates.Min().Date : end;
        var byKey = new Dictionary<string, LiabilityPeriod>();
        var waitingForRate = false;
        var withoutParts = SalesTaxReturns.WithoutPartsTaker(companyData, SalesTaxRules);

        foreach (var reg in registrations)
        {
            var filings = SalesTaxPeriods.FilingsOf(companyData, reg).Where(f => f.PaidDate.Date <= end).ToList();
            var paidAhead = companyData.SalesTaxFilings.Where(f => f.PaidAhead && f.PaidDate.Date <= end && f.RegistrationIds.Contains(reg.Id)).ToList();
            foreach (var row in SalesTaxPeriods.RowsBetween(companyData, reg, from, end, filings, SalesTaxRules))
            {
                var period = row.Filing == null && row.Period.End > end ? row.Period with { End = end } : row.Period;
                // A filed period reports whole cents and an open one keeps its fractions, as the Balance Sheet counts them.
                var amounts = SalesTaxReturns.For(companyData, reg, period, toCents: row.Filing != null, SalesTaxRules, DisplayCode);
                waitingForRate |= amounts.Pending;
                var loose = SalesTaxReturns.TaxWithoutParts(companyData, reg, period, withoutParts, ToDisplay, SalesTaxRules, toCents: row.Filing != null, InvoicesById);
                waitingForRate |= loose.Pending;
                var (looseCollected, looseClaimed) = (loose.Collected - loose.Refunded, loose.ClaimedBack);
                var collected = amounts.Parts.Sum(p => p.Collected - p.Refunded) + looseCollected;
                // Tax taken back on lost goods comes off what was claimed, so the columns still add up to what is owed.
                var claimed = amounts.Parts.Sum(p => p.ClaimedBack - p.Reversed) + looseClaimed;
                var owed = amounts.Owed + looseCollected - looseClaimed;

                var key = row.Filing?.Id ?? $"{reg.Id}|{period.Start:yyyy-MM-dd}";
                if (byKey.TryGetValue(key, out var shared))
                {
                    byKey[key] = shared with { Collected = shared.Collected + collected, ClaimedBack = shared.ClaimedBack + claimed, Owed = shared.Owed + owed };
                    continue;
                }

                var paid = row.Filing is { } filing
                    ? DisplayCurrency.FromNative(filing.Amount, filing.Currency, DisplayCode, filing.PaidDate.Date)
                    : 0m;
                foreach (var ahead in paidAhead.Where(f => f.PeriodStart.Date >= row.Period.Start && f.PeriodEnd.Date <= row.Period.End))
                    paid += DisplayCurrency.FromNative(ahead.Amount, ahead.Currency, DisplayCode, ahead.PaidDate.Date);
                var name = SalesTaxPeriods.NameOf(period, row.Frequency);
                if (registrations.Count > 1 && (row.Filing == null || SalesTaxPeriods.RegistrationsOf(companyData, row.Filing)?.Count == 1))
                    name = $"{SalesTaxRegistrations.AgencyName(companyData, reg.AgencyId, SalesTaxRules)} {name}";
                byKey[key] = new LiabilityPeriod(name, period.Start, period.End, period.DueDate, collected, claimed, owed, paid);
            }
        }

        return (byKey.Values.OrderBy(p => p.Start).ThenBy(p => p.Name, StringComparer.Ordinal).ToList(), waitingForRate);
    }

    #endregion

    #region Customer Statement

    /// <summary>One of the customer's invoices, with its total and each payment on it in the display currency.</summary>
    private sealed record StatementInvoice(Invoice Invoice, decimal Total, List<StatementPayment> Payments)
    {
        public decimal PaidOnOrBefore(DateTime date) => Payments.Where(p => p.Date.Date <= date.Date).Sum(p => p.Amount);

        public decimal PaidBefore(DateTime date) => Payments.Where(p => p.Date.Date < date.Date).Sum(p => p.Amount);
    }

    /// <summary>A payment on a statement invoice. DateKnown is false for a paid amount imported without its payments.</summary>
    private sealed record StatementPayment(DateTime Date, decimal Amount, bool DateKnown, bool IsCreditNote = false, bool IsBadDebt = false);

    /// <summary>A statement for one customer: what they owe today, or what was invoiced and paid between the dates.</summary>
    private AccountingTableData GetCustomerStatementData()
    {
        var customer = companyData != null && !string.IsNullOrEmpty(filters.CustomerId)
            ? companyData.GetCustomer(filters.CustomerId)
            : null;

        if (customer == null)
        {
            return new AccountingTableData
            {
                Title = "Customer Statement",
                Subtitle = "Choose a customer in Report Settings",
                ColumnHeaders = ["Invoice", "Balance Due"],
                ColumnWidthRatios = [0.7, 0.3],
                Rows = [new AccountingRow { Label = "Amount due", Values = [FormatCurrency(0)], RowType = AccountingRowType.TotalRow }]
            };
        }

        var title = string.IsNullOrWhiteSpace(customer.CompanyName) || customer.CompanyName == customer.Name
            ? $"Statement for {customer.Name}"
            : $"Statement for {customer.Name}, {customer.CompanyName}";
        var invoices = GetStatementInvoices(customer.Id);

        return filters.StatementShowsActivity
            ? GetStatementActivityData(title, invoices)
            : GetStatementOpenInvoicesData(title, invoices);
    }

    /// <summary>The customer's issued invoices, with payments converted at the invoice's date so a paid invoice comes to exactly zero.</summary>
    private List<StatementInvoice> GetStatementInvoices(string customerId)
    {
        var paymentsByInvoice = companyData!.Payments
            .Where(p => ((!p.IsRefund && p.Amount > 0) || p.IsCreditNote) && !string.IsNullOrEmpty(p.InvoiceId))
            .ToLookup(p => p.InvoiceId);

        var result = new List<StatementInvoice>();
        foreach (var invoice in companyData.Invoices.Where(i => i.CustomerId == customerId
                                                                && i.Status != InvoiceStatus.Cancelled
                                                                && i.Status != InvoiceStatus.Draft))
        {
            var total = Math.Round(ToDisplay(invoice.EffectiveTotalUSD, invoice.IssueDate), 2, MidpointRounding.AwayFromZero);
            var payments = new List<StatementPayment>();
            var remaining = total;

            var recorded = paymentsByInvoice[invoice.Id].OrderBy(p => p.Date).ToList();
            if (recorded.Count == 0)
            {
                var paid = invoice.Status == InvoiceStatus.Paid
                    ? total
                    : total - Math.Round(ToDisplay(invoice.EffectiveBalanceUSD, invoice.IssueDate), 2, MidpointRounding.AwayFromZero);
                if (paid > 0)
                    payments.Add(new StatementPayment(invoice.IssueDate, Math.Min(paid, total), false));
            }

            foreach (var payment in recorded)
            {
                if (remaining <= 0)
                    break;

                var amount = invoice.Total > 0 && string.Equals(payment.OriginalCurrency, invoice.OriginalCurrency, StringComparison.OrdinalIgnoreCase)
                    ? total * Math.Abs(payment.Amount) / invoice.Total
                    : ToDisplay(Math.Abs(payment.EffectiveAmountUSD), invoice.IssueDate);
                amount = Math.Min(Math.Round(amount, 2, MidpointRounding.AwayFromZero), remaining);
                remaining -= amount;

                // A payment taken before the invoice was issued is shown on the issue date, so it never lands outside the invoice's own period.
                var date = payment.Date.Date < invoice.IssueDate.Date ? invoice.IssueDate : payment.Date;
                payments.Add(new StatementPayment(date, amount, true, payment.IsCreditNote, payment.IsBadDebt));
            }

            result.Add(new StatementInvoice(invoice, total, payments));
        }
        return result;
    }

    private string FormatStatementDate(DateTime date) =>
        DateFormats.Format(date, companyData?.Settings.Localization.DateFormat);

    /// <summary>The invoices the customer still owes today, oldest due first.</summary>
    private AccountingTableData GetStatementOpenInvoicesData(string title, List<StatementInvoice> invoices)
    {
        var today = DateTime.Today;
        var data = new AccountingTableData
        {
            Title = title,
            Subtitle = $"Unpaid invoices as of {FormatStatementDate(today)} · {GetCurrencySubtitle()}",
            ColumnHeaders = ["Invoice", "Issued", "Due", "Amount", "Paid", "Balance Due"],
            ColumnWidthRatios = [0.2, 0.16, 0.16, 0.16, 0.16, 0.16]
        };

        var open = invoices
            .Where(i => i.Invoice.IssueDate.Date <= today)
            .Select(i => (Item: i, Paid: i.PaidOnOrBefore(today)))
            .Where(x => x.Item.Total - x.Paid > 0)
            .OrderBy(x => x.Item.Invoice.DueDate)
            .ThenBy(x => x.Item.Invoice.IssueDate)
            .ToList();

        var amountDue = 0m;
        var overdue = 0m;
        foreach (var (item, paid) in open)
        {
            var balance = item.Total - paid;
            var isOverdue = item.Invoice.DueDate.Date < today;
            amountDue += balance;
            if (isOverdue)
                overdue += balance;

            data.Rows.Add(new AccountingRow
            {
                Label = isOverdue ? $"{item.Invoice.InvoiceNumber}, overdue" : item.Invoice.InvoiceNumber,
                Values =
                [
                    FormatStatementDate(item.Invoice.IssueDate),
                    FormatStatementDate(item.Invoice.DueDate),
                    FormatCurrency(item.Total),
                    paid > 0 ? FormatCurrency(paid) : "",
                    FormatCurrency(balance)
                ]
            });
        }

        if (open.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No unpaid invoices", Values = ["", "", "", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", ""] });
        if (overdue > 0 && overdue < amountDue)
            data.Rows.Add(new AccountingRow { Label = "Overdue", Values = ["", "", "", "", FormatCurrency(overdue)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { Label = "Amount due", Values = ["", "", "", "", FormatCurrency(amountDue)], RowType = AccountingRowType.TotalRow });

        if (open.Any(x => x.Paid > 0))
            data.Footnote = "Paid is what has already been received on each invoice.";
        return data;
    }

    /// <summary>What was invoiced and paid between the dates, ending with what has been paid since so an old statement does not read as still owed.</summary>
    private AccountingTableData GetStatementActivityData(string title, List<StatementInvoice> invoices)
    {
        var today = DateTime.Today;
        var start = (filters.StartDate ?? invoices.Select(i => i.Invoice.IssueDate).DefaultIfEmpty(today).Min()).Date;
        var end = (filters.EndDate ?? today).Date;
        if (end > today)
            end = today;
        if (start > end)
            start = end;

        var data = new AccountingTableData
        {
            Title = title,
            Subtitle = $"Account activity from {FormatStatementDate(start)} to {FormatStatementDate(end)} · {GetCurrencySubtitle()}",
            ColumnHeaders = ["Details", "Date", "Charges", "Payments", "Balance"],
            ColumnWidthRatios = [0.36, 0.16, 0.16, 0.16, 0.16]
        };

        var forward = invoices
            .Where(i => i.Invoice.IssueDate.Date < start)
            .Sum(i => i.Total - i.PaidBefore(start));

        var entries = new List<(DateTime Date, int Order, string Details, decimal Charge, decimal Payment)>();
        foreach (var item in invoices)
        {
            var number = item.Invoice.InvoiceNumber;
            if (item.Invoice.IssueDate.Date >= start && item.Invoice.IssueDate.Date <= end)
            {
                var paidInFullToday = item.PaidOnOrBefore(today) >= item.Total;
                var writtenOff = item.Payments.Any(p => p.IsBadDebt && p.Date.Date <= today);
                entries.Add((item.Invoice.IssueDate, 0,
                    !paidInFullToday ? $"Invoice {number}"
                    : writtenOff ? $"Invoice {number} (written off)"
                    : $"Invoice {number} (now paid)",
                    item.Total, 0m));
            }

            foreach (var payment in item.Payments.Where(p => p.Date.Date >= start && p.Date.Date <= end))
                entries.Add((payment.Date, 1,
                    payment.IsBadDebt ? $"Written off for {number}"
                    : payment.IsCreditNote ? $"Credit note for {number}"
                    : payment.DateKnown ? $"Payment for {number}" : $"Payment for {number} (date not recorded)",
                    0m, payment.Amount));
        }

        data.Rows.Add(new AccountingRow
        {
            Label = $"Balance before {FormatStatementDate(start)}",
            Values = ["", "", "", FormatCurrency(forward)]
        });

        var balance = forward;
        var charges = 0m;
        var paymentsInPeriod = 0m;
        foreach (var entry in entries.OrderBy(e => e.Date.Date).ThenBy(e => e.Order))
        {
            balance += entry.Charge - entry.Payment;
            charges += entry.Charge;
            paymentsInPeriod += entry.Payment;
            data.Rows.Add(new AccountingRow
            {
                Label = entry.Details,
                Values =
                [
                    FormatStatementDate(entry.Date),
                    entry.Charge > 0 ? FormatCurrency(entry.Charge) : "",
                    entry.Payment > 0 ? FormatCurrency(entry.Payment) : "",
                    FormatCurrency(balance)
                ]
            });
        }

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", ""] });
        data.Rows.Add(new AccountingRow { Label = "Invoiced in this period", Values = ["", FormatCurrency(charges), "", ""], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { Label = "Paid in this period", Values = ["", "", FormatCurrency(paymentsInPeriod), ""], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { Label = $"Balance due on {FormatStatementDate(end)}", Values = ["", "", "", FormatCurrency(balance)], RowType = AccountingRowType.TotalRow });

        var paidSince = invoices
            .Where(i => i.Invoice.IssueDate.Date <= end)
            .Sum(i => i.PaidOnOrBefore(today) - i.PaidOnOrBefore(end));
        if (paidSince > 0)
        {
            data.Rows.Add(new AccountingRow { Label = $"Paid since {FormatStatementDate(end)}", Values = ["", "", FormatCurrency(paidSince), ""] });
            data.Rows.Add(new AccountingRow
            {
                Label = $"Still owed from this statement on {FormatStatementDate(today)}",
                Values = ["", "", "", FormatCurrency(balance - paidSince)],
                RowType = AccountingRowType.GrandTotalRow
            });
        }

        data.Footnote = $"This statement covers {FormatStatementDate(start)} to {FormatStatementDate(end)} only. Invoices from other dates are not listed.";
        return data;
    }

    #endregion

    #region Sales by Customer and Expenses by Supplier

    /// <summary>Each customer's sales before tax in the period, less refunds, adding up to the Income Statement's revenue.</summary>
    private AccountingTableData GetSalesByCustomerData()
    {
        if (companyData != null && !string.IsNullOrEmpty(filters.CustomerId) && companyData.GetCustomer(filters.CustomerId) is { } customer)
            return GetCustomerSalesDetailData(customer);

        var data = new AccountingTableData
        {
            Title = "Sales by Customer",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Customer", "Sales", "Refunds", "Net Sales", "Share"],
            ColumnWidthRatios = [0.36, 0.16, 0.16, 0.16, 0.16]
        };

        var (sales, refunds) = SalesAndRefundsByCustomer();

        // Sales without a customer on file go last, so their row reads as the rest rather than as a customer called that.
        var rows = sales.Keys.Union(refunds.Keys)
            .Select(id => (Name: CustomerName(id, "(Sales with no customer)"), Known: IsKnownCustomer(id),
                Sales: sales.GetValueOrDefault(id), Refunds: refunds.GetValueOrDefault(id)))
            .Select(c => (c.Name, c.Known, c.Sales, c.Refunds, Net: c.Sales - c.Refunds))
            .OrderBy(c => c.Known ? 0 : 1)
            .ThenByDescending(c => c.Net)
            .ThenBy(c => c.Name)
            .ToList();

        var totalNet = rows.Sum(c => c.Net);
        foreach (var c in rows)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = c.Name,
                Values =
                [
                    FormatCurrency(c.Sales),
                    c.Refunds != 0 ? FormatCurrencyWithSign(-c.Refunds) : "",
                    FormatCurrencyWithSign(c.Net),
                    totalNet > 0 ? $"{c.Net / totalNet * 100:0.0}%" : ""
                ]
            });
        }

        if (rows.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No sales in this period", Values = ["", "", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values =
            [
                FormatCurrency(rows.Sum(c => c.Sales)),
                FormatCurrencyWithSign(-rows.Sum(c => c.Refunds)),
                FormatCurrencyWithSign(totalNet),
                totalNet > 0 ? "100.0%" : ""
            ],
            RowType = AccountingRowType.TotalRow
        });

        data.Footnote = "Sales are before tax, the same figures the Income Statement's revenue adds up.";
        return data;
    }

    /// <summary>Each customer's sales before tax in the period and the refunds given back to them, keyed by customer id with "" for none.</summary>
    private (Dictionary<string, decimal> Sales, Dictionary<string, decimal> Refunds) SalesAndRefundsByCustomer()
    {
        var sales = new Dictionary<string, decimal>();
        var refunds = new Dictionary<string, decimal>();
        if (companyData == null)
            return (sales, refunds);

        foreach (var revenue in companyData.Revenues.Where(r => IsInDateRange(r.Date)))
        {
            var key = revenue.CustomerId ?? "";
            sales[key] = sales.GetValueOrDefault(key) + ToDisplay(revenue.EffectiveSubtotalUSD, revenue.Date);
        }

        foreach (var refund in companyData.Payments.Where(p => p.IsRefund && !p.IsBadDebt && p.Date >= RangeStart && p.Date <= RangeEnd))
        {
            var key = RefundCustomerId(refund);
            refunds[key] = refunds.GetValueOrDefault(key) + ToDisplay(RefundPreTaxUSD(refund), refund.Date);
        }
        return (sales, refunds);
    }

    /// <summary>The Sales by Customer report's net sales for the range in <paramref name="currency"/>, or flagged as needing rates when a date's rate is missing.</summary>
    public CustomerSalesFigures SalesByCustomerIn(string currency)
    {
        if (companyData == null)
            return new CustomerSalesFigures(currency, false, new Dictionary<string, decimal>(), 0);

        var inRange = companyData.Revenues.Where(r => IsInDateRange(r.Date)).ToList();
        if (DisplayCurrency.Resolve(currency, DisplayCurrency.RangeDates(companyData, RangeStart, RangeEnd)) != currency)
            return new CustomerSalesFigures(currency, true, new Dictionary<string, decimal>(), inRange.Count);

        var service = new AccountingReportDataService(companyData, filters) { _displayCode = currency, SalesTaxRules = SalesTaxRules };
        var (sales, refunds) = service.SalesAndRefundsByCustomer();
        var net = sales.Keys.Union(refunds.Keys).ToDictionary(id => id, id => sales.GetValueOrDefault(id) - refunds.GetValueOrDefault(id));
        return new CustomerSalesFigures(currency, false, net, inRange.Count(r => r.IsPendingConversion));
    }

    /// <summary>Each sale to one customer in the period and each refund given back to them, adding up to their row on the summary.</summary>
    private AccountingTableData GetCustomerSalesDetailData(Customer customer)
    {
        var data = new AccountingTableData
        {
            Title = string.IsNullOrWhiteSpace(customer.CompanyName) || customer.CompanyName == customer.Name
                ? $"Sales to {customer.Name}"
                : $"Sales to {customer.Name}, {customer.CompanyName}",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Date", "Description", "Ref", "Before Tax", "Tax", "Total"],
            ColumnWidthRatios = [0.13, 0.33, 0.14, 0.13, 0.13, 0.14]
        };

        var entries = new List<(DateTime Date, int Order, string Description, string Reference, decimal BeforeTax, decimal Total)>();
        foreach (var revenue in companyData!.Revenues.Where(r => r.CustomerId == customer.Id && IsInDateRange(r.Date)))
        {
            var description = revenue.Description.Length > 0
                ? revenue.Description
                : string.Join(", ", revenue.LineItems.Select(li => li.Description).Where(d => d.Length > 0));
            entries.Add((revenue.Date, 0, description, revenue.Id,
                ToDisplay(revenue.EffectiveSubtotalUSD, revenue.Date), ToDisplay(revenue.EffectiveTotalUSD, revenue.Date)));
        }

        foreach (var refund in companyData.Payments.Where(p => p.IsRefund && !p.IsBadDebt && p.Date >= RangeStart && p.Date <= RangeEnd
                                                               && RefundCustomerId(p) == customer.Id))
        {
            var kind = refund.IsCreditNote ? "Credit note" : "Refund";
            var description = InvoicesById.TryGetValue(refund.InvoiceId ?? "", out var invoice) ? $"{kind} for {invoice.InvoiceNumber}" : kind;
            entries.Add((refund.Date, 1, description, refund.Id,
                -ToDisplay(RefundPreTaxUSD(refund), refund.Date),
                -ToDisplay(Math.Abs(refund.EffectiveAmountUSD), refund.Date)));
        }

        foreach (var entry in entries.OrderBy(e => e.Date.Date).ThenBy(e => e.Order).ThenBy(e => e.Reference))
        {
            data.Rows.Add(new AccountingRow
            {
                Label = FormatStatementDate(entry.Date),
                Values =
                [
                    entry.Description,
                    entry.Reference,
                    FormatCurrencyWithSign(entry.BeforeTax),
                    FormatCurrencyWithSign(entry.Total - entry.BeforeTax),
                    FormatCurrencyWithSign(entry.Total)
                ]
            });
        }

        if (entries.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No sales to this customer in this period", Values = ["", "", "", "", ""] });

        var beforeTax = entries.Sum(e => e.BeforeTax);
        var total = entries.Sum(e => e.Total);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Net Sales",
            Values = ["", "", FormatCurrencyWithSign(beforeTax), FormatCurrencyWithSign(total - beforeTax), FormatCurrencyWithSign(total)],
            RowType = AccountingRowType.TotalRow
        });

        data.Footnote = "Before Tax adds up to this customer's net sales on the Sales by Customer report. Refunds come off on the day they were given.";
        return data;
    }

    // A refund with no customer of its own belongs to its invoice's customer.
    private string RefundCustomerId(Payment refund) =>
        !string.IsNullOrEmpty(refund.CustomerId)
            ? refund.CustomerId
            : InvoicesById.TryGetValue(refund.InvoiceId ?? "", out var invoice) ? invoice.CustomerId : "";

    // The brackets mark these as descriptions, so nobody takes them for a customer's name.
    private string CustomerName(string id, string noneLabel) =>
        string.IsNullOrEmpty(id) ? noneLabel : companyData?.GetCustomer(id)?.Name ?? "(Customer no longer on file)";

    private bool IsKnownCustomer(string id) => !string.IsNullOrEmpty(id) && companyData?.GetCustomer(id) != null;

    /// <summary>What was spent with each supplier in the period, before and after tax, stock bought for resale included.</summary>
    private AccountingTableData GetExpensesBySupplierData()
    {
        var data = new AccountingTableData
        {
            Title = "Expenses by Supplier",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Supplier", "Expenses", "Before Tax", "Tax", "Total"],
            ColumnWidthRatios = [0.36, 0.13, 0.17, 0.17, 0.17]
        };

        // Wages and remittances are paid to employees and the tax agencies, not to a supplier, so they get a row of their own rather than counting as missing one.
        const string payrollKey = "\0payroll";
        var wageIds = companyData == null ? [] : PayrollExpenseIds;

        var rows = (companyData?.Expenses ?? [])
            .Where(e => IsInDateRange(e.Date))
            .GroupBy(e => wageIds.Contains(e.Id) ? payrollKey : e.SupplierId ?? "")
            .Select(g => (
                Name: g.Key == payrollKey
                    ? "(Payroll)"
                    : string.IsNullOrEmpty(g.Key)
                        ? "(Expenses with no supplier)"
                        : companyData!.GetSupplier(g.Key)?.Name ?? "(Supplier no longer on file)",
                Known: g.Key != payrollKey && !string.IsNullOrEmpty(g.Key) && companyData!.GetSupplier(g.Key) != null,
                Count: g.Count(),
                BeforeTax: g.Sum(e => ToDisplay(e.EffectiveSubtotalUSD, e.Date)),
                Total: g.Sum(e => ToDisplay(e.EffectiveTotalUSD, e.Date))))
            .OrderBy(s => s.Known ? 0 : 1)
            .ThenByDescending(s => s.Total)
            .ThenBy(s => s.Name)
            .ToList();

        foreach (var s in rows)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = s.Name,
                Values = [s.Count.ToString(), FormatCurrency(s.BeforeTax), FormatCurrency(s.Total - s.BeforeTax), FormatCurrency(s.Total)]
            });
        }

        if (rows.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No expenses in this period", Values = ["", "", "", ""] });

        var beforeTax = rows.Sum(s => s.BeforeTax);
        var total = rows.Sum(s => s.Total);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values = [rows.Sum(s => s.Count).ToString(), FormatCurrency(beforeTax), FormatCurrency(total - beforeTax), FormatCurrency(total)],
            RowType = AccountingRowType.TotalRow
        });

        data.Footnote = "Includes stock bought for resale, which the Income Statement counts as cost of goods sold once it sells.";
        return data;
    }

    #endregion

    #region Payroll Summary

    /// <summary>What each employee was paid and had withheld, from the same pay runs as the Payroll Remittance, so a voided run and its reversal cancel out.</summary>
    private AccountingTableData GetPayrollSummaryData()
    {
        if (IsIndiaPayroll())
            return GetIndiaPayrollSummaryData();
        if (IsZaPayroll())
            return GetZaPayrollSummaryData();
        if (IsSgPayroll())
            return GetSgPayrollSummaryData();
        if (IsIePayroll())
            return GetIePayrollSummaryData();
        if (IsUsPayroll())
            return GetUsPayrollSummaryData();

        var data = new AccountingTableData
        {
            Title = "Payroll Summary",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Employee", "Gross Pay", "CPP/QPP", "EI/QPIP", "Income Tax", "Net Pay"],
            ColumnWidthRatios = [0.25, 0.15, 0.15, 0.15, 0.15, 0.15]
        };

        var runs = (companyData?.PayRuns ?? [])
            .Where(r => r.Status != Models.Payroll.PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .OrderBy(r => r.PayDate)
            .ToList();

        var employees = runs
            .SelectMany(r => r.Lines)
            .GroupBy(l => l.EmployeeId)
            .Select(g => (
                Name: companyData!.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.Last().EmployeeName,
                Gross: g.Sum(l => l.GrossPay),
                Pension: g.Sum(l => l.CppEmployee + l.Cpp2Employee),
                Insurance: g.Sum(l => l.EiEmployee + l.QpipEmployee),
                Tax: g.Sum(l => l.FederalTax + l.ProvincialTax),
                Net: g.Sum(l => l.NetPay),
                PensionEmployer: g.Sum(l => l.CppEmployer + l.Cpp2Employer),
                InsuranceEmployer: g.Sum(l => l.EiEmployer + l.QpipEmployer),
                HealthServicesFund: g.Sum(l => l.HsfEmployer)))
            .OrderBy(e => e.Name)
            .ToList();

        foreach (var e in employees)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = e.Name,
                Values = [FormatCurrency(e.Gross), FormatCurrency(e.Pension), FormatCurrency(e.Insurance), FormatCurrency(e.Tax), FormatCurrency(e.Net)]
            });
        }

        if (employees.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = ["", "", "", "", ""] });

        var gross = employees.Sum(e => e.Gross);
        var pensionEmployer = employees.Sum(e => e.PensionEmployer);
        var insuranceEmployer = employees.Sum(e => e.InsuranceEmployer);
        var healthServicesFund = employees.Sum(e => e.HealthServicesFund);

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values =
            [
                FormatCurrency(gross),
                FormatCurrency(employees.Sum(e => e.Pension)),
                FormatCurrency(employees.Sum(e => e.Insurance)),
                FormatCurrency(employees.Sum(e => e.Tax)),
                FormatCurrency(employees.Sum(e => e.Net))
            ],
            RowType = AccountingRowType.TotalRow
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Employer contributions",
            Values = ["", FormatCurrency(pensionEmployer), FormatCurrency(insuranceEmployer), "", ""]
        });
        if (healthServicesFund != 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = _translationProvider.Translate("Health services fund"),
                Values = [FormatCurrency(healthServicesFund), "", "", "", ""]
            });
        }
        data.Rows.Add(new AccountingRow
        {
            Label = "Total payroll cost",
            Values = [FormatCurrency(gross + pensionEmployer + insuranceEmployer + healthServicesFund), "", "", "", ""],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Footnote = runs.Count == 1 ? "From 1 pay run." : $"From {runs.Count} pay runs.";
        return data;
    }

    /// <summary>A company is on US payroll when it has set it up or any pay run line carries US figures.</summary>
    private bool IsUsPayroll() =>
        companyData?.Settings.Company.UsPayroll != null
        || (companyData?.PayRuns ?? []).Any(r => r.Lines.Any(l => l.Us != null));

    private static decimal UsEmployeeTax(Models.Payroll.PayRunLine line, Func<string, bool> code) =>
        line.Us?.Taxes.Where(t => code(t.Code)).Sum(t => t.Employee) ?? 0m;

    private AccountingTableData GetUsPayrollSummaryData()
    {
        var data = new AccountingTableData
        {
            Title = "Payroll Summary",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Employee", "Gross", "Federal income tax", "State income tax", "Local income tax", "Social Security", "Medicare", "Other", "Deductions", "Net"],
            ColumnWidthRatios = [0.19, 0.09, 0.1, 0.1, 0.1, 0.1, 0.09, 0.08, 0.08, 0.07]
        };

        var runs = (companyData?.PayRuns ?? [])
            .Where(r => r.Status != Models.Payroll.PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .OrderBy(r => r.PayDate)
            .ToList();

        var employees = runs
            .SelectMany(r => r.Lines)
            .GroupBy(l => l.EmployeeId)
            .Select(g => (
                Name: companyData!.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.Last().EmployeeName,
                Gross: g.Sum(l => l.GrossPay),
                Federal: g.Sum(l => UsEmployeeTax(l, c => c == UsTaxCodes.Federal)),
                State: g.Sum(l => UsEmployeeTax(l, c => c.StartsWith("state:", StringComparison.Ordinal))),
                Local: g.Sum(l => UsEmployeeTax(l, c => c.StartsWith("local:", StringComparison.Ordinal))),
                SocialSecurity: g.Sum(l => UsEmployeeTax(l, c => c == UsTaxCodes.SocialSecurity)),
                Medicare: g.Sum(l => UsEmployeeTax(l, c => c == UsTaxCodes.Medicare)),
                Other: g.Sum(l => UsEmployeeTax(l, c => c.StartsWith("program:", StringComparison.Ordinal) || c.StartsWith("sui:", StringComparison.Ordinal))),
                Deductions: g.Sum(l => l.Us?.Deductions.Sum(d => d.Amount) ?? 0m),
                Net: g.Sum(l => l.NetPay),
                Employer: g.Sum(l => l.Us?.EmployerShare ?? 0m)))
            .OrderBy(e => e.Name)
            .ToList();

        string[] Cells(decimal gross, decimal federal, decimal state, decimal local, decimal ss, decimal medicare, decimal other, decimal deductions, decimal net) =>
            [FormatCurrency(gross), FormatCurrency(federal), FormatCurrency(state), FormatCurrency(local), FormatCurrency(ss), FormatCurrency(medicare), FormatCurrency(other), FormatCurrency(deductions), FormatCurrency(net)];

        foreach (var e in employees)
            data.Rows.Add(new AccountingRow { Label = e.Name, Values = [.. Cells(e.Gross, e.Federal, e.State, e.Local, e.SocialSecurity, e.Medicare, e.Other, e.Deductions, e.Net)] });

        var blank = new string[9].Select(_ => "").ToList();
        if (employees.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = [.. blank] });

        var gross = employees.Sum(e => e.Gross);
        var employer = employees.Sum(e => e.Employer);

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [.. blank] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values = [.. Cells(gross, employees.Sum(e => e.Federal), employees.Sum(e => e.State), employees.Sum(e => e.Local),
                employees.Sum(e => e.SocialSecurity), employees.Sum(e => e.Medicare), employees.Sum(e => e.Other),
                employees.Sum(e => e.Deductions), employees.Sum(e => e.Net))],
            RowType = AccountingRowType.TotalRow
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Employer taxes",
            Values = [FormatCurrency(employer), .. blank.Skip(1)]
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total payroll cost",
            Values = [FormatCurrency(gross + employer), .. blank.Skip(1)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Footnote = runs.Count == 1 ? "From 1 pay run." : $"From {runs.Count} pay runs.";
        return data;
    }

    /// <summary>What each US agency and each deduction's plan is owed, one row each, from the same pay runs as the summary.</summary>
    private AccountingTableData GetUsPayrollRemittanceData()
    {
        var data = new AccountingTableData
        {
            Title = "Payroll Remittance",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Agency", "Withheld", "Employer", "Total"],
            ColumnWidthRatios = [0.46, 0.18, 0.18, 0.18]
        };

        var runs = (companyData?.PayRuns ?? [])
            .Where(r => r.Status != Models.Payroll.PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .ToList();

        var agencies = runs
            .SelectMany(r => r.Lines)
            .Where(l => l.Us != null)
            .SelectMany(l => l.Us!.Taxes)
            .GroupBy(Payroll.Us.UsRemittances.KeyOf)
            .Select(g => (
                Name: g.Key == Payroll.Us.UsRemittances.FutaAgencyId ? "IRS (FUTA)" : g.First().AgencyName,
                Withheld: g.Sum(t => t.Employee),
                Employer: g.Sum(t => t.Employer)))
            .Where(a => a.Withheld != 0m || a.Employer != 0m)
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .ToList();

        // The plans are owed what was deducted from pay, and the HSA provider the employer's contribution too, as Payroll Remittances Owing counts them.
        var plans = runs
            .SelectMany(r => r.Lines)
            .Select(l => l.Us)
            .OfType<Models.Payroll.Us.UsPayLine>()
            .SelectMany(us => us.Deductions
                .Select(d => (d.Kind, Withheld: d.Amount, Employer: 0m))
                .Append((Kind: Models.Payroll.Us.UsDeductionKind.Hsa, Withheld: 0m, Employer: us.EmployerHsa)))
            .GroupBy(p => p.Kind)
            .OrderBy(g => g.Key)
            .Select(g => (
                Name: Payroll.Us.UsRemittances.PlanName(g.Key),
                Withheld: g.Sum(p => p.Withheld),
                Employer: g.Sum(p => p.Employer)))
            .Where(p => p.Withheld != 0m || p.Employer != 0m);
        agencies.AddRange(plans);

        foreach (var a in agencies)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = a.Name,
                Values = [FormatCurrency(a.Withheld), FormatCurrency(a.Employer), FormatCurrency(a.Withheld + a.Employer)]
            });
        }

        if (agencies.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = ["", "", ""] });

        var withheld = agencies.Sum(a => a.Withheld);
        var employerTotal = agencies.Sum(a => a.Employer);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total to remit",
            Values = [FormatCurrency(withheld), FormatCurrency(employerTotal), FormatCurrency(withheld + employerTotal)],
            RowType = AccountingRowType.GrandTotalRow
        });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow { Label = $"Pay runs included: {runs.Count}", Values = ["", "", ""], RowType = AccountingRowType.DataRow });
        return data;
    }

    /// <summary>A company is on Indian payroll when its country is India or any pay run line carries Indian figures.</summary>
    private bool IsIndiaPayroll() =>
        Payroll.CraFormat.IsIndia(companyData?.Settings.Company.Country)
        || (companyData?.PayRuns ?? []).Any(r => r.Lines.Any(l => l.India != null));

    private static decimal IndiaAmount(Models.Payroll.PayRunLine line, Func<string, bool> code, bool employer = false) =>
        line.India?.Statutory.Where(s => code(s.Code)).Sum(s => employer ? s.Employer : s.Employee) ?? 0m;

    private static bool IsIndiaPf(string code) =>
        code is Payroll.India.IndiaStatutoryCodes.ProvidentFund or Payroll.India.IndiaStatutoryCodes.Pension
            or Payroll.India.IndiaStatutoryCodes.Edli or Payroll.India.IndiaStatutoryCodes.PfAdmin;

    private static bool IsIndiaPt(string code) => code.StartsWith(Payroll.India.IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal);

    private static bool IsIndiaLwf(string code) => code.StartsWith(Payroll.India.IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal);

    /// <summary>What each employee was paid and had taken off for PF, ESI, Professional Tax, the welfare fund and TDS, with the employer's shares below.</summary>
    private AccountingTableData GetIndiaPayrollSummaryData()
    {
        var data = new AccountingTableData
        {
            Title = "Payroll Summary",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Employee", "Gross", "PF", "ESI", "Professional Tax", "Labour Welfare Fund", "Income tax (TDS)", "Recoveries", "Net"],
            ColumnWidthRatios = [0.2, 0.11, 0.09, 0.08, 0.11, 0.11, 0.1, 0.09, 0.11]
        };

        var runs = (companyData?.PayRuns ?? [])
            .Where(r => r.Status != Models.Payroll.PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .OrderBy(r => r.PayDate)
            .ToList();

        var employees = runs
            .SelectMany(r => r.Lines)
            .GroupBy(l => l.EmployeeId)
            .Select(g => (
                Name: companyData!.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.Last().EmployeeName,
                Gross: g.Sum(l => l.GrossPay),
                Pf: g.Sum(l => IndiaAmount(l, IsIndiaPf)),
                Esi: g.Sum(l => IndiaAmount(l, c => c == Payroll.India.IndiaStatutoryCodes.Esi)),
                Pt: g.Sum(l => IndiaAmount(l, IsIndiaPt)),
                Lwf: g.Sum(l => IndiaAmount(l, IsIndiaLwf)),
                Tds: g.Sum(l => IndiaAmount(l, c => c == Payroll.India.IndiaStatutoryCodes.Tds)),
                Recovered: g.Sum(l => l.India?.TotalRecovered ?? 0m),
                Net: g.Sum(l => l.NetPay),
                PfEmployer: g.Sum(l => IndiaAmount(l, IsIndiaPf, employer: true)),
                EsiEmployer: g.Sum(l => IndiaAmount(l, c => c == Payroll.India.IndiaStatutoryCodes.Esi, employer: true)),
                LwfEmployer: g.Sum(l => IndiaAmount(l, IsIndiaLwf, employer: true)),
                Employer: g.Sum(l => l.India?.EmployerShare ?? 0m)))
            .OrderBy(e => e.Name)
            .ToList();

        // A final settlement keeps back advances and notice not served, which come off gross with the deductions to give net pay.
        string[] Cells(decimal gross, decimal pf, decimal esi, decimal pt, decimal lwf, decimal tds, decimal recovered, decimal net) =>
            [FormatCurrency(gross), FormatCurrency(pf), FormatCurrency(esi), FormatCurrency(pt), FormatCurrency(lwf), FormatCurrency(tds), FormatCurrency(recovered), FormatCurrency(net)];

        foreach (var e in employees)
            data.Rows.Add(new AccountingRow { Label = e.Name, Values = [.. Cells(e.Gross, e.Pf, e.Esi, e.Pt, e.Lwf, e.Tds, e.Recovered, e.Net)] });

        var blank = new string[8].Select(_ => "").ToList();
        if (employees.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = [.. blank] });

        var gross = employees.Sum(e => e.Gross);
        var employer = employees.Sum(e => e.Employer);

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [.. blank] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values = [.. Cells(gross, employees.Sum(e => e.Pf), employees.Sum(e => e.Esi), employees.Sum(e => e.Pt),
                employees.Sum(e => e.Lwf), employees.Sum(e => e.Tds), employees.Sum(e => e.Recovered), employees.Sum(e => e.Net))],
            RowType = AccountingRowType.TotalRow
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Employer contributions",
            Values = ["", FormatCurrency(employees.Sum(e => e.PfEmployer)), FormatCurrency(employees.Sum(e => e.EsiEmployer)), "",
                FormatCurrency(employees.Sum(e => e.LwfEmployer)), "", "", ""]
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total payroll cost",
            Values = [FormatCurrency(gross + employer), .. blank.Skip(1)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Footnote = runs.Count == 1 ? "From 1 pay run." : $"From {runs.Count} pay runs.";
        return data;
    }

    /// <summary>What each Indian body is owed, one row each, from the same pay runs as the summary.</summary>
    private AccountingTableData GetIndiaPayrollRemittanceData()
    {
        var data = new AccountingTableData
        {
            Title = "Payroll Remittance",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Agency", "Withheld", "Employer", "Total"],
            ColumnWidthRatios = [0.46, 0.18, 0.18, 0.18]
        };

        var runs = (companyData?.PayRuns ?? [])
            .Where(r => r.Status != Models.Payroll.PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .ToList();

        var agencies = runs
            .SelectMany(r => r.Lines)
            .Where(l => l.India != null)
            .SelectMany(l => l.India!.Statutory)
            .GroupBy(s => s.AgencyId)
            .Select(g => (
                Name: g.First().AgencyName,
                Withheld: g.Sum(s => s.Employee),
                Employer: g.Sum(s => s.Employer)))
            .Where(a => a.Withheld != 0m || a.Employer != 0m)
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .ToList();

        foreach (var a in agencies)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = a.Name,
                Values = [FormatCurrency(a.Withheld), FormatCurrency(a.Employer), FormatCurrency(a.Withheld + a.Employer)]
            });
        }

        if (agencies.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = ["", "", ""] });

        var withheld = agencies.Sum(a => a.Withheld);
        var employerTotal = agencies.Sum(a => a.Employer);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total to remit",
            Values = [FormatCurrency(withheld), FormatCurrency(employerTotal), FormatCurrency(withheld + employerTotal)],
            RowType = AccountingRowType.GrandTotalRow
        });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow { Label = $"Pay runs included: {runs.Count}", Values = ["", "", ""], RowType = AccountingRowType.DataRow });
        return data;
    }

    #endregion

    #region Rentals

    /// <summary>What is rented out today and what came back in the period, in the company's currency because rentals are recorded in it.</summary>
    private AccountingTableData GetRentalsData()
    {
        var currency = GetCurrencyCode();
        string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, currency);

        var data = new AccountingTableData
        {
            Title = "Rentals",
            Subtitle = $"Amounts in {currency}",
            ColumnHeaders = ["Rental", "Customer", "Due / Returned", "Earned", "Deposit Held"],
            ColumnWidthRatios = [0.3, 0.22, 0.16, 0.16, 0.16]
        };

        var today = DateTime.Today;
        var rentals = companyData?.Rentals ?? [];

        string Items(Models.Rentals.RentalRecord rental) => string.Join(", ", rental.EffectiveLineItems()
            .Select(li => li.Quantity > 1
                ? $"{RentalBookings.ItemName(companyData, li.RentalItemId)} x{li.Quantity}"
                : RentalBookings.ItemName(companyData, li.RentalItemId)));

        decimal Kept(Models.Rentals.RentalRecord rental) =>
            Math.Max(0m, rental.SecurityDeposit - (rental.DepositRefunded ?? rental.SecurityDeposit));

        decimal Held(Models.Rentals.RentalRecord rental) => rental.Status switch
        {
            RentalStatus.Active or RentalStatus.Overdue => rental.SecurityDeposit,
            RentalStatus.Returned when RentalBookings.DepositRefundPending(companyData, rental) => rental.DepositRefunded ?? 0m,
            _ => 0m
        };

        var outNow = rentals
            .Where(r => r.Status is RentalStatus.Active or RentalStatus.Overdue)
            .OrderBy(r => r.DueDate)
            .ToList();

        data.Rows.Add(new AccountingRow { Label = $"RENTED OUT ON {FormatStatementDate(today).ToUpperInvariant()}", RowType = AccountingRowType.SectionHeader, Values = ["", "", "", ""] });
        foreach (var rental in outNow)
        {
            var due = FormatStatementDate(rental.DueDate);
            data.Rows.Add(new AccountingRow
            {
                Label = Items(rental),
                IndentLevel = 1,
                Values = [CustomerName(rental.CustomerId, "(No customer)"), rental.DueDate.Date < today ? $"{due}, overdue" : due, "", Money(Held(rental))]
            });
        }
        if (outNow.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "Nothing is rented out", IndentLevel = 1, Values = ["", "", "", ""] });

        var returned = rentals
            .Where(r => r.Status == RentalStatus.Returned && r.ReturnDate is { } back && IsInDateRange(back))
            .OrderBy(r => r.ReturnDate)
            .ToList();

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = ["", "", "", ""] });
        data.Rows.Add(new AccountingRow { Label = "RETURNED IN THIS PERIOD", RowType = AccountingRowType.SectionHeader, Values = ["", "", "", ""] });
        foreach (var rental in returned)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = Items(rental),
                IndentLevel = 1,
                Values = [CustomerName(rental.CustomerId, "(No customer)"), FormatStatementDate(rental.ReturnDate!.Value), Money((rental.TotalCost ?? 0m) + Kept(rental)), Money(Held(rental))]
            });
        }
        if (returned.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "Nothing came back in this period", IndentLevel = 1, Values = ["", "", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Earned from rentals returned in this period",
            Values = ["", "", Money(returned.Sum(r => (r.TotalCost ?? 0m) + Kept(r))), ""],
            RowType = AccountingRowType.SubtotalRow
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Deposits held today",
            Values = ["", "", "", Money(rentals.Sum(Held))],
            RowType = AccountingRowType.TotalRow
        });

        data.Footnote = "Earned is the rental charges plus any deposit kept. Reserved and cancelled rentals are not listed.";
        return data;
    }

    #endregion

    #region Asset Register

    /// <summary>Every fixed asset held at the end date, with its depreciation in the period and so far, then those that left the books in the period.</summary>
    private AccountingTableData GetAssetRegisterData()
    {
        var data = new AccountingTableData
        {
            Title = "Asset Register",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Asset", "Type", "Purchased", "Cost", "This Period", "Accumulated", "Book Value"],
            ColumnWidthRatios = [0.19, 0.21, 0.11, 0.1225, 0.1225, 0.1225, 0.1225]
        };

        var end = EndDateForValuation;
        var assets = companyData?.Assets ?? [];
        List<string> Blank() => ["", "", "", "", "", ""];

        string Shown(FixedAsset asset, decimal amount, DateTime? date = null) =>
            AssetToDisplay(asset, amount, date) is { } shown ? FormatCurrencyWithSign(shown) : PendingText;

        decimal? Sum(IEnumerable<FixedAsset> list, Func<FixedAsset, decimal> amount)
        {
            decimal total = 0m;
            foreach (var asset in list)
            {
                if (AssetToDisplay(asset, amount(asset)) is not { } shown)
                    return null;
                total += shown;
            }
            return total;
        }

        string Total(decimal? amount) => amount is { } value ? FormatCurrencyWithSign(value) : PendingText;

        static string TypeLabel(FixedAsset asset) =>
            string.IsNullOrEmpty(asset.CcaClass) ? asset.Type.ToDisplayName() : $"{asset.Type.ToDisplayName()}, Class {asset.CcaClass}";

        var held = assets
            .Where(a => AssetDepreciation.IsHeldOn(a, end))
            .OrderBy(a => a.PurchaseDate)
            .ThenBy(a => a.Name)
            .ToList();

        data.Rows.Add(new AccountingRow { Label = $"HELD ON {FormatStatementDate(end).ToUpperInvariant()}", RowType = AccountingRowType.SectionHeader, Values = Blank() });
        foreach (var asset in held)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = asset.Name,
                IndentLevel = 1,
                Values =
                [
                    TypeLabel(asset),
                    FormatStatementDate(asset.PurchaseDate),
                    Shown(asset, asset.Cost),
                    Shown(asset, AssetDepreciation.Between(asset, RangeStart, RangeEnd)),
                    Shown(asset, AssetDepreciation.AccumulatedAsOf(asset, end)),
                    Shown(asset, AssetDepreciation.BookValueAsOf(asset, end))
                ]
            });
        }
        if (held.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No fixed assets on this date", IndentLevel = 1, Values = Blank() });

        data.Rows.Add(new AccountingRow
        {
            Label = "Total held",
            Values =
            [
                "", "",
                Total(Sum(held, a => a.Cost)),
                Total(Sum(held, a => AssetDepreciation.Between(a, RangeStart, RangeEnd))),
                Total(Sum(held, a => AssetDepreciation.AccumulatedAsOf(a, end))),
                Total(Sum(held, a => AssetDepreciation.BookValueAsOf(a, end)))
            ],
            RowType = AccountingRowType.TotalRow
        });

        var gone = assets
            .Where(a => a.DisposedDate is { } date && IsInDateRange(date))
            .OrderBy(a => a.DisposedDate)
            .ToList();

        if (gone.Count > 0)
        {
            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = Blank() });
            data.Rows.Add(new AccountingRow
            {
                Label = "SOLD OR DISPOSED IN THIS PERIOD",
                RowType = AccountingRowType.SectionHeader,
                Values = ["", "Left the books", "Cost", "This Period", "Received", "Gain or Loss"]
            });
            foreach (var asset in gone)
            {
                var received = AssetToDisplay(asset, asset.Proceeds, asset.DisposedDate);
                var bookValue = AssetToDisplay(asset, AssetDepreciation.BookValueAtDisposal(asset));
                data.Rows.Add(new AccountingRow
                {
                    Label = asset.Name,
                    IndentLevel = 1,
                    Values =
                    [
                        TypeLabel(asset),
                        FormatStatementDate(asset.DisposedDate!.Value),
                        Shown(asset, asset.Cost),
                        Shown(asset, AssetDepreciation.Between(asset, RangeStart, RangeEnd)),
                        received is { } r ? FormatCurrency(r) : PendingText,
                        received is { } got && bookValue is { } worth ? FormatCurrencyWithSign(got - worth) : PendingText
                    ]
                });
            }
        }

        data.Footnote = "Cost leaves out any tax on the purchase that is claimed back. Land is not depreciated. Depreciation is booked at the end of each month, and not in the month an asset is sold or disposed of.";
        return data;
    }

    #endregion

    #region Country-Specific Accounting Terminology

    /// <summary>
    /// Holds all country-specific labels used across accounting reports.
    /// Defaults are US GAAP terminology.
    /// </summary>
    private class AccountingTerms
    {
        // Income Statement
        public string IncomeStatementTitle { get; set; } = "Income Statement";
        public string Revenue { get; set; } = "REVENUE";
        public string TotalRevenue { get; set; } = "Total Revenue";
        public string OperatingExpenses { get; set; } = "OPERATING EXPENSES";
        public string TotalOperatingExpenses { get; set; } = "Total Operating Expenses";
        public string NetIncome { get; set; } = "NET INCOME";

        // Balance Sheet
        public string BalanceSheetTitle { get; set; } = "Balance Sheet";
        public string AccountsReceivable { get; set; } = "Accounts Receivable";
        public string AccountsPayable { get; set; } = "Accounts Payable";

        public string ARAgingTitle { get; set; } = "Accounts Receivable Aging";
        public string APAgingTitle { get; set; } = "Accounts Payable Aging";
        public string CustomerColumn { get; set; } = "Customer";

        // General Ledger
        public string RevenueCategory { get; set; } = "Revenue";
        public string ExpensesCategory { get; set; } = "Expenses";
        public string PaymentsReceivedCategory { get; set; } = "Payments Received";

        // Balance Sheet
        public string TaxPayableLabel { get; set; } = "Sales Tax Payable";

        // Tax Summary
        public string TaxCollectedHeader { get; set; } = "TAX COLLECTED";
        public string TaxCollectedLineFormat { get; set; } = "Tax Collected at {0}%";
        public string TaxCollectedTotal { get; set; } = "Total Tax Collected";
        public string TaxPaidHeader { get; set; } = "TAX PAID";
        public string TaxPaidLineFormat { get; set; } = "Tax Paid at {0}%";
        public string TaxPaidTotal { get; set; } = "Total Tax Paid";
        public string NetTaxLabel { get; set; } = "NET TAX LIABILITY";
    }

    /// <summary>
    /// Determines the accounting tradition based on the company's country and
    /// returns all report labels using the appropriate terminology.
    /// Three traditions: US GAAP (Americas), UK (Commonwealth), IFRS (EU + rest of world).
    /// </summary>
    private AccountingTerms GetAccountingTerms()
    {
        var country = companyData?.Settings.Company.Country;
        var normalized = country?.Trim().ToUpperInvariant() ?? "";

        // Determine accounting tradition from country
        var tradition = normalized switch
        {
            "UNITED STATES" or "CANADA" or "PUERTO RICO" => AccountingTradition.US,

            "UNITED KINGDOM" or "IRELAND" or "AUSTRALIA" or "NEW ZEALAND"
            or "SOUTH AFRICA" or "INDIA" or "SINGAPORE" or "MALAYSIA"
            or "HONG KONG" or "KENYA" or "NIGERIA" or "GHANA" or "PAKISTAN"
            or "BANGLADESH" or "SRI LANKA" or "ZIMBABWE" or "BOTSWANA"
            or "JAMAICA" or "TRINIDAD AND TOBAGO" => AccountingTradition.UK,

            "FRANCE" or "GERMANY" or "ITALY" or "SPAIN" or "NETHERLANDS"
            or "BELGIUM" or "AUSTRIA" or "SWEDEN" or "NORWAY" or "DENMARK"
            or "FINLAND" or "PORTUGAL" or "GREECE" or "SWITZERLAND" or "POLAND"
            or "CZECH REPUBLIC" or "CZECHIA" or "HUNGARY" or "ROMANIA" or "BULGARIA" or "CROATIA"
            or "SLOVAKIA" or "SLOVENIA" or "LITHUANIA" or "LATVIA" or "ESTONIA"
            or "LUXEMBOURG" or "MALTA" or "CYPRUS" or "ICELAND"
            or "TURKEY" or "RUSSIA" or "UKRAINE" or "BRAZIL" or "ARGENTINA"
            or "CHILE" or "COLOMBIA" or "MEXICO" or "PERU"
            or "ISRAEL" or "UNITED ARAB EMIRATES" or "SAUDI ARABIA"
            or "JAPAN" or "SOUTH KOREA" or "CHINA" or "TAIWAN"
            or "THAILAND" or "VIETNAM" or "INDONESIA" or "PHILIPPINES" => AccountingTradition.IFRS,

            _ => AccountingTradition.US
        };

        var taxSystem = TaxSystems.For(country);

        var terms = new AccountingTerms();

        // Apply accounting tradition overrides
        switch (tradition)
        {
            case AccountingTradition.UK:
                terms.IncomeStatementTitle = "Profit & Loss";
                terms.Revenue = "TURNOVER";
                terms.TotalRevenue = "Total Turnover";
                terms.OperatingExpenses = "OVERHEADS";
                terms.TotalOperatingExpenses = "Total Overheads";
                terms.NetIncome = "NET PROFIT";
                terms.AccountsReceivable = "Trade Debtors";
                terms.AccountsPayable = "Trade Creditors";
                terms.ARAgingTitle = "Trade Debtors Aging";
                terms.APAgingTitle = "Trade Creditors Aging";
                terms.RevenueCategory = "Turnover";
                break;

            case AccountingTradition.IFRS:
                terms.NetIncome = "NET PROFIT";
                terms.AccountsReceivable = "Trade Receivables";
                terms.AccountsPayable = "Trade Payables";
                terms.ARAgingTitle = "Trade Receivables Aging";
                terms.APAgingTitle = "Trade Payables Aging";
                break;
        }

        // Apply tax system terminology
        switch (taxSystem)
        {
            case TaxSystem.VAT:
                terms.TaxPayableLabel = "VAT Payable";
                terms.TaxCollectedHeader = "VAT COLLECTED";
                terms.TaxCollectedLineFormat = "VAT Collected at {0}%";
                terms.TaxCollectedTotal = "Total VAT Collected";
                terms.TaxPaidHeader = "VAT PAID (INPUT VAT)";
                terms.TaxPaidLineFormat = "Input VAT at {0}%";
                terms.TaxPaidTotal = "Total Input VAT";
                terms.NetTaxLabel = "NET VAT PAYABLE";
                break;
            case TaxSystem.GstHst:
                terms.TaxPayableLabel = "GST/HST Payable";
                terms.TaxCollectedHeader = "GST/HST COLLECTED";
                terms.TaxCollectedLineFormat = "GST/HST Collected at {0}%";
                terms.TaxCollectedTotal = "Total GST/HST Collected";
                terms.TaxPaidHeader = "GST/HST PAID (INPUT TAX CREDITS)";
                terms.TaxPaidLineFormat = "ITC at {0}%";
                terms.TaxPaidTotal = "Total Input Tax Credits";
                terms.NetTaxLabel = "NET GST/HST PAYABLE";
                break;
            case TaxSystem.GST:
                terms.TaxPayableLabel = "GST Payable";
                terms.TaxCollectedHeader = "GST COLLECTED";
                terms.TaxCollectedLineFormat = "GST Collected at {0}%";
                terms.TaxCollectedTotal = "Total GST Collected";
                terms.TaxPaidHeader = "GST PAID (INPUT TAX CREDITS)";
                terms.TaxPaidLineFormat = "Input Tax Credit at {0}%";
                terms.TaxPaidTotal = "Total Input Tax Credits";
                terms.NetTaxLabel = "NET GST PAYABLE";
                break;
            case TaxSystem.JCT:
                terms.TaxPayableLabel = "Consumption Tax Payable";
                terms.TaxCollectedHeader = "CONSUMPTION TAX COLLECTED";
                terms.TaxCollectedLineFormat = "Consumption Tax at {0}%";
                terms.TaxCollectedTotal = "Total Consumption Tax Collected";
                terms.TaxPaidHeader = "CONSUMPTION TAX PAID";
                terms.TaxPaidLineFormat = "Consumption Tax Paid at {0}%";
                terms.TaxPaidTotal = "Total Consumption Tax Paid";
                terms.NetTaxLabel = "NET CONSUMPTION TAX LIABILITY";
                break;
            case TaxSystem.SalesTax:
                terms.TaxCollectedHeader = "SALES TAX COLLECTED";
                terms.TaxCollectedLineFormat = "Sales Tax Collected at {0}%";
                terms.TaxCollectedTotal = "Total Sales Tax Collected";
                terms.TaxPaidHeader = "SALES TAX PAID";
                terms.TaxPaidLineFormat = "Sales Tax Paid at {0}%";
                terms.TaxPaidTotal = "Total Sales Tax Paid";
                terms.NetTaxLabel = "NET SALES TAX LIABILITY";
                break;
        }

        return terms;
    }

    #endregion

    #region Tax Summary

    /// <summary>
    /// Generates Tax Summary data showing taxes collected, taxes paid, and net tax liability.
    /// </summary>
    private AccountingTableData GetTaxSummaryData()
    {
        var t = GetAccountingTerms();
        var data = new AccountingTableData
        {
            Title = "Sales Tax Summary",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = [],
            ColumnWidthRatios = [0.65, 0.35]
        };

        if (companyData == null)
        {
            AddEmptyTaxSummary(data, t);
            return data;
        }

        if (SalesTaxRegistrations.Of(companyData).Count > 0 && (SalesTaxRules ?? SalesTaxRulesService.Shared).For(companyData.Settings.Company.Country) != null)
        {
            AddTaxSummaryByAgency(data, t);
            return data;
        }

        // Tax collected from revenue, grouped by tax rate
        // All amounts converted to USD for consistent cross-currency aggregation
        var filteredRevenues = companyData.Revenues
            .Where(r => IsInDateRange(r.Date))
            .ToList();

        var collectedParts = filteredRevenues.SelectMany(TaxParts).ToList();

        // Tax paid on expenses, grouped by tax rate
        var filteredExpenses = companyData.Expenses
            .Where(e => IsInDateRange(e.Date))
            .ToList();

        var paidParts = new List<TaxPart>();
        var claimedAtRuleRate = new List<(decimal Rate, decimal Amount)>();
        foreach (var exp in filteredExpenses)
        {
            var claimableUSD = PurchaseTax.ClaimableUSD(exp, Rule);
            if (claimableUSD == exp.EffectiveTaxAmountUSD)
                paidParts.AddRange(TaxParts(exp));
            else if (claimableUSD != 0 && Rule.ClaimableRate is { } rate)
                claimedAtRuleRate.Add((rate, ToDisplay(claimableUSD, exp.Date)));
        }

        var allParts = collectedParts.Concat(paidParts).ToList();
        var taxCollectedByRate = TaxByRate(collectedParts, allParts);
        var taxPaidByRate = TaxByRate(paidParts, allParts);
        foreach (var (rate, amount) in claimedAtRuleRate)
            taxPaidByRate[rate] = taxPaidByRate.GetValueOrDefault(rate) + amount;

        // Tax handed back on refunds in range is no longer owed (docs/Calculations.md §8).
        var taxRefunded = RefundAggregator.GetRefundedTaxInDateRangeDisplay(
            companyData.Payments, InvoicesById, RangeStart, RangeEnd, ToDisplay);

        var totalTaxCollected = taxCollectedByRate.Values.Sum() - taxRefunded;
        var totalTaxPaid = taxPaidByRate.Values.Sum();
        var netTaxLiability = totalTaxCollected - totalTaxPaid;

        // Tax Collected section
        data.Rows.Add(new AccountingRow
        {
            Label = t.TaxCollectedHeader,
            RowType = AccountingRowType.SectionHeader,
            Values = ["Amount"]
        });

        foreach (var kvp in taxCollectedByRate.OrderBy(k => k.Key))
        {
            var ratePercent = kvp.Key * 100;
            data.Rows.Add(new AccountingRow
            {
                Label = string.Format(t.TaxCollectedLineFormat, ratePercent.ToString("0.###")),
                Values = [FormatCurrency(kvp.Value)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        if (taxRefunded != 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = "Less tax on refunds",
                Values = [FormatCurrencyWithSign(-taxRefunded)],
                IndentLevel = 1,
                RowType = AccountingRowType.DataRow
            });
        }

        data.Rows.Add(new AccountingRow
        {
            Label = t.TaxCollectedTotal,
            Values = [FormatCurrencyWithSign(totalTaxCollected)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        // Where no tax on purchases is claimed back, as with US sales tax, there is nothing to set against the tax collected.
        if (Rule.ClaimableRate != 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = t.TaxPaidHeader,
                RowType = AccountingRowType.SectionHeader,
                Values = [""]
            });

            foreach (var kvp in taxPaidByRate.OrderBy(k => k.Key))
            {
                var ratePercent = kvp.Key * 100;
                data.Rows.Add(new AccountingRow
                {
                    Label = string.Format(t.TaxPaidLineFormat, ratePercent.ToString("0.###")),
                    Values = [FormatCurrency(kvp.Value)],
                    IndentLevel = 1,
                    RowType = AccountingRowType.DataRow
                });
            }

            data.Rows.Add(new AccountingRow
            {
                Label = t.TaxPaidTotal,
                Values = [FormatCurrency(totalTaxPaid)],
                RowType = AccountingRowType.SubtotalRow
            });

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        }

        // Net Tax Liability
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });

        data.Rows.Add(new AccountingRow
        {
            Label = t.NetTaxLabel,
            Values = [FormatCurrencyWithSign(netTaxLiability)],
            RowType = AccountingRowType.GrandTotalRow
        });

        return data;
    }

    /// <summary>
    /// What is owed for the pay dates in range: everything withheld from employees, plus the
    /// employer's own contributions.
    ///
    /// Split by who collects it, because for a Quebec employer that is two agencies and two
    /// payments. Revenu Quebec collects Quebec income tax, QPP and QPIP; CRA collects federal
    /// income tax and EI. Totalling them together produced a single figure that was owed to
    /// nobody: too much to CRA by the whole Quebec side, and no mention at all of the payment
    /// Revenu Quebec was waiting for. The section only appears when there is a Quebec employee,
    /// so an employer outside Quebec sees exactly what they saw before.
    ///
    /// Everything except drafts. A draft has not happened yet. A voided run still counts,
    /// because its reversal counts too and the pair nets to zero; excluding the voided run
    /// while keeping its reversal would subtract the same payroll twice.
    ///
    /// No currency conversion here, unlike the other reports. Payroll is Canadian by
    /// definition and the deductions are always in Canadian dollars.
    /// </summary>
    private AccountingTableData GetPayrollRemittanceData()
    {
        if (IsIndiaPayroll())
            return GetIndiaPayrollRemittanceData();
        if (IsZaPayroll())
            return GetZaPayrollRemittanceData();
        if (IsSgPayroll())
            return GetSgPayrollRemittanceData();
        if (IsIePayroll())
            return GetIePayrollRemittanceData();
        if (IsUsPayroll())
            return GetUsPayrollRemittanceData();

        var data = new AccountingTableData
        {
            Title = "Payroll Remittance",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = [],
            ColumnWidthRatios = [0.65, 0.35]
        };

        var runs = companyData?.PayRuns
            .Where(r => r.Status != Models.Payroll.PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .ToList() ?? [];

        var lines = runs.SelectMany(r => r.Lines).ToList();

        // The province is stored on the line rather than read from the employee, so a run keeps
        // reporting to the right agency after someone transfers between provinces.
        var quebec = lines.Where(IsQuebecLine).ToList();
        var rest = lines.Where(l => !IsQuebecLine(l)).ToList();

        // CRA. Federal tax from everybody, provincial tax from everybody except Quebec, all of
        // EI, and CPP from outside Quebec only: a Quebec employee's pension money is QPP.
        decimal craTax = lines.Sum(l => l.FederalTax) + rest.Sum(l => l.ProvincialTax);
        decimal cppEmployee = rest.Sum(l => l.CppEmployee) + rest.Sum(l => l.Cpp2Employee);
        decimal cppEmployer = rest.Sum(l => l.CppEmployer) + rest.Sum(l => l.Cpp2Employer);
        decimal eiEmployee = lines.Sum(l => l.EiEmployee);
        decimal eiEmployer = lines.Sum(l => l.EiEmployer);
        decimal craTotal = craTax + cppEmployee + cppEmployer + eiEmployee + eiEmployer;

        // Revenu Quebec.
        decimal quebecTax = quebec.Sum(l => l.ProvincialTax);
        decimal qppEmployee = quebec.Sum(l => l.CppEmployee) + quebec.Sum(l => l.Cpp2Employee);
        decimal qppEmployer = quebec.Sum(l => l.CppEmployer) + quebec.Sum(l => l.Cpp2Employer);
        decimal qpipEmployee = lines.Sum(l => l.QpipEmployee);
        decimal qpipEmployer = lines.Sum(l => l.QpipEmployer);
        decimal hsfEmployer = quebec.Sum(l => l.HsfEmployer);
        decimal quebecTotal = quebecTax + qppEmployee + qppEmployer + qpipEmployee + qpipEmployer + hsfEmployer;

        bool hasQuebec = quebec.Count > 0 || qpipEmployee != 0m || qpipEmployer != 0m;

        data.Rows.Add(new AccountingRow
        {
            Label = hasQuebec ? "Canada Revenue Agency - withheld from employees" : "Withheld from employees",
            RowType = AccountingRowType.SectionHeader,
            Values = ["Amount"]
        });
        data.Rows.Add(Row("Income tax", craTax));
        data.Rows.Add(Row("CPP", cppEmployee));
        data.Rows.Add(Row("EI", eiEmployee));
        data.Rows.Add(new AccountingRow
        {
            Label = "Total withheld",
            Values = [FormatCurrency(craTax + cppEmployee + eiEmployee)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });

        data.Rows.Add(new AccountingRow
        {
            Label = hasQuebec ? "Canada Revenue Agency - employer contributions" : "Employer contributions",
            RowType = AccountingRowType.SectionHeader,
            Values = [""]
        });
        data.Rows.Add(Row("CPP", cppEmployer));
        data.Rows.Add(Row("EI", eiEmployer));
        data.Rows.Add(new AccountingRow
        {
            Label = "Total employer",
            Values = [FormatCurrency(cppEmployer + eiEmployer)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });

        data.Rows.Add(new AccountingRow
        {
            Label = hasQuebec ? "Total to remit to CRA" : "Total to remit",
            Values = [FormatCurrency(craTotal)],
            RowType = AccountingRowType.GrandTotalRow
        });

        if (hasQuebec)
        {
            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
            data.Rows.Add(new AccountingRow
            {
                Label = "Revenu Quebec - withheld from employees",
                RowType = AccountingRowType.SectionHeader,
                Values = [""]
            });
            data.Rows.Add(Row("Quebec income tax", quebecTax));
            data.Rows.Add(Row("QPP", qppEmployee));
            data.Rows.Add(Row("QPIP", qpipEmployee));
            data.Rows.Add(new AccountingRow
            {
                Label = "Total withheld",
                Values = [FormatCurrency(quebecTax + qppEmployee + qpipEmployee)],
                RowType = AccountingRowType.SubtotalRow
            });

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
            data.Rows.Add(new AccountingRow
            {
                Label = "Revenu Quebec - employer contributions",
                RowType = AccountingRowType.SectionHeader,
                Values = [""]
            });
            data.Rows.Add(Row("QPP", qppEmployer));
            data.Rows.Add(Row("QPIP", qpipEmployer));
            data.Rows.Add(Row(_translationProvider.Translate("Health services fund"), hsfEmployer));
            data.Rows.Add(new AccountingRow
            {
                Label = "Total employer",
                Values = [FormatCurrency(qppEmployer + qpipEmployer + hsfEmployer)],
                RowType = AccountingRowType.SubtotalRow
            });

            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });
            data.Rows.Add(new AccountingRow
            {
                Label = "Total to remit to Revenu Quebec",
                Values = [FormatCurrency(quebecTotal)],
                RowType = AccountingRowType.GrandTotalRow
            });
        }

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow
        {
            Label = $"Pay runs included: {runs.Count}",
            Values = [""],
            RowType = AccountingRowType.DataRow
        });

        return data;

        static bool IsQuebecLine(Models.Payroll.PayRunLine line) =>
            Payroll.CraFormat.IsQuebec(line.Province);

        AccountingRow Row(string label, decimal value) => new()
        {
            Label = label,
            Values = [FormatCurrency(value)],
            IndentLevel = 1,
            RowType = AccountingRowType.DataRow
        };
    }

    /// <summary>What each agency is owed for the range, part by part, worked out as the Sales Tax page and the Balance Sheet work it out (docs/Calculations.md §10).</summary>
    private void AddTaxSummaryByAgency(AccountingTableData data, AccountingTerms t)
    {
        var rules = SalesTaxRules ?? SalesTaxRulesService.Shared;
        var period = new SalesTaxPeriods.Period(RangeStart, RangeEnd, null);
        var withoutParts = SalesTaxReturns.WithoutPartsTaker(companyData!, SalesTaxRules);
        var total = 0m;
        var pending = false;

        foreach (var agency in SalesTaxRegistrations.Of(companyData!).OrderByDescending(r => r.IsHome).GroupBy(r => (r.AgencyId, r.IsOss)))
        {
            var agencyName = agency.Key.IsOss
                ? _translationProvider.Translate("One Stop Shop")
                : SalesTaxRegistrations.AgencyName(companyData!, agency.Key.AgencyId, SalesTaxRules);
            var parts = new List<PartAmounts>();
            decimal owed = 0m, schemeOwed = 0m, kept = 0m, untracked = 0m;
            string? method = null;
            foreach (var reg in agency)
            {
                var amounts = SalesTaxReturns.For(companyData!, reg, period, toCents: false, SalesTaxRules, DisplayCode);
                var loose = SalesTaxReturns.TaxWithoutParts(companyData!, reg, period, withoutParts, ToDisplay, SalesTaxRules, toCents: false, InvoicesById);
                pending |= amounts.Pending || loose.Pending;
                parts.AddRange(amounts.Parts);
                owed += amounts.Owed + loose.Net;
                untracked += loose.Net;
                if (amounts.Scheme is { } scheme)
                {
                    schemeOwed += scheme.Remittance - scheme.Credit;
                    kept += amounts.Kept;
                    method ??= SalesTaxSchemes.MethodOf(reg, rules)?.Name;
                }
            }

            data.Rows.Add(new AccountingRow
            {
                Label = agencyName,
                RowType = AccountingRowType.SectionHeader,
                Values = [data.Rows.Count == 0 ? "Amount" : ""]
            });

            var lines = parts.GroupBy(p => PartLabel(p, agency.Key.AgencyId, parts)).ToList();
            if (method == null)
            {
                foreach (var part in lines)
                {
                    AddLine(_translationProvider.Translate("{0} collected"), part.Key, part.Sum(p => p.Collected), 2, always: true);
                    AddLine(_translationProvider.Translate("{0} refunded"), part.Key, -part.Sum(p => p.Refunded), 2);
                    AddLine(_translationProvider.Translate("{0} claimable"), part.Key, -part.Sum(p => p.ClaimedBack), 2);
                    AddLine(_translationProvider.Translate("{0} reverse charge"), part.Key, part.Sum(p => p.ReverseCharge), 2);
                    AddLine(_translationProvider.Translate("{0} repaid on lost goods"), part.Key, part.Sum(p => p.Reversed), 2);
                    AddLine(_translationProvider.Translate("{0} net"), part.Key, part.Sum(p => p.Net), 1, always: true);
                }
            }
            else
            {
                // Under a simplified scheme the agency is owed a share of sales, so the tax on sales less what is kept adds up to that share.
                foreach (var part in lines)
                {
                    AddLine(_translationProvider.Translate("{0} collected"), part.Key, part.Sum(p => p.Collected), 2, always: true);
                    AddLine(_translationProvider.Translate("{0} refunded"), part.Key, -part.Sum(p => p.Refunded), 2);
                }
                AddLine(_translationProvider.Translate("Tax kept under the {0}"), method, -kept, 2, always: true);
                AddLine(_translationProvider.Translate("Owed on sales under the {0}"), method, schemeOwed, 1, always: true);
                foreach (var part in lines)
                {
                    AddLine(_translationProvider.Translate("{0} claimable"), part.Key, -part.Sum(p => p.ClaimedBack), 1);
                    AddLine(_translationProvider.Translate("{0} reverse charge"), part.Key, part.Sum(p => p.ReverseCharge), 1);
                    AddLine(_translationProvider.Translate("{0} repaid on lost goods"), part.Key, part.Sum(p => p.Reversed), 1);
                }
            }

            AddLine(_translationProvider.Translate("Tax without a tax code"), "", untracked, 1);

            data.Rows.Add(new AccountingRow
            {
                Label = string.Format(_translationProvider.Translate("Owed to {0}"), agencyName),
                Values = [FormatCurrencyWithSign(owed)],
                RowType = AccountingRowType.SubtotalRow
            });
            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
            total += owed;
        }

        // Tax charged for an agency none of the registrations files is on no return, so it shows as its own group rather than drop out.
        var unregistered = SalesTaxReturns.Unregistered(companyData!, period, DisplayCode, toCents: false, SalesTaxRules);
        pending |= unregistered.Pending;
        if (unregistered.Parts.Count > 0)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = _translationProvider.Translate("Tax collected for places you're not registered in"),
                RowType = AccountingRowType.SectionHeader,
                Values = [""]
            });
            foreach (var part in unregistered.Parts.GroupBy(p => PartLabel(p, string.Empty, unregistered.Parts)))
            {
                AddLine(_translationProvider.Translate("{0} collected"), part.Key, part.Sum(p => p.Collected), 1, always: true);
                AddLine(_translationProvider.Translate("{0} refunded"), part.Key, -part.Sum(p => p.Refunded), 1);
            }

            data.Rows.Add(new AccountingRow
            {
                Label = _translationProvider.Translate("Total for places you're not registered in"),
                Values = [FormatCurrencyWithSign(unregistered.Owed)],
                RowType = AccountingRowType.SubtotalRow
            });
            data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
            total += unregistered.Owed;
        }

        if (pending)
            data.Footnote = "Some transactions are waiting for an exchange rate and are not counted until it arrives.";

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });
        data.Rows.Add(new AccountingRow
        {
            Label = t.NetTaxLabel,
            Values = [FormatCurrencyWithSign(total)],
            RowType = AccountingRowType.GrandTotalRow
        });

        void AddLine(string format, string name, decimal amount, int indent, bool always = false)
        {
            if (amount == 0m && !always)
                return;
            data.Rows.Add(new AccountingRow
            {
                Label = string.Format(format, name),
                Values = [FormatCurrencyWithSign(amount)],
                IndentLevel = indent,
                RowType = AccountingRowType.DataRow
            });
        }

        // Two parts of one name, such as Germany's two VAT rates, read apart by their rate, and a One Stop Shop part by its member state.
        string PartLabel(PartAmounts part, string agencyId, IReadOnlyList<PartAmounts> all)
        {
            var label = part.Name;
            if (all.Any(p => p.AgencyId == part.AgencyId && p.Name == part.Name && p.PartId != part.PartId)
                && rules.For(SalesTaxRegistrations.CountryOf(part.AgencyId))?.Part(part.PartId)?.PercentOn(filters.EndDate?.Date ?? DateTime.Today) is { } percent)
                label += " " + percent.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "%";
            if (part.AgencyId != agencyId)
                label += " (" + SalesTaxRegistrations.AgencyName(companyData!, part.AgencyId, SalesTaxRules) + ")";
            return label;
        }
    }

    private void AddEmptyTaxSummary(AccountingTableData data, AccountingTerms t)
    {
        data.Rows.Add(new AccountingRow { Label = t.TaxCollectedHeader, RowType = AccountingRowType.SectionHeader, Values = ["Amount"] });
        data.Rows.Add(new AccountingRow { Label = t.TaxCollectedTotal, Values = [FormatCurrency(0)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.TaxPaidHeader, RowType = AccountingRowType.SectionHeader, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.TaxPaidTotal, Values = [FormatCurrency(0)], RowType = AccountingRowType.SubtotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = [""] });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [""] });
        data.Rows.Add(new AccountingRow { Label = t.NetTaxLabel, Values = [FormatCurrency(0)], RowType = AccountingRowType.GrandTotalRow });
    }

    #endregion
}
