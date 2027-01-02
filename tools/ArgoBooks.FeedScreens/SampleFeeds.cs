using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.FeedScreens;

/// <summary>One of the design's businesses: who it is, and what its company file holds at the stage a screen shows.</summary>
internal sealed class SampleBusiness
{
    public required string Name { get; init; }
    public required string BusinessType { get; init; }
    public required string Industry { get; init; }
    public required string Country { get; init; }
    public string? Region { get; init; }
    public required string City { get; init; }
    public required string Address { get; init; }
    public required string PostalCode { get; init; }
    public required string Email { get; init; }
    public required string Phone { get; init; }
    public required string Currency { get; init; }
    public required string DateFormat { get; init; }

    /// <summary>Puts the business's categories, connection, bank lines and records into the company file.</summary>
    public required Action<CompanyData> Fill { get; init; }
}

internal enum SquareStage { NotConnected, BeforeSync, Synced, Removed }

internal enum WiseStage { NotConnected, Connected, NeedsApproval }

internal enum QontoStage { NotConnected, Connected, Expired }

/// <summary>
/// The Canadian café on Square, the UK design studio on Wise Business and the French shop on Qonto. Every amount adds up:
/// the café's payouts are its days' takings less Square's fees, and each bank balance is its opening balance plus its lines.
/// </summary>
internal static class SampleFeeds
{
    private const string Prefix = "FEEDS-";

    // The café's own sales stand in for the sample's while a café screen is shown, and the sample's come back after.
    private static List<Revenue>? _sampleRevenues;
    private static readonly HashSet<string> CafeSaleIds = [];

    public static readonly DateTime CafeNow = new(2027, 1, 4, 8, 20, 0);
    public static readonly DateTime CafeRemovedNow = new(2027, 1, 11, 9, 5, 0);
    public static readonly DateTime StudioNow = new(2027, 1, 4, 8, 30, 0);
    public static readonly DateTime StudioApprovalNow = new(2027, 3, 4, 8, 40, 0);
    public static readonly DateTime ShopNow = new(2027, 1, 4, 9, 0, 0);

    /// <summary>The café's Fort Street days from Monday 28 December to Sunday 3 January; it was closed on New Year's Day.</summary>
    public static readonly SquareDay[] CafeDays =
    [
        Day(2026, 12, 28, 162, 1418.50m, 36.40m, 0m, 112.35m),
        Day(2026, 12, 29, 171, 1496.25m, 41.75m, 12.50m, 118.90m),
        Day(2026, 12, 30, 158, 1389.00m, 28.90m, 0m, 104.60m),
        Day(2026, 12, 31, 134, 1176.75m, 22.10m, 0m, 88.15m),
        Day(2027, 1, 2, 196, 1754.50m, 48.60m, 8.75m, 141.25m),
        Day(2027, 1, 3, 181, 1612.25m, 39.20m, 0m, 127.40m)
    ];

    public static readonly DateTime[] CafeClosedDays = [new(2027, 1, 1)];

    private const string SquareDeposit = "SQUARE CANADA DEPOSIT";

    /// <summary>GST at 5% on the day's net sales, and Square's 2.65% on everything taken by card: sales, GST and tips.</summary>
    private static SquareDay Day(int year, int month, int day, int orders, decimal gross, decimal discounts, decimal refunds, decimal tips)
    {
        var net = gross - discounts - refunds;
        var gst = Math.Round(net * 0.05m, 2, MidpointRounding.AwayFromZero);
        var fees = Math.Round((net + gst + tips) * 0.0265m, 2, MidpointRounding.AwayFromZero);
        return new SquareDay(new DateTime(year, month, day), "Fort Street", orders, gross, discounts, refunds, gst, tips, fees);
    }

    private static decimal Takings(SquareDay day) => day.NetSales + day.Tax + day.Tips - day.CardFees;

