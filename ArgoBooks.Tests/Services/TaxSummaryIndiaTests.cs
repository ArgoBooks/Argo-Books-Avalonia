using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn.India;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>India's Tax Return Summary on ITR-4 and ITR-3, its tax and its advance tax, with the figures of design screens I1 and I2.</summary>
[Collection("ExchangeRateSingleton")]
public class TaxSummaryIndiaTests : IDisposable
{
    /// <summary>The 2026-27 tax year, named by the year it ends in.</summary>
    private const int Year = 2027;

    /// <summary>The day the screens are drawn on: nine months of the year are over.</summary>
    internal static readonly DateTime Today = new(2027, 1, 15);

    private readonly ExchangeRateService? _prior = SetInstance(null);

    public void Dispose() => SetInstance(_prior);

    #region Helpers

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    /// <summary>Caches a rate of one from US dollars to rupees for every date the summary and the Balance Sheet convert at.</summary>
    internal static async Task UseRatesAsync(CompanyData data, int year)
    {
        var service = new ExchangeRateService(new MockPlatformService(), new HttpClient(new OneToOneHandler()));
        SetInstance(service);
        var dates = TaxSummaryService.RateDates(data, year).Concat(DisplayCurrency.ReportDates(data, DateTime.Today)).Select(d => d.Date).Distinct();
        foreach (var date in dates.Where(d => d <= DateTime.Today))
            await service.GetExchangeRateAsync("USD", "INR", date);
    }

