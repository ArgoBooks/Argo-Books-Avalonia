using System.Globalization;
using System.Security.Cryptography;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>What a phone snapshot is built for: the file's sync identity and what this desktop can do for the phone.</summary>
public sealed class SnapshotV2Context
{
    public required string CompanyUid { get; init; }

    public required string LineageId { get; init; }

    /// <summary>The file's <c>MobileSyncSettings.SyncRevision</c> when it was last saved.</summary>
    public long Revision { get; init; }

    /// <summary>When the company file was last saved, or null when unknown.</summary>
    public DateTime? FileSavedAt { get; init; }

    public string? InstallId { get; init; }

    public string DesktopVersion { get; init; } = string.Empty;

    /// <summary>One of <see cref="SnapPlans"/>.</summary>
    public string Plan { get; init; } = SnapPlans.Free;

    /// <summary>Whether this desktop can email invoices, which needs the payment portal set up.</summary>
    public bool InvoiceSend { get; init; }

    /// <summary>The <see cref="PhoneOpKinds"/> this desktop books, or null for all of them.</summary>
    public IReadOnlyList<string>? OpKinds { get; init; }

    public long MaxReceiptBytes { get; init; } = SnapshotBuilderV2.DefaultMaxReceiptBytes;

    /// <summary>How many years before this one the lists go back; anything still open or owing is listed whatever its date.</summary>
    public int HistoryYears { get; init; } = SnapshotBuilderV2.FullHistoryYears;

    /// <summary>When the snapshot is built, in UTC, or null for now.</summary>
    public DateTime? GeneratedAt { get; init; }

    /// <summary>The sales tax rules to read, or null for the app's shared copy.</summary>
    public SalesTaxRulesService? SalesTaxRules { get; init; }
}

/// <summary>Builds the phone's read-only copy of the books, with every figure worked out the way the desktop works out its own.</summary>
public static class SnapshotBuilderV2
{
    public const long DefaultMaxReceiptBytes = 4 * 1024 * 1024;

    public const int FullHistoryYears = 2;