    /// <summary>Each day's card takings reach the bank the next business day; New Year's Day and the weekend hold the last four days to Monday.</summary>
    public static SquareSyncPreview CafePreview()
    {
        decimal Of(params int[] days) => days.Sum(i => Takings(CafeDays[i]));
        return new SquareSyncPreview("CAD", CafeDays,
        [
            new SquarePayout("po-1229", new DateTime(2026, 12, 29), Of(0), "PAID", SquarePayoutMatch.Matched, new DateTime(2026, 12, 29), SquareDeposit),
            new SquarePayout("po-1230", new DateTime(2026, 12, 30), Of(1), "PAID", SquarePayoutMatch.Matched, new DateTime(2026, 12, 30), SquareDeposit),
            new SquarePayout("po-1231", new DateTime(2026, 12, 31), Of(2), "PAID", SquarePayoutMatch.Matched, new DateTime(2026, 12, 31), SquareDeposit),
            new SquarePayout("po-0104", new DateTime(2027, 1, 4), Of(3, 4, 5), "SENT", SquarePayoutMatch.AwaitingStatement)
        ]);
    }

    public static SampleBusiness Cafe(SquareStage stage) => new()
    {
        Name = "Kettle & Crumb Café",
        BusinessType = CompanyInfo.SoleProprietorship,
        Industry = "Food & Beverage",
        Country = "Canada",
        Region = "BC",
        City = "Victoria",
        Address = "1124 Fort Street",
        PostalCode = "V8V 3K8",
        Email = "hello@kettleandcrumb.ca",
        Phone = "250 555 0143",
        Currency = "CAD",
        DateFormat = "MMM D, YYYY",
        Fill = data => FillCafe(data, stage)
    };

    public static SampleBusiness Studio(WiseStage stage) => new()
    {
        Name = "Lumen Row Studio Ltd",
        BusinessType = CompanyInfo.LimitedCompany,
        Industry = "Design",
        Country = "United Kingdom",
        City = "Bristol",
        Address = "Unit 4, 27 Stokes Croft",
        PostalCode = "BS1 3PY",
        Email = "studio@lumenrow.co.uk",
        Phone = "0117 496 0528",
        Currency = "GBP",
        DateFormat = "DD/MM/YYYY",
        Fill = data => FillStudio(data, stage)
    };

    public static SampleBusiness Shop(QontoStage stage) => new()
    {
        Name = "Maison Corbel",
        BusinessType = CompanyInfo.SoleProprietorship,
        Industry = "Retail",
        Country = "France",
        City = "Lyon",
        Address = "18 rue Auguste Comte",
        PostalCode = "69002",
        Email = "bonjour@maisoncorbel.fr",
        Phone = "04 78 55 01 92",
        Currency = "EUR",
        DateFormat = "DD/MM/YYYY",
        Fill = data => FillShop(data, stage)
    };

    /// <summary>Takes out what an earlier screen put in, so each business starts from the same file.</summary>
    private static void Clear(CompanyData data)
    {
        data.Categories.RemoveAll(c => c.Id.StartsWith(Prefix, StringComparison.Ordinal));
        data.Revenues.RemoveAll(r => r.Id.StartsWith(Prefix, StringComparison.Ordinal) || CafeSaleIds.Contains(r.Id));
        data.Customers.RemoveAll(c => c.Id.StartsWith(Prefix, StringComparison.Ordinal));
        if (_sampleRevenues != null)
        {
            data.Revenues.AddRange(_sampleRevenues);
            _sampleRevenues = null;
        }
        data.Expenses.RemoveAll(e => e.Id.StartsWith(Prefix, StringComparison.Ordinal));
        data.BankImportSessions.Clear();
        data.Settings.Integrations.Square = new SquareIntegrationSettings();
        data.Settings.Integrations.Wise = new BankFeedSettings();
        data.Settings.Integrations.Qonto = new BankFeedSettings { ConversionsAsTransfers = false };
    }

    private static string AddCategory(CompanyData data, string key, string name, CategoryType type)
    {
        var id = Prefix + key;
        data.Categories.Add(new Category { Id = id, Name = name, Type = type });
        return id;
    }

    private static FeedSyncRecord Sync(DateTime at, string outcome, int days = 0, int payouts = 0, int lines = 0, int matched = 0, int receipts = 0) =>
        new() { At = at, Outcome = outcome, Days = days, Payouts = payouts, Lines = lines, Matched = matched, Receipts = receipts };

    #region The café on Square