    private static CompanyData Company(string? businessType = CompanyInfo.SoleProprietorship)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Localization.Currency = "INR";
        return data;
    }

    private static void Sell(CompanyData data, DateTime date, decimal amount, PaymentMethod method,
        RevenuePaymentStatus status = RevenuePaymentStatus.Paid, decimal costOfGoods = 0m) =>
        data.Revenues.Add(new Revenue
        {
            Id = $"R{data.Revenues.Count + 1}", Date = date, OriginalCurrency = "INR", Subtotal = amount, Total = amount, TotalUSD = amount,
            PaymentMethod = method, PaymentStatus = status,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = amount, CostOfGoodsUSD = costOfGoods == 0m ? null : costOfGoods }]
        });

    private static Expense Spend(CompanyData data, string category, decimal amount, DateTime date)
    {
        var id = "CAT-" + category;
        if (data.GetCategory(id) == null)
        {
            data.Categories.Add(new Category { Id = id, Name = category, Type = CategoryType.Expense });
            data.Products.Add(new Product { Id = "P-" + category, Name = category, CategoryId = id });
        }
        var expense = new Expense
        {
            Id = $"E{data.Expenses.Count + 1}", Date = date, OriginalCurrency = "INR", Amount = amount, Total = amount, TotalUSD = amount,
            PaymentMethod = PaymentMethod.BankTransfer,
            LineItems = [new LineItem { ProductId = "P-" + category, Description = category, Quantity = 1, UnitPrice = amount }]
        };
        data.Expenses.Add(expense);
        return expense;
    }

    private static FixedAsset Asset(string name, decimal cost, DateTime bought, decimal years) => new()
    {
        Id = "AST-" + name, Name = name, Type = AssetType.Equipment, PurchaseDate = bought, Cost = cost, Currency = "INR",
        Method = DepreciationMethod.StraightLine, UsefulLifeYears = years
    };

    /// <summary>
    /// Deshmukh Traders, the design's sample shop: nine months of 2026-27 with ₹1,78,94,400 of sales paid by bank or still owed, ₹7,45,600 in cash,
    /// stock from ₹32 lakh to ₹38.6 lakh, the I1 expense categories, ₹3,40,000 of books depreciation and ₹7,26,500 in the bank and the till.
    /// </summary>
    internal static CompanyData Deshmukh()
    {
        var data = Company();
        for (var month = 4; month <= 12; month++)
        {
            var date = new DateTime(2026, month, 15);
            var last = month == 12;
            Sell(data, date, last ? 19_43_200m : 19_42_400m, PaymentMethod.BankTransfer, costOfGoods: last ? 13_53_600m : 13_53_300m);
            Sell(data, date.AddDays(1), last ? 83_200m : 82_800m, PaymentMethod.Cash);
        }
        Sell(data, new DateTime(2026, 12, 10), 4_12_000m, PaymentMethod.BankTransfer, RevenuePaymentStatus.Pending);

        data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "P-STOCK", InStock = 38_60_000m, UnitCost = 1m });
        data.StockAdjustments.Add(new StockAdjustment
        {
            Id = "ADJ-1", InventoryItemId = "INV-1", AdjustmentType = AdjustmentType.Add, Quantity = 6_60_000m, Timestamp = new DateTime(2026, 6, 1)
        });

        var day = new DateTime(2026, 9, 30);
        Spend(data, "Rent", 4_05_000m, day);
        Spend(data, "Contract work", 1_08_000m, day);
        Spend(data, "Legal and professional fees", 1_35_000m, day);
        Spend(data, "Power and fuel", 75_600m, day);
        Spend(data, "Freight", 3_24_000m, day);
        Spend(data, "Advertising", 2_10_000m, day);
        Spend(data, "Repairs", 92_000m, day);
        Spend(data, "Other expenses", 1_93_650m, day);
        var bill = Spend(data, "Other expenses", 3_08_500m, new DateTime(2026, 12, 1));
        bill.DueDate = new DateTime(2027, 1, 31);
        Spend(data, "Salaries and wages", 22_51_840m, day);
        Spend(data, "Staff PF, ESI and welfare", 1_44_410m, day);

        // ₹20,000 a month for April to December and ₹32,000 a month for August to December.
        data.Assets.Add(Asset("Delivery van", 12_00_000m, new DateTime(2026, 3, 10), 5m));
        data.Assets.Add(Asset("Shop fittings", 9_60_000m, new DateTime(2026, 8, 5), 2.5m));

        data.Settings.OpeningBalance = new OpeningBalance { Amount = -1_35_62_000m, Currency = "INR", Date = new DateTime(2026, 4, 1) };
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 100m, IndiaCashInHand = 42_300m });
        return data;
    }

    private static IndiaTaxLine Line(IndiaTaxReturn summary, string code) =>
        summary.Sections.SelectMany(s => s.Lines).Single(l => l.Code == code);

    private static TaxSummaryYear Inputs(CompanyData data) => data.TaxSummaryYears.Single(y => y.Year == Year);

    #endregion

    [Fact]
    public async Task Deshmukh_PresumptiveScheme_GivesTheI1FiguresOnItr4()
    {
        var data = Deshmukh();
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.False(summary.NeedsRates);
        Assert.Equal(TaxForm.Itr4, summary.Form);
        Assert.True(summary.Presumptive);
        Assert.True(summary.Running);
        Assert.Equal(("E1a", 1_78_94_400m, 2_40_00_000m), Figures(summary, "INbizDigital"));
        Assert.Equal(("E1b", 7_45_600m, 10_00_000m), Figures(summary, "INbizCash"));
        Assert.Equal(("E2a", 10_73_664m, 14_40_000m), Figures(summary, "INbizAt6"));
        Assert.Equal(("E2b", 59_648m, 80_000m), Figures(summary, "INbizAt8"));
        Assert.Equal(("E2c", 11_33_312m, 15_20_000m), Figures(summary, "INbizIncome"));
        Assert.DoesNotContain(summary.Sections.SelectMany(s => s.Lines), l => l.Code == "INbizOther");
        Assert.Equal(new object[] { "₹3 crore", "96%", "6%", "8%" }, summary.FormNote!.Args);
        Assert.Contains(summary.Notes, n => n.Args is [decimal unpaid, _, DateTime by] && unpaid == 4_12_000m && by == new DateTime(2027, 8, 31));
        Assert.Equal(new DateTime(2027, 8, 31), summary.ReturnDue);
        Assert.False(summary.NeedsAudit);
    }

    private static (string Number, decimal? SoFar, decimal? FullYear) Figures(IndiaTaxReturn summary, string code)
    {
        var line = Line(summary, code);
        return (line.Number, line.SoFar, line.FullYear);
    }

    [Fact]
    public async Task Deshmukh_FinancialParticulars_ComeFromTheBalanceSheetWithTheCashEntered()
    {
        var data = Deshmukh();
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.Equal(3_08_500m, Line(summary, "INcreditors").SoFar);
        Assert.Equal(38_60_000m, Line(summary, "INstock").SoFar);
        Assert.Equal(4_12_000m, Line(summary, "INdebtors").SoFar);
        Assert.Equal(6_84_200m, Line(summary, "INbank").SoFar);
        Assert.Equal(42_300m, Line(summary, "INcash").SoFar);
        Assert.Equal(IndiaTaxInput.CashInHand, Line(summary, "INcash").Input);
        Assert.Equal(["E15", "E19", "E20", "E21", "E22"], summary.Sections.Single(s => s.Kind == IndiaTaxSectionKind.Particulars).Lines.Select(l => l.Number));
    }

    [Fact]
    public async Task Deshmukh_Tax_IsTheNewRegimeOnTheFullYearEstimate_PaidByOneDateUnderThePresumptiveScheme()
    {
        var data = Deshmukh();
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.Equal(new IndiaTaxComputation(15_20_000m, 1_08_000m, 0m, 4_320m, 4m, 1_12_320m), summary.Tax);
        Assert.Equal(1_12_320m, Line(summary, "INtaxForYear").FullYear);
        Assert.Equal(1_12_320m, Line(summary, "INstillToPay").FullYear);
        Assert.True(summary.AdvanceTaxDue);
        var only = Assert.Single(summary.Instalments);
        Assert.Equal(new IndiaAdvanceInstalment(new DateTime(2027, 3, 15), 100m, 1_12_320m, 0m, 1_12_320m, null), only);
        Assert.True(summary.CanDownload);
    }

    [Fact]
    public async Task Deshmukh_AdvanceTaxPaid_CountsTowardsTheDateAndTheTaxStillToPay()
    {
        var data = Deshmukh();
        Inputs(data).IndiaTaxCredited = 12_320m;
        Inputs(data).AdvanceTaxPayments.Add(new AdvanceTaxPayment { Date = new DateTime(2027, 3, 10), Amount = 1_00_000m, BsrCode = "0510308", ChallanNumber = "00421" });
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.Equal(1_00_000m, summary.AdvancePaid);
        Assert.Equal(0m, summary.StillToPay);
        var only = Assert.Single(summary.Instalments);
        Assert.Equal((1_00_000m, 1_00_000m, 0m, (DateTime?)new DateTime(2027, 3, 10)), (only.PayByThen, only.Paid, only.StillToPay, only.PaidOn));
        Assert.Equal(12_320m, Line(summary, "INcredited").FullYear);
    }

    [Fact]
    public async Task Deshmukh_PresumptiveOff_ShowsTheBooksOnItr3AndWaitsForTheDepreciation()
    {
        var data = Deshmukh();
        Inputs(data).IndiaPresumptive = false;
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.Equal(TaxForm.Itr3, summary.Form);
        Assert.Equal(IndiaFormReason.OptedOut, summary.Reason);
        Assert.Equal(1_86_40_000m, Line(summary, "INsales").SoFar);
        Assert.Equal(32_00_000m, Line(summary, "INopening").SoFar);
        Assert.Equal(1_28_40_000m, Line(summary, "INpurchases").SoFar);
        Assert.Equal(38_60_000m, Line(summary, "INclosing").SoFar);
        Assert.Equal(64_60_000m, Line(summary, "INgross").SoFar);
        Assert.Equal(22_51_840m, Line(summary, "INsalaries").SoFar);
        Assert.Equal(1_44_410m, Line(summary, "INpf").SoFar);
        Assert.Equal(6_10_150m, Line(summary, "INother").SoFar);
        Assert.Equal(["Contract work", "Other expenses"], Line(summary, "INother").Sources.Select(s => s.Name));
        Assert.Equal(75_600m, Line(summary, "INpower").SoFar);

        var depreciation = Line(summary, "INdepreciation");
        Assert.True(depreciation.IsPending);
        Assert.Equal(IndiaTaxInput.Depreciation, depreciation.Input);
        Assert.Equal(3_40_000m, depreciation.Detail!.Args[0]);
        var net = Line(summary, "INnet");
        Assert.True(net.IsPending);
        Assert.Equal(18_72_000m, net.Detail!.Args[0]);
        Assert.Contains(summary.Problems, p => p.English.StartsWith("Depreciation:", StringComparison.Ordinal));
        Assert.Null(summary.Tax);
        Assert.False(summary.CanDownload);
    }

    [Fact]
    public async Task Deshmukh_BooksWithDepreciationEntered_PaysFourInstalmentsOnTheEstimate()
    {
        var data = Deshmukh();
        Inputs(data).IndiaPresumptive = false;
        Inputs(data).IndiaDepreciation = 3_00_000m;
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.Equal(19_12_000m, Line(summary, "INnet").SoFar);
        // ₹22,12,000 before depreciation over nine months is ₹29,49,333 for the year, ₹30 lakh to two figures, less ₹3 lakh.
        Assert.Equal(27_00_000m, summary.Tax!.Income);
        Assert.Equal(4_05_600m, summary.Tax.Total);
        Assert.Equal([60_840m, 1_82_520m, 3_04_200m, 4_05_600m], summary.Instalments.Select(i => i.PayByThen));
        Assert.Equal([new DateTime(2026, 6, 15), new DateTime(2026, 9, 15), new DateTime(2026, 12, 15), new DateTime(2027, 3, 15)],
            summary.Instalments.Select(i => i.Due));
        Assert.False(summary.NeedsAudit);
        Assert.Equal(new DateTime(2027, 8, 31), summary.ReturnDue);
    }

    [Fact]
    public async Task AnInstalmentPaidLate_IsDoneOnceLaterPaymentsCoverIt_InTheSummaryAndInDueDates()
    {
        var data = Deshmukh();
        Inputs(data).IndiaPresumptive = false;
        Inputs(data).IndiaDepreciation = 3_00_000m;
        Inputs(data).AdvanceTaxPayments.Add(new AdvanceTaxPayment { Date = new DateTime(2026, 9, 10), Amount = 1_82_520m, BsrCode = "0510308", ChallanNumber = "00421" });
        await UseRatesAsync(data, Year);

        var june = IndiaIncomeTax.Build(data, Year, Today).Instalments[0];
        var items = new AdvanceTaxDueDates().DueDates(new DueDateQuery(data, Today, new DateTime(2027, 3, 31))).ToList();

        Assert.Equal((60_840m, 0m, 0m, (DateTime?)new DateTime(2026, 9, 10)), (june.PayByThen, june.Paid, june.StillToPay, june.PaidOn));
        Assert.Equal([new DateTime(2026, 9, 10), new DateTime(2026, 9, 10), null, null], items.Select(i => i.DoneOn));
        Assert.Equal([null, null, 1_21_680m, 2_23_080m], items.Select(i => i.Amount));
    }

    [Fact]
    public async Task InTheYearsFirstMonth_TheEstimateScalesTheDaysSoFarToTheWholeYear()
    {
        var data = Company();
        Sell(data, new DateTime(2026, 4, 5), 5_00_000m, PaymentMethod.BankTransfer);
        await UseRatesAsync(data, Year);
        foreach (var day in Enumerable.Range(1, 10).Select(d => new DateTime(2026, 4, d)))
            await ExchangeRateService.Instance!.GetExchangeRateAsync("USD", "INR", day);

        var summary = IndiaIncomeTax.Build(data, Year, new DateTime(2026, 4, 10));

        // Ten days of the year's 365 at ₹5 lakh is ₹1,82,50,000 for the year, ₹1.9 crore to two figures.
        Assert.Equal(1_90_00_000m, Line(summary, "INbizDigital").FullYear);
    }

    [Fact]
    public async Task AnHufInAProfession_CantUseThePresumptiveSchemeForProfessions()
    {
        var data = Company(CompanyInfo.HinduUndividedFamily);
        data.Settings.Company.India = new CompanyIndia { IsProfession = true };
        for (var month = 4; month <= 12; month++)
            Sell(data, new DateTime(2025, month, 20), 4_00_000m, PaymentMethod.BankTransfer);
        await UseRatesAsync(data, 2026);

        var summary = IndiaIncomeTax.Build(data, 2026, new DateTime(2026, 12, 29));

        Assert.False(summary.CanUsePresumptive);
        Assert.Equal(TaxForm.Itr3, summary.Form);
        Assert.Equal(IndiaFormReason.NotOpenToHuf, summary.Reason);
    }

    [Theory]
    // ₹1.995 crore for the year is under ₹2 crore, though its parts round up to ₹2.09 crore.
    [InlineData(1_35_75_000, 13_87_500)]
    // ₹12.1 lakh of cash is 4.8% of the year's ₹2.52 crore, so the ₹3 crore limit applies, though rounded up it is 5.1%.
    [InlineData(1_80_00_000, 9_07_500)]
    public async Task ThePresumptiveLimits_AreTestedOnTheEstimateBeforeItIsRounded(int digital, int cash)
    {
        var data = Company();
        Sell(data, new DateTime(2026, 4, 15), digital, PaymentMethod.BankTransfer);
        Sell(data, new DateTime(2026, 5, 15), cash, PaymentMethod.Cash);
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.True(summary.CanUsePresumptive);
        Assert.Equal(TaxForm.Itr4, summary.Form);
    }

    [Fact]
    public async Task MissedInstalments_ShowTheAmountOnlyOnTheLatestOneInDueDates()
    {
        var data = Deshmukh();
        Inputs(data).IndiaPresumptive = false;
        Inputs(data).IndiaDepreciation = 3_00_000m;
        await UseRatesAsync(data, Year);

        var items = new AdvanceTaxDueDates().DueDates(new DueDateQuery(data, Today, new DateTime(2027, 3, 31))).ToList();

        Assert.Equal([null, null, 3_04_200m, 4_05_600m], items.Select(i => i.Amount));
        Assert.All(items, i => Assert.Null(i.DoneOn));
    }

    [Fact]
    public async Task BooksWithMuchCashPaidOut_NeedATaxAuditAndAreDueInOctober()
    {
        var data = Deshmukh();
        Inputs(data).IndiaPresumptive = false;
        Inputs(data).IndiaDepreciation = 3_00_000m;
        foreach (var expense in data.Expenses)
            expense.PaymentMethod = PaymentMethod.Cash;
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.True(summary.NeedsAudit);
        Assert.Equal(new DateTime(2027, 10, 31), summary.ReturnDue);
    }

    [Fact]
    public async Task TurnoverOverTheLimit_CantUseThePresumptiveScheme()
    {
        var data = Company();
        for (var month = 4; month <= 12; month++)
            Sell(data, new DateTime(2026, month, 15), 30_00_000m, PaymentMethod.Cash);
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.False(summary.CanUsePresumptive);
        Assert.Equal(TaxForm.Itr3, summary.Form);
        Assert.Equal(IndiaFormReason.OverTurnoverLimit, summary.Reason);
        Assert.Equal("₹2 crore", summary.FormNote!.Args[0]);
    }

    [Fact]
    public async Task Profession_DeclaresHalfItsReceipts_AndAFinishedYearHasOneColumn()
    {
        var data = Company();
        data.Settings.Company.India = new CompanyIndia { IsProfession = true };
        for (var month = 4; month <= 12; month++)
            Sell(data, new DateTime(2025, month, 20), 4_00_000m, PaymentMethod.BankTransfer);
        Sell(data, new DateTime(2026, 2, 20), 4_00_000m, PaymentMethod.Check);
        await UseRatesAsync(data, 2026);

        var summary = IndiaIncomeTax.Build(data, 2026, new DateTime(2026, 12, 29));

        Assert.False(summary.Running);
        Assert.Equal(TaxForm.Itr4, summary.Form);
        Assert.True(summary.Profession);
        Assert.Equal(("E3a", null, 40_00_000m), Figures(summary, "INproDigital"));
        Assert.Equal(("E4", null, 20_00_000m), Figures(summary, "INproIncome"));
        Assert.Equal(2_08_000m, summary.Tax!.Total);
        Assert.Equal(new DateTime(2026, 3, 15), Assert.Single(summary.Instalments).Due);
    }

    [Fact]
    public async Task SmallBusiness_OwesNoAdvanceTax()
    {
        var data = Company();
        Sell(data, new DateTime(2026, 5, 15), 10_00_000m, PaymentMethod.BankTransfer);
        await UseRatesAsync(data, Year);

        var summary = IndiaIncomeTax.Build(data, Year, Today);

        Assert.Equal(0m, summary.Tax!.Total);
        Assert.False(summary.AdvanceTaxDue);
        Assert.Empty(summary.Instalments);
    }

    [Theory]
    [InlineData(12_00_000, false, true, 0)]
    // Marginal relief: ₹10,000 over the rebate's limit pays at most ₹10,000, plus cess.
    [InlineData(12_10_000, false, true, 10_400)]
    [InlineData(15_20_000, false, true, 1_12_320)]
    // An HUF gets no rebate.
    [InlineData(10_00_000, false, false, 41_600)]
    [InlineData(5_00_000, true, true, 0)]
    [InlineData(6_00_000, true, true, 33_800)]
    // Just over ₹50 lakh, the surcharge is cut to the income over ₹50 lakh: ₹10,83,000 tax, ₹7,000 surcharge, ₹43,600 cess.
    [InlineData(50_10_000, false, true, 11_33_600)]
    public void TaxOn_FollowsTheSlabsRebateSurchargeAndCess(decimal income, bool oldRegime, bool individual, decimal expected)
    {
        var rules = IndiaIncomeTaxRulesService.BuiltIn()!.YearOf(new DateTime(2026, 4, 1))!;

        Assert.Equal(expected, IndiaIncomeTax.TaxOn(income, rules, oldRegime, individual).Total);
    }

    [Theory]
    [InlineData(2_38_59_200, 2_40_00_000)]
    [InlineData(9_94_133.33, 10_00_000)]
    [InlineData(29_49_333.33, 30_00_000)]
    [InlineData(0, 0)]
    public void RoundUpTwoFigures_RoundsTheEstimateUp(decimal amount, decimal expected) =>
        Assert.Equal(expected, IndiaIncomeTax.RoundUpTwoFigures(amount));

    [Fact]
    public async Task AdvanceTaxDueDates_GivesTheS23Row()
    {
        var data = Deshmukh();
        await UseRatesAsync(data, Year);

        var items = new AdvanceTaxDueDates().DueDates(new DueDateQuery(data, Today, new DateTime(2027, 3, 31))).ToList();

        var item = Assert.Single(items);
        Assert.Equal("income-tax:advance:2026-27", item.Id);
        Assert.Equal(new DateTime(2027, 3, 15), item.Date);
        Assert.Equal(DueDateKind.IncomeTax, item.Kind);
        Assert.Equal("Advance tax: the whole year", item.What.English);
        Assert.Equal(1_12_320m, item.Amount);
        Assert.Equal(AdvanceTaxDueDates.Opens, item.Opens);
    }

    [Fact]
    public void AdvanceTaxDueDates_IsInTheSharedList_AndGivesNothingOutsideIndia()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";

        Assert.Empty(new AdvanceTaxDueDates().DueDates(new DueDateQuery(data, Today, new DateTime(2027, 3, 31))));
        Assert.Empty(DueDatesService.Shared.Between(data, Today, new DateTime(2027, 3, 31), DueDateKind.IncomeTax));
    }

    [Theory]
    [InlineData(CompanyInfo.SoleProprietorship, null)]
    [InlineData(CompanyInfo.HinduUndividedFamily, null)]
    [InlineData(CompanyInfo.Partnership, OtherTaxReturn.IndiaFirm)]
    [InlineData(CompanyInfo.Llp, OtherTaxReturn.IndiaFirm)]
    [InlineData(CompanyInfo.LimitedCompany, OtherTaxReturn.IndiaCompany)]
    [InlineData(CompanyInfo.Corporation, OtherTaxReturn.IndiaCompany)]
    [InlineData(CompanyInfo.NonProfit, OtherTaxReturn.IndiaNonProfit)]
    public void IndianBusinessTypes_GetTheirReturns(string type, OtherTaxReturn? other)
    {
        Assert.Equal(other, TaxSummaryService.OtherReturnFor("India", type));
        Assert.Equal(other == null ? TaxForm.Itr4 : null, TaxSummaryService.FormFor("India", type));
    }

    [Fact]
    public void Itr3Lines_ComeFromTheRulesFile_AndItsTaxYearStartsInApril()
    {
        var lines = TaxLines.For(TaxForm.Itr3);

        Assert.Contains(lines, l => l.Code == "INother" && l.Number == "46" && l.Pickable);
        Assert.DoesNotContain(lines, l => l.Code == "INbizDigital");
        Assert.Contains(TaxLines.For(TaxForm.Itr4), l => l.Code == "INcash" && l.Number == "E22");
        Assert.Equal(new YearStart(4, 1), TaxFormProfile.For(TaxForm.Itr4).TaxYear);
        Assert.Equal(TaxForm.Itr3, TaxFormProfile.For(TaxForm.Itr4).ChoiceForm);
    }

    [Theory]
    [InlineData("Rent", "INrent")]
    [InlineData("Contract work", "INother")]
    [InlineData("Legal and professional fees", "INprofessional")]
    [InlineData("Power and fuel", "INpower")]
    [InlineData("Freight", "INfreight")]
    [InlineData("Advertising", "INadvertising")]
    [InlineData("Repairs", "INrepairsBuilding")]
    [InlineData("Machine repairs", "INrepairsMachinery")]
    [InlineData("Other expenses", "INother")]
    [InlineData("Salaries and wages", "INsalaries")]
    [InlineData("Staff PF, ESI and welfare", "INpf")]
    [InlineData("ESIC contribution", "INotherFund")]
    [InlineData("Professional tax", "INrates")]
    [InlineData("Vehicle fuel", "INconveyance")]
    [InlineData("Car loan interest", "INinterest")]
    [InlineData("Diwali gifts", "INfestival")]
    [InlineData("Inventory Purchases", "INpurchases")]
    [InlineData("Income Tax", null)]
    [InlineData("TDS", null)]
    [InlineData("GST", null)]
    public void IndianCategories_AreGuessedOntoItr3Lines(string category, string? line) =>
        Assert.Equal(line, TaxLineGuess.For(TaxForm.Itr3, category));

    [Fact]
    public void EveryIndianGuess_IsALineItr3Offers()
    {
        var probes = new[]
        {
            "meal", "interest", "credit card interest", "subcontract", "contractor", "equipment rental", "vehicle", "advertis", "insurance",
            "bank", "property tax", "licen", "legal", "consult", "rent", "repair", "travel", "travel meals", "phone", "power", "utilities", "postage",
            "shipping", "software", "office", "inventory", "materials", "stationery", "supplies", "superannuation", "wage", "commission", "training",
            "parking", "toll", "vehicle loan", "vehicle lease", "mileage paid back", "staff party", "entertainment", "provident fund", "esi", "gratuity",
            "bonus", "welfare", "carriage inward", "foreign travel", "hotel", "conveyance", "donation", "gift", "audit fee", "royalty", "festival",
            "stores and spares", "machine repairs", "contract work", "other expenses"
        };

        var pickable = TaxLines.For(TaxForm.Itr3).Where(l => l.Pickable).Select(l => l.Code).Append(TaxLines.LeftOut).ToHashSet();
        Assert.All(probes.Select(p => TaxLineGuess.For(TaxForm.Itr3, p)).OfType<string>(), code => Assert.Contains(code, pickable));
    }

    [Fact]
    public void Itr3_GuessesLeaveTheOtherFormsAsTheyWere()
    {
        Assert.Equal("9281", TaxLineGuess.For(TaxForm.T2125, "Power and fuel"));
        Assert.Equal("8960", TaxLineGuess.For(TaxForm.T2125, "Machine repairs"));
        Assert.Equal("N20", TaxLineGuess.For(TaxForm.IR3B, "Power"));
        Assert.Equal("C23", TaxLineGuess.For(TaxForm.ScheduleC, "Professional tax"));
    }

    private sealed class OneToOneHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "INR": 1 } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class MockPlatformService : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => Path.GetTempPath();
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) { }
        public bool SupportsFileSystem => false;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "test-machine-id";
        public StringComparer PathComparer => StringComparer.Ordinal;
    }
}