    /// <summary>Builds the snapshot as of now; call it on the thread that owns the company data, after the receipts are loaded.</summary>
    public static PhoneSnapshot Build(CompanyData data, SnapshotV2Context context)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(context);
        return new Builder(data, context).Run();
    }

    /// <summary>The snapshot as UTF-8 JSON in the shared sync format.</summary>
    public static byte[] Serialize(PhoneSnapshot snapshot, bool indented = false) => SyncJson.Serialize(snapshot, indented);

    /// <summary>A hash of what the snapshot shows, leaving out when it was built and the save count, so an unchanged snapshot is never uploaded again.</summary>
    public static string ContentHash(PhoneSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var stable = new PhoneSnapshot
        {
            Schema = snapshot.Schema,
            DesktopVersion = snapshot.DesktopVersion,
            LineageId = snapshot.LineageId,
            InstallId = snapshot.InstallId,
            Today = snapshot.Today,
            HistoryFrom = snapshot.HistoryFrom,
            Capabilities = snapshot.Capabilities,
            Company = snapshot.Company,
            Figures = snapshot.Figures,
            Lists = snapshot.Lists,
            AppliedOps = snapshot.AppliedOps
        };
        return Convert.ToHexString(SHA256.HashData(SyncJson.Serialize(stable))).ToLowerInvariant();
    }

    /// <summary>The id a snapshot's envelope carries: its lineage and revision.</summary>
    public static string EnvelopeId(PhoneSnapshot snapshot) =>
        $"{snapshot.LineageId}:{snapshot.Revision.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Serializes, gzips and seals the snapshot for the server.</summary>
    public static string Seal(PhoneSnapshot snapshot, string syncKeyBase64) =>
        SyncEnvelope.Seal(Serialize(snapshot), syncKeyBase64,
            new EnvelopeHeader(EnvelopeKinds.Snapshot, EnvelopeId(snapshot), snapshot.Company.Uid, Gzip: true));

    /// <summary>A short hash of the invoice's customer, total, currency and whether it is closed, so an op can say which version the phone saw.</summary>
    public static string InvoiceRevision(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        // Only what decides whether a payment or reminder still fits counts, so a note or a balance change doesn't hold a phone item.
        var closed = invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff or InvoiceStatus.Refunded
            or InvoiceStatus.PartiallyRefunded;
        var text = string.Join('|', "v2", invoice.Id, invoice.CustomerId, invoice.Total.ToString(CultureInfo.InvariantCulture),
            invoice.OriginalCurrency, closed ? "closed" : "open");
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)).AsSpan(0, 8)).ToLowerInvariant();
    }

    private sealed class Builder
    {
        private const int CashFlowMonths = 24;
        private const int MaxCategories = 10;
        private const int MaxCustomers = 30;
        private const int MaxActivity = 30;
        private const string Uncategorized = "Uncategorized";
        private const string Wages = "Wages";

        private static readonly PaymentMethod[] PaymentMethodChoices =
        [
            PaymentMethod.Cash, PaymentMethod.CreditCard, PaymentMethod.DebitCard, PaymentMethod.BankTransfer,
            PaymentMethod.Check, PaymentMethod.PayPal, PaymentMethod.Other
        ];

        private static readonly HashSet<string> ReportPeriodKeys =
            [SnapPeriodKeys.ThisMonth, SnapPeriodKeys.ThisQuarter, SnapPeriodKeys.ThisYear, SnapPeriodKeys.LastYear];

        private readonly CompanyData _data;
        private readonly SnapshotV2Context _context;
        private readonly DateTime _now;
        private readonly DateTime _today;
        private readonly DateTime _historyFrom;
        private readonly string _currency;
        private readonly int _decimals;
        private readonly SalesTaxRulesService? _rules;
        private readonly ILookup<string, Receipt> _receiptsByTransaction;
        private readonly HashSet<string> _wageIds;

        public Builder(CompanyData data, SnapshotV2Context context)
        {
            _data = data;
            _context = context;
            // The figures share one reading of the clock, and invoices and quotes judge overdue and expired by the same day.
            _now = DateTime.Now;
            _today = _now.Date;
            _historyFrom = new DateTime(_today.Year - Math.Max(0, context.HistoryYears), 1, 1);
            var currency = data.Settings.Localization.Currency;
            _currency = string.IsNullOrWhiteSpace(currency) ? "USD" : currency;
            _decimals = DecimalsOf(_currency);
            _rules = context.SalesTaxRules;
            _receiptsByTransaction = data.Receipts.Where(r => !string.IsNullOrEmpty(r.TransactionId)).ToLookup(r => r.TransactionId);
            _wageIds = data.PayRuns.SelectMany(r => r.Lines).Select(l => l.ExpenseId).OfType<string>().Where(id => id.Length > 0).ToHashSet();
        }

        public PhoneSnapshot Run() => new()
        {
            DesktopVersion = _context.DesktopVersion,
            GeneratedAt = Utc(_context.GeneratedAt ?? DateTime.UtcNow),
            LineageId = _context.LineageId,
            Revision = _context.Revision,
            FileSavedAt = _context.FileSavedAt is { } saved ? Utc(saved) : null,
            InstallId = _context.InstallId,
            Today = Day(_today),
            HistoryFrom = Day(_historyFrom),
            Capabilities = CapabilitiesSection(),
            Company = CompanySection(),
            Figures = FiguresSection(),
            Lists = ListsSection(),
            AppliedOps = _data.PhoneSync.RecentResults.Select(CopyResult).ToList()
        };

        #region Company

        private SnapCapabilities CapabilitiesSection() => new()
        {
            OpKinds = (_context.OpKinds ?? PhoneOpKinds.All).ToList(),
            InvoiceSend = _context.InvoiceSend,
            NewCategories = true,
            MaxReceiptBytes = _context.MaxReceiptBytes,
            PaymentMethods = PaymentMethodChoices
                .Select(m => new SnapChoice { Value = m.ToString(), Label = m.GetDisplayName() })
                .ToList(),
            Currencies = CurrencyInfo.All.Values
                .OrderBy(c => c.Code, StringComparer.Ordinal)
                .Select(c => new SnapCurrency { Code = c.Code, Symbol = c.Symbol, DecimalPlaces = c.DecimalPlaces, Name = c.Name })
                .ToList()
        };

        private SnapCompany CompanySection()
        {
            var info = _data.Settings.Company;
            var currency = CurrencyInfo.GetByCode(_currency);
            var (inventory, rentals, payroll) = FeatureVisibility.Resolve(_data.Settings, _data);
            return new SnapCompany
            {
                Uid = _context.CompanyUid,
                Name = info.Name,
                Email = NullIfBlank(info.Email),
                Phone = NullIfBlank(info.Phone),
                Address = NullIfBlank(string.Join(", ", new[] { info.Address, info.City, info.ProvinceState, info.PostalCode }
                    .Where(part => !string.IsNullOrWhiteSpace(part))
                    .Select(part => part!.Trim()))),
                Country = NullIfBlank(info.Country),
                Region = NullIfBlank(info.ProvinceState),
                Currency = new SnapCurrency { Code = _currency, Symbol = currency.Symbol, DecimalPlaces = currency.DecimalPlaces },
                DateFormat = _data.Settings.Localization.DateFormat,
                MileageUnit = MileageLog.UnitFor(_data) == DistanceUnit.Miles ? SnapCompany.Miles : SnapCompany.Kilometres,
                MileageRate = _data.Settings.MileageRate,
                Plan = _context.Plan,
                Features = new SnapFeatures { Inventory = inventory, Rentals = rentals, Payroll = payroll, Mileage = true },
                TaxRegistrations = SalesTaxRegistrations.Of(_data)
                    .Select(r => new SnapTaxRegistration
                    {
                        Id = r.Id,
                        Agency = AgencyName(r),
                        Number = NullIfBlank(r.Number),
                        Country = r.Country,
                        Region = NullIfBlank(SalesTaxRegistrations.RulesOf(r, _rules)?.Agency(r.AgencyId)?.Region),
                        Frequency = r.Frequency.ToString()
                    })
                    .ToList()
            };
        }

        private string AgencyName(TaxRegistration reg) =>
            reg.IsOss ? "One Stop Shop" : SalesTaxRegistrations.AgencyName(_data, reg.AgencyId, _rules);

        #endregion

        #region Figures

        private sealed record PeriodRange(string Key, string Label, DateRangePreset Preset, DateTime Start, DateTime End);

        private SnapFigures FiguresSection()
        {
            List<PeriodRange> periods =
            [
                Range(SnapPeriodKeys.ThisMonth, "This Month", DateRangePreset.ThisMonth, DatePresetNames.ThisMonth),
                Range(SnapPeriodKeys.LastMonth, "Last Month", DateRangePreset.LastMonth, DatePresetNames.LastMonth),
                Range(SnapPeriodKeys.ThisQuarter, "This Quarter", DateRangePreset.ThisQuarter, DatePresetNames.ThisQuarter),
                Range(SnapPeriodKeys.ThisYear, "This Year", DateRangePreset.ThisYear, DatePresetNames.YearToDate),
                Range(SnapPeriodKeys.LastYear, "Last Year", DateRangePreset.LastYear, DatePresetNames.LastYear),
                Range(SnapPeriodKeys.Last12Months, "Last 12 Months", DateRangePreset.Last365Days, DatePresetNames.Last365Days)
            ];

            return new SnapFigures
            {
                Periods = periods.Select(PeriodFigures).ToList(),
                CashFlow = CashFlowMonthsSection(),
                Receivables = ReceivablesSection(),
                Payables = PayablesSection(),
                Stock = StockSection(),
                TopExpenseCategories = periods.Select(TopCategories).ToList(),
                SalesByCustomer = periods.Select(CustomerSales).ToList(),
                SalesTax = SalesTaxRows(),
                Reports = periods.Where(p => ReportPeriodKeys.Contains(p.Key)).Select(ReportSet).ToList()
            };
        }

        private PeriodRange Range(string key, string label, DateRangePreset preset, string presetName)
        {
            var (start, end) = DatePresetNames.GetDateRangeAsOf(presetName, _now);
            return new PeriodRange(key, label, preset, start, end);
        }

        /// <summary>A period as the dashboard's Total Revenue, Total Expenses and Net Profit cards show it with that range selected.</summary>
        private SnapPeriod PeriodFigures(PeriodRange range)
        {
            var revenue = DashboardFigures.Revenue(_data, range.Start, range.End, _currency);
            var expenses = DashboardFigures.Expenses(_data, range.Start, range.End, _currency);
            var profit = DashboardFigures.NetProfit(_data, range.Start, range.End, _currency);
            var (previousStart, previousEnd) = ComparisonPeriod.For(range.Preset, range.Start, range.End);

            SnapPeriodTotals? previous = null;
            if (previousStart != DateTime.MinValue
                && DashboardFigures.Revenue(_data, previousStart, previousEnd, _currency) is { } previousRevenue
                && DashboardFigures.Expenses(_data, previousStart, previousEnd, _currency) is { } previousExpenses
                && DashboardFigures.NetProfit(_data, previousStart, previousEnd, _currency) is { } previousProfit)
            {
                previous = new SnapPeriodTotals
                {
                    From = Day(previousStart),
                    To = Day(previousEnd),
                    Revenue = Round(previousRevenue),
                    Expenses = Round(previousExpenses),
                    NetProfit = Round(previousProfit)
                };
            }

            return new SnapPeriod
            {
                Key = range.Key,
                Label = range.Label,
                From = Day(range.Start),
                To = Day(range.End),
                Revenue = Round(revenue ?? 0m),
                Expenses = Round(expenses ?? 0m),
                NetProfit = Round(profit ?? 0m),
                Margin = revenue is { } r && r != 0 && profit is { } p ? Math.Round(p / r, 4, MidpointRounding.AwayFromZero) : null,
                RevenuePending = revenue == null,
                ExpensesPending = expenses == null,
                NetProfitPending = profit == null,
                Previous = previous,
                // Unrounded, so the phone rounds them exactly as the cards do.
                Change = new SnapPeriodChange
                {
                    Revenue = DashboardFigures.RevenueChange(_data, range.Start, range.End, previousStart, previousEnd),
                    Expenses = DashboardFigures.ExpensesChange(_data, range.Start, range.End, previousStart, previousEnd),
                    NetProfit = DashboardFigures.NetProfitChange(_data, range.Start, range.End, previousStart, previousEnd)
                }
            };
        }

        private List<SnapCashFlowMonth> CashFlowMonthsSection()
        {
            var months = new List<SnapCashFlowMonth>(CashFlowMonths);
            var thisMonth = new DateTime(_today.Year, _today.Month, 1);
            for (var back = CashFlowMonths - 1; back >= 0; back--)
            {
                var start = thisMonth.AddMonths(-back);
                // This month runs to the end of today, as the dashboard's This Month does.
                var end = back == 0 ? _today.AddDays(1).AddTicks(-1) : start.AddMonths(1).AddTicks(-1);
                var moneyIn = DashboardFigures.Revenue(_data, start, end, _currency);
                var moneyOut = DashboardFigures.Expenses(_data, start, end, _currency);
                months.Add(new SnapCashFlowMonth
                {
                    Month = start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    MoneyIn = Round(moneyIn ?? 0m),
                    MoneyOut = Round(moneyOut ?? 0m),
                    Pending = moneyIn == null || moneyOut == null
                });
            }
            return months;
        }

        private SnapReceivables ReceivablesSection()
        {
            var outstanding = DashboardFigures.OutstandingInvoices(_data);
            var overdue = DashboardFigures.OverdueInvoices(_data);
            var (outstandingTotal, outstandingComplete) = SumBalances(outstanding);
            var (overdueTotal, overdueComplete) = SumBalances(overdue);

            // The Accounts Receivable Aging report's buckets, counted from each invoice's due date.
            decimal current = 0m, days1To30 = 0m, days31To60 = 0m, days61To90 = 0m, over90 = 0m;
            foreach (var invoice in outstanding)
            {
                var (balance, _) = SumBalances([invoice]);
                var daysPastDue = (_today - invoice.DueDate.Date).Days;
                if (daysPastDue <= 0) current += balance;
                else if (daysPastDue <= 30) days1To30 += balance;
                else if (daysPastDue <= 60) days31To60 += balance;
                else if (daysPastDue <= 90) days61To90 += balance;
                else over90 += balance;
            }

            return new SnapReceivables
            {
                Outstanding = Round(outstandingTotal),
                OutstandingCount = outstanding.Count,
                Overdue = Round(overdueTotal),
                OverdueCount = overdue.Count,
                Pending = !outstandingComplete || !overdueComplete,
                Aging = new SnapAging
                {
                    Current = Round(current),
                    Days1To30 = Round(days1To30),
                    Days31To60 = Round(days31To60),
                    Days61To90 = Round(days61To90),
                    Over90 = Round(over90),
                    Total = Round(outstandingTotal),
                    Pending = !outstandingComplete
                }
            };
        }

        /// <summary>The Expenses page's Bills to pay card.</summary>
        private SnapPayables PayablesSection()
        {
            var bills = UnpaidBills();
            var overdue = bills.Where(e => e.IsOverdueOn(_today)).ToList();
            var (total, complete) = SumTransactions(WithCredits(bills));
            var (overdueTotal, overdueComplete) = SumTransactions(WithCredits(overdue));
            return new SnapPayables
            {
                Outstanding = Round(total),
                OutstandingCount = bills.Count,
                Overdue = Round(overdueTotal),
                OverdueCount = overdue.Count,
                Pending = !complete || !overdueComplete
            };
        }

        private List<Expense>? _unpaidBills;
        private ILookup<string, Expense>? _unpaidCredits;

        /// <summary>Unpaid bills, leaving out supplier credits and bills returned in full, as the Expenses page counts what is owed.</summary>
        private List<Expense> UnpaidBills()
        {
            if (_unpaidBills != null)
                return _unpaidBills;
            var creditIds = ReturnRefunds.SupplierCreditIds(_data);
            var purchases = _data.Expenses.Where(e => !creditIds.Contains(e.Id)).ToList();
            var returned = TransactionReturns.ReturnedById(_data, purchases);
            return _unpaidBills = purchases.Where(e => !e.IsPaid && !returned.GetValueOrDefault(e.Id)).ToList();
        }

        /// <summary>The bills with the unpaid credits for their returns, which come off what is owed.</summary>
        private List<Expense> WithCredits(IEnumerable<Expense> bills)
        {
            _unpaidCredits ??= _data.Returns
                .Where(r => r.ReturnType == "Expense" && r.RefundRecordId != null)
                .Select(r => (BillId: r.OriginalTransactionId, Credit: _data.Expenses.FirstOrDefault(e => e.Id == r.RefundRecordId)))
                .Where(c => c.Credit is { IsPaid: false })
                .ToLookup(c => c.BillId, c => c.Credit!);
            return bills.SelectMany(e => _unpaidCredits[e.Id].Prepend(e)).ToList();
        }

        private SnapStock StockSection()
        {
            var value = DashboardFigures.StockValue(_data.Inventory, _currency, _today);
            return new SnapStock
            {
                Value = Round(value ?? 0m),
                Pending = value == null,
                ItemCount = _data.Inventory.Count,
                LowStockCount = DashboardFigures.LowStockCount(_data.Inventory),
                OutOfStockCount = _data.Inventory.Count(i => i.InStock <= 0)
            };
        }

        private SnapCategoryTotals TopCategories(PeriodRange range)
        {
            var figures = new AccountingReportDataService(_data, new ReportFilters { StartDate = range.Start, EndDate = range.End })
            {
                SalesTaxRules = _rules
            }.IncomeStatementFiguresIn(_currency);

            var categories = figures.ExpenseByCategoryId
                .Select(pair => new SnapCategoryAmount
                {
                    CategoryId = pair.Key.Length == 0 ? null : pair.Key,
                    Name = pair.Key.Length == 0 ? Uncategorized : _data.GetCategory(pair.Key)?.Name ?? Uncategorized,
                    Amount = Round(pair.Value)
                })
                .Where(c => c.Amount != 0)
                .OrderByDescending(c => c.Amount)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .ThenBy(c => c.CategoryId ?? string.Empty, StringComparer.Ordinal)
                .Take(MaxCategories)
                .ToList();

            return new SnapCategoryTotals
            {
                PeriodKey = range.Key,
                Categories = categories,
                Total = Round(figures.ExpenseByCategoryId.Values.Sum()),
                Pending = figures.NeedsRates || figures.ConversionsPending
            };
        }

        private SnapCustomerTotals CustomerSales(PeriodRange range)
        {
            var figures = new AccountingReportDataService(_data, new ReportFilters { StartDate = range.Start, EndDate = range.End })
            {
                SalesTaxRules = _rules
            }.SalesByCustomerIn(_currency);

            // A customer no longer on file joins the sales with no customer, since the phone has no name to show for it.
            var customers = figures.NetByCustomerId
                .GroupBy(pair => _data.GetCustomer(pair.Key) is { } known ? known.Id : string.Empty)
                .Select(g => new SnapCustomerAmount
                {
                    CustomerId = g.Key.Length == 0 ? null : g.Key,
                    Name = g.Key.Length == 0 ? null : _data.GetCustomer(g.Key)?.Name,
                    Amount = Round(g.Sum(pair => pair.Value))
                })
                .Where(c => c.Amount != 0)
                .OrderByDescending(c => c.Amount)
                .ThenBy(c => c.Name ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(c => c.CustomerId ?? string.Empty, StringComparer.Ordinal)
                .ToList();

            return new SnapCustomerTotals
            {
                PeriodKey = range.Key,
                Customers = customers.Take(MaxCustomers).ToList(),
                CustomerCount = customers.Count,
                Total = Round(figures.NetByCustomerId.Values.Sum()),
                PendingCount = figures.WaitingForRates
            };
        }

        /// <summary>The Sales Tax page's periods: one return for a company with no registrations, otherwise each registration's, home first.</summary>
        private List<SnapSalesTaxRow> SalesTaxRows()
        {
            var rows = new List<SnapSalesTaxRow>();
            var registrations = SalesTaxRegistrations.Of(_data);
            if (registrations.Count == 0)
            {
                var standIn = SalesTaxPeriods.CompanyWide(_data, _data.Settings.Company.SalesTaxFrequency ?? SalesTaxFrequency.Quarterly, _rules);
                foreach (var row in SalesTaxPeriods.Rows(_data, standIn, _today, _rules))
                    rows.Add(TaxRow(null, row, _currency, SalesTaxPeriodBooks.CompanyWide(_data, row.Period, _currency)));
                return rows;
            }

            var taker = SalesTaxReturns.WithoutPartsTaker(_data, _rules);
            foreach (var reg in registrations.Where(r => r.IsHome).Concat(registrations.Where(r => !r.IsHome)))
            {
                var currency = SalesTaxRegistrations.CurrencyOf(_data, reg, _rules);
                foreach (var row in SalesTaxPeriods.Rows(_data, reg, _today, _rules))
                    rows.Add(TaxRow(reg, row, currency, SalesTaxPeriodBooks.For(_data, reg, row.Period, currency, taker, _rules)));
            }
            return rows;
        }

        /// <summary>One period as the Sales Tax page shows it: a filed one as its return reported it, any other as its books stand now.</summary>
        private SnapSalesTaxRow TaxRow(TaxRegistration? reg, SalesTaxPeriods.Row row, string currency, SalesTaxPeriodBooks books)
        {
            decimal collected, refunded, claimable, owed;
            bool pending;
            SnapSalesTaxStatus status;
            if (row.Filing is { } filing)
            {
                var rateMissing = false;
                decimal Native(decimal amount)
                {
                    if (DisplayCurrency.FromNative(amount, filing.Currency, currency, filing.PaidDate.Date) is { } shown)
                        return shown;
                    rateMissing = true;
                    return 0m;
                }

                collected = Native(filing.Collected);
                refunded = Native(filing.Refunded);
                claimable = Native(filing.ClaimedBack);
                owed = reg == null ? collected - refunded - claimable : Native(filing.Amount);
                pending = rateMissing;
                status = SnapSalesTaxStatus.Filed;
            }
            else
            {
                collected = books.Collected;
                refunded = books.Refunded;
                claimable = books.ClaimedBack;
                owed = books.Owed;
                pending = books.RateMissing || row.Pending;
                // A period with nothing to pay isn't chased as overdue.
                status = row.Period.End >= _today ? SnapSalesTaxStatus.Open
                    : owed == 0 && !pending ? SnapSalesTaxStatus.NothingToPay
                    : row.Period.DueDate < _today ? SnapSalesTaxStatus.Overdue
                    : SnapSalesTaxStatus.Due;
            }

            var decimals = DecimalsOf(currency);
            return new SnapSalesTaxRow
            {
                RegistrationId = reg?.Id ?? string.Empty,
                Agency = reg == null ? string.Empty : AgencyName(reg),
                PeriodLabel = SalesTaxPeriods.NameOf(row.Period, row.Frequency),
                PeriodStart = Day(row.Period.Start),
                PeriodEnd = Day(row.Period.End),
                DueDate = row.Period.DueDate is { } due ? Day(due) : null,
                Currency = currency,
                Collected = Round(collected, decimals),
                Refunded = Round(refunded, decimals),
                Claimable = Round(claimable, decimals),
                Owed = Round(owed, decimals),
                Filed = row.Filing != null,
                Locked = row.Filing is { Unlocked: false },
                FiledOn = row.Filing is { } filed ? Day(filed.PaidDate) : null,
                Status = status,
                Pending = pending
            };
        }

        private SnapReportSet ReportSet(PeriodRange range)
        {
            var service = new AccountingReportDataService(_data, new ReportFilters { StartDate = range.Start, EndDate = range.End })
            {
                SalesTaxRules = _rules
            };
            // The report picks its currency the same way: the company's when every rate it needs is in, otherwise USD.
            var reportCurrency = DisplayCurrency.Resolve(_currency, DisplayCurrency.ReportDates(_data, range.End));
            return new SnapReportSet
            {
                PeriodKey = range.Key,
                From = Day(range.Start),
                To = Day(range.End),
                ProfitAndLoss = Table(service.GetReportData(AccountingReportType.IncomeStatement), reportCurrency),
                BalanceSheet = Table(service.GetReportData(AccountingReportType.BalanceSheet), reportCurrency)
            };
        }

        private static SnapReportTable Table(AccountingTableData table, string currency)
        {
            var symbol = CurrencyInfo.GetByCode(currency).Symbol;
            var result = new SnapReportTable
            {
                Title = table.Title,
                Subtitle = table.Subtitle,
                Currency = currency,
                Footnote = NullIfBlank(table.Footnote)
            };

            foreach (var row in table.Rows)
            {
                SnapReportRowKind? kind = row.RowType switch
                {
                    AccountingRowType.SectionHeader => SnapReportRowKind.Header,
                    AccountingRowType.DataRow => SnapReportRowKind.Row,
                    AccountingRowType.SubtotalRow => SnapReportRowKind.Subtotal,
                    AccountingRowType.TotalRow => SnapReportRowKind.Total,
                    AccountingRowType.GrandTotalRow => SnapReportRowKind.GrandTotal,
                    _ => null
                };
                if (kind is not { } rowKind)
                    continue;

                // A heading's value column holds a caption such as "Amount", not a figure.
                var amount = rowKind == SnapReportRowKind.Header ? null : NullIfBlank(row.Values.LastOrDefault());
                result.Rows.Add(new SnapReportRow
                {
                    Label = row.Label,
                    Amount = amount,
                    Value = ParseAmount(amount, symbol),
                    Level = row.IndentLevel,
                    Kind = rowKind,
                    IsTotal = rowKind is SnapReportRowKind.Subtotal or SnapReportRowKind.Total or SnapReportRowKind.GrandTotal
                });
            }
            return result;
        }

        /// <summary>Reads back an amount the reports wrote, such as "$1,234.56", "($50.00)" or "-$5.00", or null for text such as "Pending".</summary>
        private static decimal? ParseAmount(string? text, string symbol)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var value = text.Trim();
            var negative = false;
            if (value.StartsWith('(') && value.EndsWith(')'))
            {
                negative = true;
                value = value[1..^1].Trim();
            }
            if (value.StartsWith('-'))
            {
                negative = !negative;
                value = value[1..];
            }
            if (symbol.Length > 0 && value.StartsWith(symbol, StringComparison.Ordinal))
                value = value[symbol.Length..];
            if (value.StartsWith('-'))
            {
                negative = !negative;
                value = value[1..];
            }

            if (!decimal.TryParse(value.Replace(",", string.Empty).Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
                return null;
            return negative ? -amount : amount;
        }

        #endregion

        #region Lists

        private SnapLists ListsSection()
        {
            var expenses = _data.Expenses.Where(e => e.Date >= _historyFrom || (e.IsBill && !e.IsPaid));
            var revenues = _data.Revenues.Where(r => r.Date >= _historyFrom || !RevenueAggregator.IsCollected(r));
            var paymentsByInvoice = _data.Payments.Where(p => !string.IsNullOrEmpty(p.InvoiceId)).ToLookup(p => p.InvoiceId);

            var transactions = expenses.Select(ExpenseRow)
                .Concat(revenues.Select(RevenueRow))
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.Id, StringComparer.Ordinal)
                .ThenBy(t => t.Kind)
                .ToList();

            return new SnapLists
            {
                Transactions = transactions,
                Invoices = _data.Invoices
                    .Where(i => i.IssueDate >= _historyFrom || i.Status == InvoiceStatus.Draft || IsOwing(i))
                    .OrderByDescending(i => i.IssueDate)
                    .ThenByDescending(i => i.Id, StringComparer.Ordinal)
                    .Select(i => InvoiceRow(i, paymentsByInvoice[i.Id]))
                    .ToList(),
                Quotes = _data.Quotes
                    .Where(q => q.IssueDate >= _historyFrom || q.Status is QuoteStatus.Draft or QuoteStatus.Sent)
                    .OrderByDescending(q => q.IssueDate)
                    .ThenByDescending(q => q.Id, StringComparer.Ordinal)
                    .Select(QuoteRow)
                    .ToList(),
                Customers = CustomerRows(),
                Suppliers = SupplierRows(),
                Products = ProductRows(),
                Categories = _data.Categories
                    .OrderBy(c => c.Type)
                    .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(c => c.Id, StringComparer.Ordinal)
                    .Select(c => new SnapCategory
                    {
                        Id = c.Id,
                        Name = c.Name,
                        Type = c.Type.ToString(),
                        ParentId = NullIfBlank(c.ParentId),
                        Color = NullIfBlank(c.Color),
                        Icon = NullIfBlank(c.Icon)
                    })
                    .ToList(),
                Trips = _data.Trips
                    .Where(t => t.Date >= _historyFrom)
                    .OrderByDescending(t => t.Date)
                    .ThenByDescending(t => t.Id, StringComparer.Ordinal)
                    .Select(TripRow)
                    .ToList(),
                Cars = _data.Cars
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(c => c.Id, StringComparer.Ordinal)
                    .Select(c => new SnapCar { Id = c.Id, Name = c.Name, Kind = c.Kind.ToString(), OwnerName = NullIfBlank(c.OwnerName) })
                    .ToList(),
                PayRuns = _data.PayRuns
                    .Where(r => r.PayDate >= _historyFrom)
                    .OrderByDescending(r => r.PayDate)
                    .ThenByDescending(r => r.Id, StringComparer.Ordinal)
                    .Select(PayRunRow)
                    .ToList(),
                Employees = _data.Employees
                    .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.Id, StringComparer.Ordinal)
                    .Select(EmployeeRow)
                    .ToList(),
                Receipts = ReceiptRows(transactions),
                RecentActivity = RecentActivity()
            };
        }

        private static bool IsOwing(Invoice invoice) =>
            invoice.Status is not (InvoiceStatus.Paid or InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff)
            && Math.Round(invoice.Balance, 2, MidpointRounding.AwayFromZero) > 0;

        private SnapTransaction ExpenseRow(Expense expense)
        {
            var supplier = string.IsNullOrEmpty(expense.SupplierId) ? null : _data.GetSupplier(expense.SupplierId);
            var row = TransactionRow(expense, SnapTransactionKind.Expense, expense.SupplierId, supplier?.Name, "Expense");
            row.IsBill = expense.IsBill;
            row.IsPaid = expense.IsPaid;
            row.DueDate = expense.DueDate is { } due ? Day(due) : null;
            row.PaidDate = expense.PaidDate is { } paid ? Day(paid) : null;
            if (_wageIds.Contains(expense.Id))
            {
                // Each wage expense is one person's net pay, so the phone sees only that it is wages.
                row.IsWages = true;
                row.Description = Wages;
                row.Lines = [];
                row.Notes = null;
            }
            return row;
        }

        private SnapTransaction RevenueRow(Revenue revenue)
        {
            var customer = string.IsNullOrEmpty(revenue.CustomerId) ? null : _data.GetCustomer(revenue.CustomerId);
            var row = TransactionRow(revenue, SnapTransactionKind.Revenue, revenue.CustomerId, customer?.Name, "Revenue");
            row.IsPaid = RevenueAggregator.IsCollected(revenue);
            row.PaymentStatus = revenue.PaymentStatus.ToString();
            row.InvoiceId = NullIfBlank(revenue.InvoiceId);
            return row;
        }

        private SnapTransaction TransactionRow(Transaction t, SnapTransactionKind kind, string? counterpartyId, string? counterpartyName, string receiptType)
        {
            var conversion = ConversionOf(t.OriginalCurrency, t.Total, t.IsPendingConversion, t.EffectiveTotalUSD, t.Date);
            var category = CategoryOfFirstLine(t);
            var receipts = ReceiptsOf(t, receiptType);
            return new SnapTransaction
            {
                Id = t.Id,
                Kind = kind,
                Date = Day(t.Date),
                Description = DescriptionOf(t),
                CounterpartyId = NullIfBlank(counterpartyId),
                CounterpartyName = NullIfBlank(counterpartyName),
                CategoryId = category?.Id,
                CategoryName = category?.Name ?? Uncategorized,
                Lines = t.LineItems.Select(li => LineRow(li, conversion)).ToList(),
                Subtotal = conversion.Apply(t.BeforeTax(t.Amount)),
                Tax = conversion.Apply(t.TaxAmount),
                Shipping = conversion.Apply(t.ShippingCost),
                Discount = conversion.Apply(t.Discount),
                Fee = conversion.Apply(t.Fee),
                Total = conversion.Apply(t.Total),
                TaxParts = t.TaxParts.Select(p => TaxPartRow(p, conversion)).ToList(),
                Currency = t.OriginalCurrency,
                OriginalTotal = Round(t.Total, DecimalsOf(t.OriginalCurrency)),
                Pending = conversion.Pending,
                PaymentMethod = t.PaymentMethod.ToString(),
                PaymentMethodLabel = t.PaymentMethod.GetDisplayName(),
                Notes = NullIfBlank(t.Notes),
                ReceiptIds = receipts.Select(r => r.Id).ToList(),
                HasReceipt = receipts.Count > 0,
                ReceiptFileName = receipts.Select(r => NullIfBlank(r.FileName)).FirstOrDefault(name => name != null),
                NeedsReview = t.NeedsReview,
                PhoneUid = t.PhoneUid
            };
        }

        /// <summary>The documents kept with a record, as <see cref="CompanyData.ReceiptsFor"/> finds them, from a lookup built once.</summary>
        private List<Receipt> ReceiptsOf(Transaction t, string transactionType)
        {
            var documents = _receiptsByTransaction[t.Id]
                .Where(r => r.TransactionType == transactionType || string.IsNullOrEmpty(r.TransactionType))
                .OrderBy(r => r.CreatedAt)
                .ToList();
            if (!string.IsNullOrEmpty(t.ReceiptId) && documents.All(r => r.Id != t.ReceiptId) && _data.GetReceipt(t.ReceiptId) is { } named)
                documents.Insert(0, named);
            return documents;
        }

        private Category? CategoryOfFirstLine(Transaction t)
        {
            var productId = t.LineItems.FirstOrDefault()?.ProductId;
            var categoryId = string.IsNullOrEmpty(productId) ? null : _data.GetProduct(productId)?.CategoryId;
            return string.IsNullOrEmpty(categoryId) ? null : _data.GetCategory(categoryId);
        }

        private string DescriptionOf(Transaction t)
        {
            if (!string.IsNullOrWhiteSpace(t.Description))
                return t.Description.Trim();
            var line = t.LineItems.FirstOrDefault();
            if (line == null)
                return string.Empty;
            if (!string.IsNullOrWhiteSpace(line.Description))
                return line.Description.Trim();
            return string.IsNullOrEmpty(line.ProductId) ? string.Empty : _data.GetProduct(line.ProductId)?.Name ?? string.Empty;
        }

        private SnapLine LineRow(LineItem line, Conversion conversion) => new()
        {
            ProductId = NullIfBlank(line.ProductId),
            ProductName = string.IsNullOrEmpty(line.ProductId) ? null : _data.GetProduct(line.ProductId)?.Name,
            Description = line.Description,
            Quantity = line.Quantity,
            Unit = NullIfBlank(line.Unit),
            UnitPrice = conversion.ApplyPrice(line.UnitPrice),
            Discount = conversion.Apply(line.Discount),
            Amount = conversion.Apply(line.Subtotal)
        };

        private static SnapTaxPart TaxPartRow(RecordedTaxPart part, Conversion conversion) => new()
        {
            Name = part.Name,
            Percent = part.Percent,
            Amount = conversion.Apply(part.Amount)
        };

        private SnapInvoice InvoiceRow(Invoice invoice, IEnumerable<Payment> payments)
        {
            var conversion = ConversionOf(invoice.OriginalCurrency, invoice.Total, invoice.IsPendingConversion, invoice.EffectiveTotalUSD, invoice.IssueDate);
            var status = InvoiceTotalsService.DisplayStatus(invoice);
            var subtotal = Math.Max(0m, invoice.Subtotal);
            var fee = InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);
            return new SnapInvoice
            {
                Id = invoice.Id,
                Number = invoice.InvoiceNumber,
                CustomerId = invoice.CustomerId,
                CustomerName = _data.GetCustomer(invoice.CustomerId)?.Name ?? string.Empty,
                IssueDate = Day(invoice.IssueDate),
                DueDate = Day(invoice.DueDate),
                Status = status.ToString(),
                StatusLabel = status.ToDisplayText(),
                IsDraft = invoice.Status == InvoiceStatus.Draft,
                IsOpen = invoice.Status != InvoiceStatus.Draft && IsOwing(invoice),
                IsOverdue = invoice.IsOverdue,
                Lines = invoice.LineItems.Select(li => LineRow(li, conversion)).ToList(),
                Subtotal = conversion.Apply(invoice.Subtotal),
                Discount = conversion.Apply(InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent)),
                Shipping = conversion.Apply(invoice.ShippingAmount),
                Fee = conversion.Apply(fee),
                FeeLabel = fee == 0 ? null : FeeLabelOf(invoice),
                Tax = conversion.Apply(invoice.TaxAmount),
                TaxParts = invoice.TaxParts.Select(p => TaxPartRow(p, conversion)).ToList(),
                Deposit = conversion.Apply(invoice.SecurityDeposit),
                Total = conversion.Apply(invoice.Total),
                AmountPaid = conversion.Apply(invoice.NetPaid),
                Balance = conversion.Apply(invoice.Balance),
                Payments = payments
                    .OrderBy(p => p.Date)
                    .ThenBy(p => p.CreatedAt)
                    .Select(p => PaymentRow(p, conversion))
                    .ToList(),
                History = invoice.History.Select(HistoryRow).ToList(),
                Notes = NullIfBlank(invoice.Notes),
                Revision = InvoiceRevision(invoice),
                Currency = invoice.OriginalCurrency,
                OriginalTotal = Round(invoice.Total, DecimalsOf(invoice.OriginalCurrency)),
                OriginalBalance = Round(invoice.Balance, DecimalsOf(invoice.OriginalCurrency)),
                Pending = conversion.Pending,
                PhoneUid = invoice.PhoneUid
            };
        }

        /// <summary>The fee's name as the printed invoice gives it, with its percentage when it is one.</summary>
        private static string FeeLabelOf(Invoice invoice)
        {
            var label = string.IsNullOrWhiteSpace(invoice.CustomFeeLabel) ? "Fee" : invoice.CustomFeeLabel.Trim();
            return invoice.CustomFeeIsPercent ? $"{label} ({invoice.CustomFeeAmount.ToString(CultureInfo.InvariantCulture)}%)" : label;
        }

        /// <summary>A payment in the invoice's conversion, so the payments on an invoice add up to what it shows as paid; refunds, credit notes and write-offs are below zero as stored.</summary>
        private static SnapPayment PaymentRow(Payment payment, Conversion conversion) => new()
        {
            Id = payment.Id,
            Date = Day(payment.Date),
            Amount = conversion.Apply(payment.Amount),
            PaymentMethod = payment.PaymentMethod.ToString(),
            PaymentMethodLabel = payment.PaymentMethod.GetDisplayName(),
            Reference = NullIfBlank(payment.ReferenceNumber),
            Notes = NullIfBlank(payment.Notes),
            IsRefund = payment.IsRefund,
            IsCreditNote = payment.IsCreditNote,
            IsBadDebt = payment.IsBadDebt,
            IsOnline = payment.Source == PaymentSource.Online,
            PhoneUid = payment.PhoneUid
        };

        private static SnapHistoryEntry HistoryRow(InvoiceHistoryEntry entry) => new()
        {
            Action = entry.Action,
            At = Utc(entry.Timestamp),
            Details = NullIfBlank(entry.Details)
        };

        private SnapQuote QuoteRow(Quote quote)
        {
            var conversion = NativeConversionOf(quote.OriginalCurrency, quote.Total, quote.IssueDate);
            return new SnapQuote
            {
                Id = quote.Id,
                Number = quote.QuoteNumber,
                CustomerId = quote.CustomerId,
                CustomerName = _data.GetCustomer(quote.CustomerId)?.Name ?? string.Empty,
                IssueDate = Day(quote.IssueDate),
                ValidUntil = Day(quote.ValidUntil),
                Status = quote.Status.ToString(),
                StatusLabel = quote.IsExpired ? QuoteStatusExtensions.Expired : quote.Status.ToString(),
                IsExpired = quote.IsExpired,
                Lines = quote.LineItems.Select(li => LineRow(li, conversion)).ToList(),
                Subtotal = conversion.Apply(quote.Subtotal),
                Tax = conversion.Apply(quote.TaxAmount),
                TaxParts = quote.TaxParts.Select(p => TaxPartRow(p, conversion)).ToList(),
                Total = conversion.Apply(quote.Total),
                Notes = NullIfBlank(quote.Notes),
                ConvertedInvoiceId = NullIfBlank(quote.ConvertedInvoiceId),
                History = quote.History.Select(HistoryRow).ToList(),
                Currency = quote.OriginalCurrency,
                OriginalTotal = Round(quote.Total, DecimalsOf(quote.OriginalCurrency)),
                Pending = conversion.Pending
            };
        }

        /// <summary>Customers with what they owe, counted over the dashboard's outstanding invoices so their balances add up to its Outstanding Invoices card.</summary>
        private List<SnapCustomer> CustomerRows()
        {
            var outstanding = DashboardFigures.OutstandingInvoices(_data).ToLookup(i => i.CustomerId);
            var overdue = DashboardFigures.OverdueInvoices(_data).ToLookup(i => i.CustomerId);
            var invoices = _data.Invoices.ToLookup(i => i.CustomerId);
            var sales = _data.Revenues.Where(r => !string.IsNullOrEmpty(r.CustomerId)).ToLookup(r => r.CustomerId!);

            return _data.Customers
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Id, StringComparer.Ordinal)
                .Select(c =>
                {
                    var open = outstanding[c.Id].ToList();
                    var (balance, balanceComplete) = SumBalances(open);
                    var (late, lateComplete) = SumBalances(overdue[c.Id].ToList());
                    var customerSales = sales[c.Id].ToList();
                    var (lifetime, lifetimeComplete) = SumTransactions(customerSales);
                    var lastActivity = customerSales.Select(r => r.Date)
                        .Concat(invoices[c.Id].Where(i => i.Status != InvoiceStatus.Draft).Select(i => i.IssueDate))
                        .Select(d => (DateTime?)d)
                        .Max();
                    return new SnapCustomer
                    {
                        Id = c.Id,
                        Name = c.Name,
                        CompanyName = NullIfBlank(c.CompanyName),
                        Email = NullIfBlank(c.Email),
                        Phone = NullIfBlank(c.Phone),
                        Address = AddressOf(c.Address),
                        Notes = NullIfBlank(c.Notes),
                        Tags = c.Tags.ToList(),
                        Status = c.Status.ToString(),
                        Balance = Round(balance),
                        Overdue = Round(late),
                        OpenInvoiceCount = open.Count,
                        LifetimeSales = Round(lifetime),
                        LastActivity = lastActivity is { } last ? Day(last) : null,
                        Pending = !balanceComplete || !lateComplete || !lifetimeComplete,
                        Defaults = Latest(customerSales) is { } latest ? DefaultsFrom(latest) : null
                    };
                })
                .ToList();
        }

        /// <summary>Suppliers with what they were paid and are owed; a contractor's tax number and legal names never leave the computer.</summary>
        private List<SnapSupplier> SupplierRows()
        {
            var expenses = _data.Expenses.Where(e => !string.IsNullOrEmpty(e.SupplierId)).ToLookup(e => e.SupplierId!);
            var bills = UnpaidBills().Where(e => !string.IsNullOrEmpty(e.SupplierId)).ToLookup(e => e.SupplierId!);
            return _data.Suppliers
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Id, StringComparer.Ordinal)
                .Select(s =>
                {
                    var bought = expenses[s.Id].ToList();
                    var (spent, spentComplete) = SumTransactions(bought);
                    var (owed, owedComplete) = SumTransactions(WithCredits(bills[s.Id]));
                    return new SnapSupplier
                    {
                        Id = s.Id,
                        Name = s.Name,
                        ContactPerson = NullIfBlank(s.ContactPerson),
                        Email = NullIfBlank(s.Email),
                        Phone = NullIfBlank(s.Phone),
                        Address = AddressOf(s.Address),
                        Website = NullIfBlank(s.Website),
                        PaymentTerms = NullIfBlank(s.PaymentTerms),
                        Notes = NullIfBlank(s.Notes),
                        IsContractor = s.IsContractor,
                        TotalSpent = Round(spent),
                        Owed = Round(owed),
                        LastActivity = bought.Count > 0 ? Day(bought.Max(e => e.Date)) : null,
                        Pending = !spentComplete || !owedComplete,
                        Defaults = Latest(bought) is { } latest ? DefaultsFrom(latest) : null
                    };
                })
                .ToList();
        }

        private static T? Latest<T>(IEnumerable<T> records) where T : Transaction => records
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id, StringComparer.Ordinal)
            .FirstOrDefault();

        /// <summary>How a record was filed, so the phone can fill in the next one from the same supplier or customer the same way.</summary>
        private SnapDefaults DefaultsFrom(Transaction t)
        {
            var productId = t.LineItems.FirstOrDefault()?.ProductId;
            var product = string.IsNullOrEmpty(productId) ? null : _data.GetProduct(productId);
            var categoryId = product?.CategoryId;
            var category = string.IsNullOrEmpty(categoryId) ? null : _data.GetCategory(categoryId);
            var taxCodes = new List<string>();
            foreach (var code in t.LineItems.Select(li => li.TaxCodeId).Prepend(t.TaxCodeId))
            {
                if (!string.IsNullOrEmpty(code) && !taxCodes.Contains(code))
                    taxCodes.Add(code);
            }

            return new SnapDefaults
            {
                TransactionId = t.Id,
                Date = Day(t.Date),
                ProductId = product?.Id,
                ProductName = product?.Name,
                CategoryId = category?.Id,
                CategoryName = category?.Name,
                PaymentMethod = t.PaymentMethod.ToString(),
                Currency = t.OriginalCurrency,
                TaxCodeIds = taxCodes
            };
        }

        private static SnapAddress? AddressOf(Address? address)
        {
            if (address == null)
                return null;
            var result = new SnapAddress
            {
                Street = NullIfBlank(address.Street),
                City = NullIfBlank(address.City),
                State = NullIfBlank(address.State),
                PostalCode = NullIfBlank(address.ZipCode),
                Country = NullIfBlank(address.Country)
            };
            return result is { Street: null, City: null, State: null, PostalCode: null, Country: null } ? null : result;
        }

        private List<SnapProduct> ProductRows()
        {
            var stock = _data.Inventory
                .GroupBy(i => i.ProductId)
                .ToDictionary(g => g.Key, g => (InStock: g.Sum(i => i.InStock), Available: g.Sum(i => i.Available)));

            return _data.Products
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Id, StringComparer.Ordinal)
                .Select(p =>
                {
                    var category = string.IsNullOrEmpty(p.CategoryId) ? null : _data.GetCategory(p.CategoryId);
                    var held = stock.TryGetValue(p.Id, out var found) ? found : (InStock: 0m, Available: 0m);
                    return new SnapProduct
                    {
                        Id = p.Id,
                        Name = p.Name,
                        Sku = NullIfBlank(p.Sku),
                        Description = NullIfBlank(p.Description),
                        CategoryId = category?.Id,
                        CategoryName = category?.Name,
                        ItemType = p.ItemType,
                        Type = p.Type.ToString(),
                        UnitPrice = p.UnitPrice,
                        CostPrice = p.CostPrice,
                        Unit = p.UnitOfMeasure,
                        TrackInventory = p.TrackInventory,
                        InStock = p.TrackInventory ? held.InStock : null,
                        Available = p.TrackInventory ? held.Available : null,
                        ReorderPoint = p.ReorderPoint,
                        StockStatus = p.TrackInventory ? StockStatusOf(held.InStock, p.ReorderPoint, p.OverstockThreshold).ToString() : null,
                        Status = p.Status.ToString(),
                        SupplierId = NullIfBlank(p.SupplierId)
                    };
                })
                .ToList();
        }

        /// <summary>The status a stock record works out for itself, applied to the product's stock across every location.</summary>
        private static InventoryStatus StockStatusOf(decimal stock, decimal reorderPoint, decimal overstockThreshold)
        {
            if (stock <= 0)
                return InventoryStatus.OutOfStock;
            if (stock >= overstockThreshold && overstockThreshold > 0)
                return InventoryStatus.Overstock;
            if (stock <= reorderPoint)
                return InventoryStatus.LowStock;
            return InventoryStatus.InStock;
        }

        private SnapTrip TripRow(Trip trip) => new()
        {
            Id = trip.Id,
            Date = Day(trip.Date),
            WhereTo = trip.WhereTo,
            Purpose = trip.Purpose,
            Distance = trip.Distance,
            CarId = NullIfBlank(trip.CarId),
            CarName = string.IsNullOrEmpty(trip.CarId) ? null : _data.Cars.FirstOrDefault(c => c.Id == trip.CarId)?.Name,
            DriverName = NullIfBlank(trip.DriverName),
            IsPaid = !string.IsNullOrEmpty(trip.PaidByExpenseId) || !string.IsNullOrEmpty(trip.PaidByPayRunId),
            PaidAmount = trip.PaidAmount,
            PhoneUid = trip.PhoneUid
        };

        private SnapPayRun PayRunRow(PayRun run) => new()
        {
            Id = run.Id,
            PayDate = Day(run.PayDate),
            PeriodStart = Day(run.PeriodStart),
            PeriodEnd = Day(run.PeriodEnd),
            Status = run.VoidsPayRunId is { Length: > 0 } ? "Reversal" : run.Status.ToString(),
            EmployeeCount = run.Lines.Count,
            TotalGross = Round(run.TotalGross),
            TotalNetPay = Round(run.TotalNetPay),
            TotalWithheld = Round(run.TotalWithheld),
            TotalEmployerShare = Round(run.TotalEmployerShare),
            TotalRemittance = Round(run.TotalRemittance),
            TotalCost = Round(run.TotalCost)
        };

        /// <summary>A person on the payroll by name, pay type and status only; identity numbers, address, tax claims, pay rate and contact details stay on the computer.</summary>
        private SnapEmployee EmployeeRow(Employee employee) => new()
        {
            Id = employee.Id,
            Name = employee.Name,
            Role = employee.PayType == PayType.Hourly ? "Hourly" : "Salaried",
            Status = employee.IsArchived ? "Archived"
                : employee.EndDate is { } left && left.Date <= _today ? "Left"
                : "Active"
        };

        /// <summary>The receipts' details, never their images or the text read off them.</summary>
        private List<SnapReceipt> ReceiptRows(List<SnapTransaction> listed)
        {
            var listedIds = listed.SelectMany(t => t.ReceiptIds).ToHashSet(StringComparer.Ordinal);
            return _data.Receipts
                .Where(r => r.Date >= _historyFrom || listedIds.Contains(r.Id))
                .OrderByDescending(r => r.Date)
                .ThenByDescending(r => r.Id, StringComparer.Ordinal)
                .Select(r => new SnapReceipt
                {
                    Id = r.Id,
                    TransactionId = NullIfBlank(r.TransactionId),
                    TransactionKind = r.TransactionType switch
                    {
                        "Expense" => PhoneRecordKinds.Expense,
                        "Revenue" => PhoneRecordKinds.Revenue,
                        _ => null
                    },
                    FileName = r.FileName,
                    FileType = NullIfBlank(r.FileType),
                    FileSize = r.FileSize,
                    Amount = r.Amount,
                    Date = Day(r.Date),
                    Supplier = NullIfBlank(r.Supplier),
                    Source = r.Source,
                    CreatedAt = Utc(r.CreatedAt),
                    PhoneUid = r.PhoneUid
                })
                .ToList();
        }

        private List<SnapActivity> RecentActivity()
        {
            var recordCreatedAt = _data.Expenses.Select(e => (Key: "Expense:" + e.Id, e.CreatedAt))
                .Concat(_data.Revenues.Select(r => (Key: "Revenue:" + r.Id, r.CreatedAt)))
                .GroupBy(x => x.Key)
                .ToDictionary(g => g.Key, g => Utc(g.First().CreatedAt));

            // A receipt kept with a record shows through that record, unless it was attached to it later on.
            bool ShowsOnItsOwn(Receipt receipt) => string.IsNullOrEmpty(receipt.TransactionId)
                || !recordCreatedAt.TryGetValue($"{receipt.TransactionType}:{receipt.TransactionId}", out var recordAt)
                || Utc(receipt.CreatedAt) > recordAt.AddMinutes(1);

            return _data.Expenses.Select(e => (At: e.CreatedAt, Item: (object)e))
                .Concat(_data.Revenues.Select(r => (At: r.CreatedAt, Item: (object)r)))
                .Concat(_data.Invoices.Select(i => (At: i.CreatedAt, Item: (object)i)))
                .Concat(_data.Payments.Select(p => (At: p.CreatedAt, Item: (object)p)))
                .Concat(_data.Trips.Select(t => (At: t.CreatedAt, Item: (object)t)))
                .Concat(_data.Receipts.Where(ShowsOnItsOwn).Select(r => (At: r.CreatedAt, Item: (object)r)))
                .Select(x => (At: Utc(x.At), x.Item))
                .OrderByDescending(x => x.At)
                .Take(MaxActivity)
                .Select(x => ActivityOf(x.Item, x.At))
                .ToList();
        }

        private SnapActivity ActivityOf(object item, DateTime at)
        {
            switch (item)
            {
                case Expense e:
                {
                    var supplier = string.IsNullOrEmpty(e.SupplierId) ? null : NullIfBlank(_data.GetSupplier(e.SupplierId)?.Name);
                    var description = _wageIds.Contains(e.Id) ? Wages : DescriptionOf(e);
                    return new SnapActivity
                    {
                        At = at, Kind = PhoneRecordKinds.Expense, RecordId = e.Id,
                        Title = supplier ?? (description.Length > 0 ? description : "Expense"),
                        Detail = supplier == null ? null : NullIfBlank(description),
                        Amount = AmountOf(e), FromPhone = e.PhoneUid != null
                    };
                }
                case Revenue r:
                {
                    var customer = string.IsNullOrEmpty(r.CustomerId) ? null : NullIfBlank(_data.GetCustomer(r.CustomerId)?.Name);
                    var description = DescriptionOf(r);
                    return new SnapActivity
                    {
                        At = at, Kind = PhoneRecordKinds.Revenue, RecordId = r.Id,
                        Title = customer ?? (description.Length > 0 ? description : "Revenue"),
                        Detail = customer == null ? null : NullIfBlank(description),
                        Amount = AmountOf(r), FromPhone = r.PhoneUid != null
                    };
                }
                case Invoice i:
                {
                    var conversion = ConversionOf(i.OriginalCurrency, i.Total, i.IsPendingConversion, i.EffectiveTotalUSD, i.IssueDate);
                    return new SnapActivity
                    {
                        At = at, Kind = PhoneRecordKinds.Invoice, RecordId = i.Id,
                        Title = $"Invoice {i.InvoiceNumber}".Trim(),
                        Detail = NullIfBlank(_data.GetCustomer(i.CustomerId)?.Name),
                        Amount = conversion.Pending ? null : conversion.Apply(i.Total), FromPhone = i.PhoneUid != null
                    };
                }
                case Payment p:
                {
                    var invoice = string.IsNullOrEmpty(p.InvoiceId) ? null : _data.GetInvoice(p.InvoiceId);
                    var conversion = invoice != null
                        ? ConversionOf(invoice.OriginalCurrency, invoice.Total, invoice.IsPendingConversion, invoice.EffectiveTotalUSD, invoice.IssueDate)
                        : ConversionOf(p.OriginalCurrency, p.Amount, p.IsPendingConversion, p.EffectiveAmountUSD, p.Date);
                    return new SnapActivity
                    {
                        At = at, Kind = PhoneRecordKinds.Payment, RecordId = p.Id,
                        Title = p.IsBadDebt ? "Written off" : p.IsCreditNote ? "Credit note" : p.IsRefund ? "Refund" : "Payment received",
                        Detail = NullIfBlank(_data.GetCustomer(p.CustomerId)?.Name) ?? NullIfBlank(invoice?.InvoiceNumber),
                        Amount = conversion.Pending ? null : conversion.Apply(Math.Abs(p.Amount)), FromPhone = p.PhoneUid != null
                    };
                }
                case Trip t:
                    return new SnapActivity
                    {
                        At = at, Kind = PhoneRecordKinds.Trip, RecordId = t.Id,
                        Title = string.IsNullOrWhiteSpace(t.WhereTo) ? "Trip" : $"Trip to {t.WhereTo.Trim()}",
                        Detail = MileageLog.FormatDistance(t.Distance, MileageLog.UnitFor(_data)),
                        FromPhone = t.PhoneUid != null
                    };
                case Receipt r:
                    return new SnapActivity
                    {
                        At = at, Kind = PhoneRecordKinds.Receipt, RecordId = r.Id,
                        Title = NullIfBlank(r.Supplier) is { } seller ? $"Receipt from {seller}" : "Receipt",
                        Detail = NullIfBlank(r.FileName),
                        FromPhone = r.PhoneUid != null || r.Source == "Mobile"
                    };
                default:
                    throw new ArgumentException($"No activity for a {item.GetType().Name}.", nameof(item));
            }
        }

        private decimal? AmountOf(Transaction t)
        {
            var conversion = ConversionOf(t.OriginalCurrency, t.Total, t.IsPendingConversion, t.EffectiveTotalUSD, t.Date);
            return conversion.Pending ? null : conversion.Apply(t.Total);
        }

        #endregion

        #region Money

        /// <summary>How one record's amounts reach the company's currency: by the share its converted total is of its own total, so every amount on it uses the rate its total was converted at.</summary>
        private readonly record struct Conversion(decimal Factor, bool Pending, int Decimals)
        {
            public decimal Apply(decimal amount) => Math.Round(amount * Factor, Decimals, MidpointRounding.AwayFromZero);

            /// <summary>A unit price keeps four places, since a price such as 0.125 is real.</summary>
            public decimal ApplyPrice(decimal amount) => Math.Round(amount * Factor, Math.Max(Decimals, 4), MidpointRounding.AwayFromZero);
        }

        /// <summary>A record's conversion as the desktop shows it: its own amount in the company's currency, otherwise its USD total at its date, or left in its own currency while that rate is missing.</summary>
        private Conversion ConversionOf(string originalCurrency, decimal originalTotal, bool pendingConversion, decimal totalUSD, DateTime date)
        {
            if (SameCurrency(originalCurrency))
                return new Conversion(1m, false, _decimals);

            var waiting = new Conversion(1m, true, DecimalsOf(originalCurrency));
            if (pendingConversion)
                return waiting;
            if (originalTotal != 0)
                return DashboardFigures.TryFromUSD(totalUSD, _currency, date, out var converted)
                    ? new Conversion(converted / originalTotal, false, _decimals)
                    : waiting;
            return NativeConversionOf(originalCurrency, 0m, date);
        }

        /// <summary>The conversion of a record kept only in its own currency, such as a quote, at the rate of its date.</summary>
        private Conversion NativeConversionOf(string originalCurrency, decimal originalTotal, DateTime date)
        {
            if (SameCurrency(originalCurrency))
                return new Conversion(1m, false, _decimals);
            // A zero total still needs a rate for its lines, so a round amount stands in for it.
            var basis = originalTotal == 0 ? 1000m : originalTotal;
            return DisplayCurrency.FromNative(basis, originalCurrency, _currency, date.Date) is { } converted
                ? new Conversion(converted / basis, false, _decimals)
                : new Conversion(1m, true, DecimalsOf(originalCurrency));
        }

        private bool SameCurrency(string? currency) => string.Equals(currency, _currency, StringComparison.OrdinalIgnoreCase);

        /// <summary>What invoices still owe in the company's currency, as the dashboard's invoice cards add them up.</summary>
        private (decimal Total, bool Complete) SumBalances(IReadOnlyCollection<Invoice> invoices)
        {
            var complete = DashboardFigures.TrySum(invoices, _currency, i => i.Balance, i => i.OriginalCurrency, i => i.BalanceUSD, i => i.IssueDate, out var total);
            return (total, complete);
        }

        /// <summary>Records' totals in the company's currency, incomplete while any of them waits for its rate.</summary>
        private (decimal Total, bool Complete) SumTransactions<T>(IReadOnlyCollection<T> records) where T : Transaction
        {
            var complete = DashboardFigures.TrySum(records, _currency, t => t.Total, t => t.OriginalCurrency, t => t.EffectiveTotalUSD, t => t.Date, out var total);
            return (total, complete && !records.Any(t => t.IsPendingConversion));
        }

        private decimal Round(decimal amount) => Round(amount, _decimals);

        private static decimal Round(decimal amount, int decimals) => Math.Round(amount, decimals, MidpointRounding.AwayFromZero);

        private static int DecimalsOf(string currency) => CurrencyInfo.GetByCode(currency).DecimalPlaces;

        #endregion

        private static PhoneOpResult CopyResult(PhoneOpResult result) => new()
        {
            OpId = result.OpId,
            Status = result.Status,
            Code = result.Code,
            Message = result.Message,
            RecordKind = result.RecordKind,
            RecordId = result.RecordId,
            RecordLabel = result.RecordLabel,
            At = Utc(result.At)
        };

        private static DateOnly Day(DateTime date) => DateOnly.FromDateTime(date);

        private static DateTime Utc(DateTime value) => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

        private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