    private static void FillCafe(CompanyData data, SquareStage stage)
    {
        Clear(data);
        var sales = AddCategory(data, "cafe-sales", "Café sales", CategoryType.Revenue);
        var tips = AddCategory(data, "cafe-tips", "Staff tips", CategoryType.Revenue);
        var fees = AddCategory(data, "cafe-fees", "Card processing fees", CategoryType.Expense);
        data.BankImportSessions.Add(CafeStatement());
        if (stage == SquareStage.NotConnected)
            return;

        var gst = new TaxCodeCatalog(data).ForSales(CafeNow)
            .FirstOrDefault(c => c.Percent == 5m && c.Name.Contains("GST", StringComparison.Ordinal)
                                                  && !c.Name.Contains("PST", StringComparison.Ordinal) && !c.Name.Contains("HST", StringComparison.Ordinal));
        var synced = stage != SquareStage.BeforeSync;
        AddCafeSales(data, synced ? CafeDays[^1].Date : new DateTime(2026, 12, 27), gst?.Id);
        var history = new List<FeedSyncRecord>
        {
            Sync(new DateTime(2026, 12, 28, 7, 58, 0), "imported", days: 6, payouts: 3),
            Sync(new DateTime(2026, 12, 21, 8, 4, 0), "imported", days: 7, payouts: 5),
            Sync(new DateTime(2026, 12, 14, 7, 51, 0), "imported", days: 7, payouts: 5),
            Sync(new DateTime(2026, 12, 10, 13, 2, 0), "failed"),
            Sync(new DateTime(2026, 12, 7, 8, 12, 0), "imported", days: 7, payouts: 5),
            Sync(new DateTime(2026, 11, 30, 8, 0, 0), "imported", days: 7, payouts: 5)
        };
        if (synced)
            history.Insert(0, Sync(CafeNow, "imported", days: 6, payouts: 4));
        if (stage == SquareStage.Removed)
            history.Insert(0, Sync(new DateTime(2027, 1, 11, 8, 0, 0), "ended"));

        data.Settings.Integrations.Square = new SquareIntegrationSettings
        {
            Connected = stage != SquareStage.Removed,
            MerchantName = "Kettle & Crumb Café",
            MerchantId = "ML7KC4Q2V9R1B",
            ConnectionToken = "sample-connection",
            Locations =
            [
                new SquareLocationSetting { Id = "LFORT8QZ3", Name = "Fort Street", Timezone = "America/Vancouver", Included = true },
                new SquareLocationSetting { Id = "LMKT5N2WD", Name = "Saturday market stall", Timezone = "America/Vancouver", Included = false }
            ],
            ImportFrom = new DateTime(2026, 10, 1),
            LastSyncTime = synced ? CafeNow : new DateTime(2026, 12, 28, 7, 58, 0),
            SalesCategoryId = sales,
            TipsCategoryId = tips,
            FeesCategoryId = fees,
            TaxCodes = [new SquareTaxSetting { SquareTaxId = "GST-5", SquareName = "GST", Percentage = 5m, TaxCodeId = gst?.Id }],
            ImportedPayouts = CafePayouts(synced ? CafeNow.Date : new DateTime(2026, 12, 28)),
            SyncHistory = history,
            EndedReason = stage == SquareStage.Removed ? "revoked" : null,
            EndedAt = stage == SquareStage.Removed ? new DateTime(2027, 1, 8, 16, 42, 0) : null
        };
    }

    /// <summary>One sale a day for Fort Street since the café started bringing in its Square sales on 1 October; closed on Christmas Day and New Year's Day.</summary>
    private static void AddCafeSales(CompanyData data, DateTime upTo, string? gstCodeId)
    {
        _sampleRevenues = [.. data.Revenues];
        data.Revenues.Clear();
        var customer = new Customer { Id = Prefix + "cust-square", Name = "Square" };
        data.Customers.Add(customer);
        var number = 40001;
        for (var date = new DateTime(2026, 10, 1); date <= upTo; date = date.AddDays(1))
        {
            if (date is { Month: 12, Day: 25 } or { Month: 1, Day: 1 })
                continue;
            var day = CafeDays.FirstOrDefault(d => d.Date == date) ?? Typical(date);
            var id = $"SAL-{date:yyyy}-{number++:00000}";
            CafeSaleIds.Add(id);
            var revenue = new Revenue
            {
                Id = id, Date = date, Description = "Square sales, Fort Street", CustomerId = customer.Id, Quantity = 1,
                UnitPrice = day.NetSales, Amount = day.NetSales, Subtotal = day.GrossSales, Discount = day.Discounts, TaxRate = 5m,
                TaxAmount = day.Tax, TaxCodeId = gstCodeId, Total = day.NetSales + day.Tax + day.Tips, PaymentMethod = PaymentMethod.Square,
                OriginalCurrency = "CAD", PaymentStatus = RevenuePaymentStatus.Paid, ReferenceNumber = "Square " + date.ToString("yyyy-MM-dd")
            };
            UsdConversion.SetAmounts(revenue, UsdRate("CAD"));
            data.Revenues.Add(revenue);
        }
    }

    /// <summary>A day like the café's others: busier at the weekend, with a little spread from day to day.</summary>
    private static SquareDay Typical(DateTime date)
    {
        var baseline = date.DayOfWeek switch
        {
            DayOfWeek.Saturday => 1720m,
            DayOfWeek.Sunday => 1590m,
            DayOfWeek.Friday => 1510m,
            _ => 1380m
        };
        var gross = baseline + date.DayOfYear * 37 % 180 - 90 + 0.25m * (date.Day % 4);
        var discounts = Math.Round(gross * 0.025m, 2);
        var tips = Math.Round((gross - discounts) * 0.08m, 2);
        return Day(date.Year, date.Month, date.Day, (int)(gross / 8.9m), gross, discounts, 0m, tips);
    }

    /// <summary>One payout each bank business day since the café started bringing in sales on 1 October, with this sync's four at their real amounts.</summary>
    private static List<SquarePayoutRecord> CafePayouts(DateTime upTo)
    {
        DateTime[] bankHolidays = [new(2026, 10, 12), new(2026, 11, 11), new(2026, 12, 25), new(2026, 12, 28), new(2027, 1, 1)];
        var preview = CafePreview();
        var payouts = new List<SquarePayoutRecord>();
        for (var day = new DateTime(2026, 10, 2); day <= upTo; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || bankHolidays.Contains(day))
                continue;
            var amount = preview.Payouts.FirstOrDefault(p => p.ArrivalDate == day)?.Amount
                         ?? 1380m + (day.DayOfYear * 37 % 420);
            payouts.Add(new SquarePayoutRecord
            {
                PayoutId = "po_" + day.ToString("yyyyMMdd"), AmountCents = (long)(amount * 100), Currency = "CAD", ArrivalDate = day
            });
        }
        return payouts;
    }

    /// <summary>The café's chequing account statement for December, imported as a file, with each Square deposit on the day it arrived.</summary>
    private static BankImportSession CafeStatement()
    {
        var preview = CafePreview();
        decimal Payout(int month, int day) => preview.Payouts.First(p => p.ArrivalDate == new DateTime(2026, month, day)).Amount;
        return Statement("cafe", "RBC business chequing, December 2026.csv", null, null, 18640.27m,
        [
            (new DateTime(2026, 12, 1), "ISLAND FARMS DAIRY PAD", -612.40m),
            (new DateTime(2026, 12, 1), "FORT ST HOLDINGS RENT", -3850.00m),
            (new DateTime(2026, 12, 15), "BC HYDRO PAD", -418.66m),
            (new DateTime(2026, 12, 22), SquareDeposit, 1604.38m),
            (new DateTime(2026, 12, 23), SquareDeposit, 1711.92m),
            (new DateTime(2026, 12, 24), SquareDeposit, 1498.05m),
            (new DateTime(2026, 12, 24), "SALT SPRING COFFEE PAD", -1286.25m),
            (new DateTime(2026, 12, 29), SquareDeposit, Payout(12, 29)),
            (new DateTime(2026, 12, 30), SquareDeposit, Payout(12, 30)),
            (new DateTime(2026, 12, 31), SquareDeposit, Payout(12, 31)),
            (new DateTime(2026, 12, 31), "MONTHLY FEE", -24.00m)
        ]);
    }

    #endregion

    #region The design studio on Wise

    private const string Wise = "Wise";

    private static void FillStudio(CompanyData data, WiseStage stage)
    {
        Clear(data);
        var bankFees = AddCategory(data, "studio-bank-fees", "Bank fees", CategoryType.Expense);
        AddCategory(data, "studio-software", "Software subscriptions", CategoryType.Expense);
        AddCategory(data, "studio-travel", "Travel", CategoryType.Expense);
        AddCategory(data, "studio-freelancers", "Freelancers", CategoryType.Expense);
        AddCategory(data, "studio-fonts", "Fonts and stock images", CategoryType.Expense);
        AddCategory(data, "studio-design", "Design services", CategoryType.Revenue);
        if (stage == WiseStage.NotConnected)
            return;

        var approval = stage == WiseStage.NeedsApproval;
        var lastSync = approval ? new DateTime(2027, 3, 3, 8, 10, 0) : new DateTime(2027, 1, 4, 8, 12, 0);
        data.Settings.Integrations.Wise = new BankFeedSettings
        {
            Connected = true,
            HolderName = "Lumen Row Studio Ltd",
            HolderId = "P-48211903",
            ConnectionToken = "sample-connection",
            Accounts =
            [
                new BankFeedAccount { Id = "GBP", BankName = "British pound balance", Name = "Wise GBP", Currency = "GBP", MaskedNumber = "•••• 7731", Balance = 18204.55m },
                new BankFeedAccount { Id = "EUR", BankName = "Euro balance", Name = "Wise EUR", Currency = "EUR", MaskedNumber = "BE71 •••• 4402", Balance = 6911.40m },
                new BankFeedAccount { Id = "USD", BankName = "US dollar balance", Name = "Wise USD", Currency = "USD", MaskedNumber = "•••• 0618", Balance = 2310.08m }
            ],
            ImportFrom = new DateTime(2026, 11, 1),
            LastSyncTime = lastSync,
            FeesCategoryId = bankFees,
            ConversionsAsTransfers = true,
            ApprovedOn = new DateTime(2026, 12, 3, 9, 40, 0),
            SyncHistory = approval
                ?
                [
                    Sync(new DateTime(2027, 3, 4, 8, 11, 0), "approval"),
                    Sync(lastSync, "imported", lines: 3, matched: 2),
                    Sync(new DateTime(2027, 3, 2, 8, 6, 0), "imported", lines: 2, matched: 2),
                    Sync(new DateTime(2027, 3, 1, 8, 9, 0), "imported", lines: 5, matched: 4),
                    Sync(new DateTime(2027, 2, 26, 8, 4, 0), "nothing"),
                    Sync(new DateTime(2027, 2, 25, 8, 7, 0), "imported", lines: 4, matched: 3)
                ]
                :
                [
                    Sync(lastSync, "imported", lines: 3, matched: 1),
                    Sync(new DateTime(2026, 12, 31, 8, 5, 0), "imported", lines: 4, matched: 3),
                    Sync(new DateTime(2026, 12, 24, 8, 9, 0), "imported", lines: 6, matched: 4),
                    Sync(new DateTime(2026, 12, 17, 8, 2, 0), "imported", lines: 9, matched: 7),
                    Sync(new DateTime(2026, 12, 10, 8, 11, 0), "imported", lines: 7, matched: 6),
                    Sync(new DateTime(2026, 12, 3, 9, 40, 0), "imported", lines: 38, matched: 31)
                ],
            EndedReason = approval ? "approval" : null
        };

        // Records in the studio's books that the euro balance's lines are matched to.
        AddRevenue(data, "studio-r1", new DateTime(2026, 12, 1), "Brand identity for Van Doorn Studio, first half", 4800.00m, "EUR");
        AddExpense(data, "studio-e1", new DateTime(2026, 12, 7), "Adobe Creative Cloud, December", 71.39m, "EUR");
        AddExpense(data, "studio-e2", new DateTime(2026, 12, 9), "Hotel Kanaal Amsterdam, client workshop", 236.00m, "EUR");
        AddExpense(data, "studio-e3", new DateTime(2026, 12, 11), "Train tickets, Amsterdam to Schiphol", 19.40m, "EUR");
        AddRevenue(data, "studio-r2", new DateTime(2026, 12, 15), "Packaging illustrations for Atelier Brun", 2250.00m, "EUR");
        AddExpense(data, "studio-e4", new DateTime(2026, 12, 21), "Print proofs, Drukkerij Mols", 128.50m, "EUR");
        AddRevenue(data, "studio-r3", new DateTime(2026, 12, 31), "Brand identity for Van Doorn Studio, second half", 1200.00m, "EUR");
        AddExpense(data, "studio-e5", new DateTime(2027, 1, 4), "Dropbox Business, January", 13.80m, "EUR");

        data.BankImportSessions.Add(Statement("wise-eur", "Wise EUR", "wise:EUR", "EUR", 2069.97m,
        [
            (new DateTime(2026, 12, 1), "Received money from Van Doorn Studio B.V. with reference INV-2026-041", 4800.00m),
            (new DateTime(2026, 12, 7), "Card transaction of 71.39 EUR issued by Adobe", -71.39m),
            (new DateTime(2026, 12, 9), "Card transaction of 236.00 EUR issued by Hotel Kanaal Amsterdam", -236.00m),
            (new DateTime(2026, 12, 10), "Card transaction of 19.40 EUR issued by NS Reizigers", -19.40m),
            (new DateTime(2026, 12, 14), "Converted 3,000.00 EUR to 2,583.60 GBP", -3000.00m),
            (new DateTime(2026, 12, 14), "Wise fee for converting EUR to GBP", -10.86m),
            (new DateTime(2026, 12, 15), "Received money from Atelier Brun SARL with reference FA-1187", 2250.00m),
            (new DateTime(2026, 12, 22), "Card transaction of 57.12 EUR issued by Typewerk Berlin", -57.12m),
            (new DateTime(2027, 1, 2), "Received money from Van Doorn Studio B.V. with reference INV-2026-048", 1200.00m),
            (new DateTime(2027, 1, 4), "Card transaction of 13.80 EUR issued by Dropbox", -13.80m)
        ]));
        data.BankImportSessions.Add(Statement("wise-gbp", "Wise GBP", "wise:GBP", "GBP", 13520.94m,
        [
            (new DateTime(2026, 12, 2), "Received money from Harbour & Finch Ltd with reference LR-0093", 3600.00m),
            (new DateTime(2026, 12, 14), "Converted 3,000.00 EUR to 2,583.60 GBP", 2583.60m),
            (new DateTime(2026, 12, 18), "Sent money to Priya Nair", -1450.00m),
            (new DateTime(2027, 1, 3), "Card transaction of 49.99 GBP issued by Pret A Manger", -49.99m)
        ]));
        data.BankImportSessions.Add(Statement("wise-usd", "Wise USD", "wise:USD", "USD", 505.08m,
        [
            (new DateTime(2026, 12, 10), "Received money from Northwind Labs Inc with reference LR-0095", 1850.00m),
            (new DateTime(2026, 12, 20), "Card transaction of 45.00 USD issued by Figma", -45.00m)
        ]));

        // Both halves of a conversion are money moving between the studio's own balances.
        foreach (var line in data.BankImportSessions.SelectMany(s => s.Lines).Where(l => l.Description.StartsWith("Converted", StringComparison.Ordinal)))
        {
            line.MatchStatus = BankLineMatchStatus.Ignored;
            line.IgnoreReason = line.Amount < 0 ? "Moved to Wise GBP" : "Moved from Wise EUR";
            line.TransferAccountId = line.Amount < 0 ? "wise:GBP" : "wise:EUR";
        }
        foreach (var account in data.Settings.Integrations.Wise.Accounts)
            account.LastSyncTime = lastSync;
    }

    #endregion

    #region The shop on Qonto

    private static void FillShop(CompanyData data, QontoStage stage)
    {
        Clear(data);
        var bankFees = AddCategory(data, "shop-bank-fees", "Bank fees", CategoryType.Expense);
        AddCategory(data, "shop-stock", "Stock purchases", CategoryType.Expense);
        AddCategory(data, "shop-supplies", "Shop supplies", CategoryType.Expense);
        AddCategory(data, "shop-packaging", "Packaging", CategoryType.Expense);
        AddCategory(data, "shop-utilities", "Utilities", CategoryType.Expense);
        AddCategory(data, "shop-sales", "Shop sales", CategoryType.Revenue);
        if (stage == QontoStage.NotConnected)
            return;

        var expired = stage == QontoStage.Expired;
        var lastSync = expired ? new DateTime(2026, 10, 1, 18, 10, 0) : new DateTime(2027, 1, 4, 8, 5, 0);
        data.Settings.Integrations.Qonto = new BankFeedSettings
        {
            Connected = !expired,
            HolderName = "Maison Corbel",
            HolderId = "maison-corbel-4821",
            ConnectionToken = "sample-connection",
            Accounts =
            [
                new BankFeedAccount { Id = "acc-main", BankName = "Compte principal", Name = "Qonto principal", Currency = "EUR", MaskedNumber = "FR76 •••• 4821", Balance = 24318.72m },
                new BankFeedAccount { Id = "acc-tva", BankName = "Réserve TVA", Name = "Qonto réserve TVA", Currency = "EUR", MaskedNumber = "FR76 •••• 9037", Balance = 6450.00m }
            ],
            ImportFrom = new DateTime(2026, 9, 1),
            LastSyncTime = lastSync,
            FeesCategoryId = bankFees,
            ConversionsAsTransfers = false,
            AttachReceipts = true,
            UseBankVat = true,
            IncludePending = false,
            SyncHistory = expired
                ?
                [
                    Sync(new DateTime(2026, 12, 30, 9, 14, 0), "ended"),
                    Sync(lastSync, "imported", lines: 14, matched: 12, receipts: 5),
                    Sync(new DateTime(2026, 9, 30, 17, 48, 0), "imported", lines: 6, matched: 6, receipts: 2),
                    Sync(new DateTime(2026, 9, 29, 18, 20, 0), "imported", lines: 9, matched: 7, receipts: 3),
                    Sync(new DateTime(2026, 9, 26, 16, 2, 0), "nothing"),
                    Sync(new DateTime(2026, 9, 25, 17, 35, 0), "imported", lines: 11, matched: 10, receipts: 4)
                ]
                :
                [
                    Sync(lastSync, "imported", lines: 1, matched: 1),
                    Sync(new DateTime(2027, 1, 3, 17, 40, 0), "nothing"),
                    Sync(new DateTime(2027, 1, 2, 18, 2, 0), "imported", lines: 3, matched: 2, receipts: 2),
                    Sync(new DateTime(2026, 12, 31, 16, 55, 0), "imported", lines: 3, matched: 1, receipts: 1),
                    Sync(new DateTime(2026, 12, 30, 9, 10, 0), "failed"),
                    Sync(new DateTime(2026, 12, 29, 17, 22, 0), "imported", lines: 2, matched: 2)
                ],
            EndedReason = expired ? "expired" : null,
            EndedAt = expired ? new DateTime(2026, 12, 30) : null
        };
        foreach (var account in data.Settings.Integrations.Qonto.Accounts)
            account.LastSyncTime = lastSync;

        AddRevenue(data, "shop-r1", new DateTime(2026, 12, 28), "Card sales, 24 to 27 December", 1284.60m, "EUR");
        AddExpense(data, "shop-e1", new DateTime(2026, 12, 28), "Leroy Merlin, shelf brackets for the window", 86.40m, "EUR");
        AddExpense(data, "shop-e2", new DateTime(2026, 12, 29), "EDF electricity, December", 142.18m, "EUR");
        AddRevenue(data, "shop-r2", new DateTime(2026, 12, 29), "Card sales, 28 December", 962.35m, "EUR");
        AddExpense(data, "shop-e3", new DateTime(2026, 12, 27), "Maison Dufour Céramiques, January stock", 1380.00m, "EUR");
        AddExpense(data, "shop-e4", new DateTime(2027, 1, 2), "La Poste, parcels to customers", 27.60m, "EUR");
        AddRevenue(data, "shop-r3", new DateTime(2026, 12, 31), "Card sales, 29 and 30 December", 1547.90m, "EUR");
        AddRevenue(data, "shop-r4", new DateTime(2027, 1, 2), "Card sales, 31 December", 804.15m, "EUR");
        AddExpense(data, "shop-e5", new DateTime(2027, 1, 4), "URSSAF contributions, quarter 4", 412.00m, "EUR");
        AddExpense(data, "shop-e6", new DateTime(2026, 12, 31), "Gift wrap and ribbon, Papeterie Rivoli", 64.90m, "EUR");

        var main = Statement("qonto-main", "Qonto principal", "qonto:acc-main", "EUR", 21921.02m,
        [
            (new DateTime(2026, 12, 28), "SUMUP PAYOUT", 1284.60m),
            (new DateTime(2026, 12, 28), "LEROY MERLIN LYON 7E", -86.40m),
            (new DateTime(2026, 12, 29), "EDF CLIENTS PARTICULIERS", -142.18m),
            (new DateTime(2026, 12, 29), "SUMUP PAYOUT", 962.35m),
            (new DateTime(2026, 12, 30), "MAISON DUFOUR CERAMIQUES", -1380.00m),
            (new DateTime(2026, 12, 31), "Qonto fees, Smart plan", -34.80m),
            (new DateTime(2026, 12, 31), "SUMUP PAYOUT", 1547.90m),
            (new DateTime(2027, 1, 2), "RAJA EMBALLAGES", -118.32m),
            (new DateTime(2027, 1, 2), "SUMUP PAYOUT", 804.15m),
            (new DateTime(2027, 1, 2), "LA POSTE LYON BELLECOUR", -27.60m),
            (new DateTime(2027, 1, 4), "URSSAF RHONE ALPES", -412.00m)
        ]);
        Attach(main, "LEROY MERLIN LYON 7E", "ticket-leroy-merlin-28-12.jpg");
        Attach(main, "LA POSTE LYON BELLECOUR", "la-poste-02-01.pdf");
        Attach(main, "Qonto fees, Smart plan", "facture-qonto-decembre-2026.pdf");
        Attach(main, "RAJA EMBALLAGES", "facture-raja-FA2027-0012.pdf");
        data.BankImportSessions.Add(main);
        data.BankImportSessions.Add(Statement("qonto-tva", "Qonto réserve TVA", "qonto:acc-tva", "EUR", 4450.00m,
        [
            (new DateTime(2026, 12, 15), "Virement interne depuis Compte principal", 2000.00m)
        ]));
    }

    private static void Attach(BankImportSession session, string description, string fileName)
    {
        var line = session.Lines.First(l => l.Description == description);
        line.Attachments = [new BankLineAttachment { Id = "att-" + line.Id, FileName = fileName }];
    }

    #endregion

    /// <summary>A statement or a connected account's lines, with the running balance after each line.</summary>
    private static BankImportSession Statement(string key, string source, string? feedAccountId, string? currency, decimal opening,
        IReadOnlyList<(DateTime Date, string Description, decimal Amount)> lines)
    {
        var session = new BankImportSession
        {
            Id = Prefix + key,
            ImportedAt = lines.Max(l => l.Date),
            SourceFileName = source,
            FeedAccountId = feedAccountId
        };
        var balance = opening;
        for (var i = 0; i < lines.Count; i++)
        {
            var (date, description, amount) = lines[i];
            balance += amount;
            session.Lines.Add(new BankStatementLine
            {
                Id = $"{Prefix}{key}-{i + 1:00}",
                Date = date,
                Description = description,
                Amount = amount,
                Debit = amount < 0 ? -amount : null,
                Credit = amount > 0 ? amount : null,
                Balance = balance,
                Currency = currency,
                SourceRowIndex = i
            });
        }
        return session;
    }

    private static void AddRevenue(CompanyData data, string key, DateTime date, string description, decimal total, string currency)
    {
        var revenue = new Revenue
        {
            Id = Prefix + key, Date = date, Description = description, Quantity = 1, UnitPrice = total, Amount = total, Subtotal = total,
            Total = total, PaymentMethod = PaymentMethod.BankTransfer, OriginalCurrency = currency, PaymentStatus = RevenuePaymentStatus.Paid
        };
        UsdConversion.SetAmounts(revenue, UsdRate(currency));
        data.Revenues.Add(revenue);
    }

    private static void AddExpense(CompanyData data, string key, DateTime date, string description, decimal total, string currency)
    {
        var expense = new Expense
        {
            Id = Prefix + key, Date = date, Description = description, Quantity = 1, UnitPrice = total, Amount = total,
            Total = total, PaymentMethod = PaymentMethod.DebitCard, OriginalCurrency = currency
        };
        UsdConversion.SetAmounts(expense, UsdRate(currency));
        data.Expenses.Add(expense);
    }

    private static decimal UsdRate(string currency) => currency switch
    {
        "EUR" => 1.08m,
        "GBP" => 1.26m,
        "CAD" => 0.73m,
        _ => 1m
    };
}
