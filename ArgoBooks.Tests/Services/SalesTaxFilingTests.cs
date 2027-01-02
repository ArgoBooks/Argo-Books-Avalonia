using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Sales tax filing periods, what each owes, and how a filed return's payment reaches the books
/// (docs/Calculations.md §17). Every amount is in USD.
/// </summary>
public class SalesTaxFilingTests
{
    private static readonly ReportFilters Year2024 = new()
    {
        StartDate = new DateTime(2024, 1, 1),
        EndDate = new DateTime(2024, 12, 31)
    };

    private static decimal Amount(CompanyData data, AccountingReportType type, string label)
    {
        var report = new AccountingReportDataService(data, Year2024).GetReportData(type);
        var formatted = report.Rows.Single(r => r.Label == label).Values[0];
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') || formatted.StartsWith('-') ? -value : value;
    }

    // A sale in February with 13 tax, and a purchase in March with 5 tax to claim back: 8 owed for Q1.
    private static CompanyData Books()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-1", Date = new DateTime(2024, 2, 10), OriginalCurrency = "USD",
            Amount = 100m, TaxAmount = 13m, Total = 113m, TotalUSD = 113m, PaymentStatus = RevenuePaymentStatus.Paid,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 100m }]
        });
        data.Expenses.Add(new Expense
        {
            Id = "PUR-1", Date = new DateTime(2024, 3, 5), OriginalCurrency = "USD",
            Amount = 50m, TaxAmount = 5m, Total = 55m, TotalUSD = 55m,
            LineItems = [new LineItem { Description = "Paper", Quantity = 1, UnitPrice = 50m }]
        });
        return data;
    }

    private static SalesTaxFiling Filing(DateTime paid) => new()
    {
        Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly,
        PeriodStart = new DateTime(2024, 1, 1), PeriodEnd = new DateTime(2024, 3, 31), DueDate = new DateTime(2024, 4, 30),
        PaidDate = paid, Currency = "USD", Collected = 13m, ClaimedBack = 5m
    };

    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, "2024-05-01", "2024-05-31")]
    [InlineData(SalesTaxFrequency.Quarterly, "2024-04-01", "2024-06-30")]
    [InlineData(SalesTaxFrequency.Yearly, "2024-01-01", "2024-12-31")]
    public void Periods_EndOnTheirLastDay(SalesTaxFrequency frequency, string start, string end)
    {
        var period = SalesTaxPeriods.Containing(new DateTime(2024, 5, 10), frequency);

        Assert.Equal(DateTime.Parse(start), period.Start);
        Assert.Equal(DateTime.Parse(end), period.End);
        Assert.Null(period.DueDate);
    }

    [Fact]
    public void BankLine_MatchesTheReturnItPaid_AndARefundMatchesMoneyIn()
    {
        var data = Books();
        var paid = Filing(new DateTime(2024, 4, 20));
        data.SalesTaxFilings.Add(paid);
        var line = new ArgoBooks.Core.Models.BankMatching.BankStatementLine
        {
            Id = "L1", Date = new DateTime(2024, 4, 20), Amount = -8m, Description = "RECEIVER GENERAL GST"
        };

        var options = new ArgoBooks.Core.Models.BankMatching.BankMatchingOptions();
        var service = new BankMatchingService();
        var candidate = Assert.Single(service.GetManualMatchOptions(line, data, options), c => c.RecordType == BookRecordType.SalesTaxFiling);
        Assert.Equal(-8m, candidate.RecordAmount);
        Assert.Equal("Sales tax", candidate.RecordTypeName);

        service.ConfirmMatch(line, candidate, data);
        Assert.True(paid.BankMatched);

        var moneyIn = new ArgoBooks.Core.Models.BankMatching.BankStatementLine { Id = "L2", Date = paid.PaidDate, Amount = 8m };
        Assert.DoesNotContain(service.GetManualMatchOptions(moneyIn, data, options), c => c.RecordType == BookRecordType.SalesTaxFiling);
    }

    [Fact]
    public async Task Export_WritesEachFiledReturn()
    {
        var data = Books();
        data.SalesTaxFilings.Add(Filing(new DateTime(2024, 4, 20)));
        var path = Path.Combine(Path.GetTempPath(), $"salestax_{Guid.NewGuid():N}.csv");
        try
        {
            await new SpreadsheetExportService().ExportToCsvAsync(path, data, ["Sales Tax Filings"], null, null);
            var rows = CsvReader.ReadAllRows(path, out var headers);
            var row = Assert.Single(rows);
            Assert.Equal("Q1 2024", row[headers.IndexOf("Period")]);
            Assert.Equal("8", row[headers.IndexOf("Amount Paid")].TrimEnd('0').TrimEnd('.'));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SwitchingFrequency_AfterFilingPartOfAPeriod_ListsTheRestOfIt()
    {
        var data = Books();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly,
            PeriodStart = new DateTime(2024, 1, 1), PeriodEnd = new DateTime(2024, 1, 31), DueDate = new DateTime(2024, 2, 29),
            PaidDate = new DateTime(2024, 2, 15), Currency = "USD"
        });

        var rows = SalesTaxPeriods.Rows(data, SalesTaxPeriods.CompanyWide(data, SalesTaxFrequency.Quarterly), new DateTime(2024, 5, 15));

        Assert.Equal(["Q2 2024", "Feb - Mar 2024", "January 2024"], rows.Select(r => SalesTaxPeriods.NameOf(r.Period, r.Frequency)));
        Assert.Equal(8m, SalesTaxPeriods.For(data, rows[1].Period, (usd, _) => usd).Net);
    }

    [Fact]
    public void FilingAPeriodWithFractionsOfACent_LeavesNothingPayable()
    {
        var data = Books();
        data.Revenues[0].TaxAmount = 13.334m;
        data.Revenues[0].Total = 113.334m;
        data.Revenues[0].TotalUSD = 113.334m;
        var filing = Filing(new DateTime(2024, 4, 20));
        filing.Collected = 13.33m;
        data.SalesTaxFilings.Add(filing);

        Assert.DoesNotContain(data.Rows(AccountingReportType.BalanceSheet), r => r.Label == "Sales Tax Payable");
    }

    [Fact]
    public void AustralianYear_RunsJulyToJune_UnlessAnotherStartIsChosen()
    {
        var data = Books();
        data.Settings.Company.Country = "Australia";

        var year = SalesTaxPeriods.Rows(data, SalesTaxPeriods.CompanyWide(data, SalesTaxFrequency.Yearly), new DateTime(2024, 5, 15)).Single();
        Assert.Equal(new DateTime(2023, 7, 1), year.Period.Start);
        Assert.Equal(new DateTime(2024, 6, 30), year.Period.End);
        Assert.Equal(new DateTime(2024, 10, 31), year.Period.DueDate);
        Assert.Equal("2023-24", SalesTaxPeriods.NameOf(year.Period, year.Frequency));

        data.Settings.Company.SalesTaxYearStartMonth = 1;
        Assert.Equal(new DateTime(2024, 1, 1), SalesTaxPeriods.Rows(data, SalesTaxPeriods.CompanyWide(data, SalesTaxFrequency.Yearly), new DateTime(2024, 5, 15)).Single().Period.Start);
    }

    [Fact]
    public void Quarters_CountFromTheTaxYearsStart()
    {
        var quarter = SalesTaxPeriods.Containing(new DateTime(2024, 3, 10), SalesTaxFrequency.Quarterly, yearStartMonth: 2);

        Assert.Equal(new DateTime(2024, 2, 1), quarter.Start);
        Assert.Equal(new DateTime(2024, 4, 30), quarter.End);
        Assert.Equal("Feb - Apr 2024", SalesTaxPeriods.NameOf(quarter, SalesTaxFrequency.Quarterly));

        var january = SalesTaxPeriods.Containing(new DateTime(2025, 1, 10), SalesTaxFrequency.Quarterly, yearStartMonth: 2);
        Assert.Equal(new DateTime(2024, 11, 1), january.Start);
        Assert.Equal(new DateTime(2025, 1, 31), january.End);
    }

    [Fact]
    public void Quarter_OwesTaxCollected_LessTaxClaimedBackOnPurchases()
    {
        var amounts = SalesTaxPeriods.For(Books(), SalesTaxPeriods.Containing(new DateTime(2024, 2, 1), SalesTaxFrequency.Quarterly), (usd, _) => usd);

        Assert.Equal(13m, amounts.Collected);
        Assert.Equal(5m, amounts.ClaimedBack);
        Assert.Equal(8m, amounts.Net);
    }

    [Fact]
    public void FiledReturn_ReplacesThePeriodsItCovers_EvenAtAnotherFrequency()
    {
        var data = Books();
        data.SalesTaxFilings.Add(Filing(new DateTime(2024, 4, 20)));

        var rows = SalesTaxPeriods.Rows(data, SalesTaxPeriods.CompanyWide(data, SalesTaxFrequency.Monthly), new DateTime(2024, 5, 15));

        Assert.Equal(["May 2024", "April 2024", "Q1 2024"], rows.Select(r => SalesTaxPeriods.NameOf(r.Period, r.Frequency)));
        Assert.NotNull(rows[2].Filing);
    }

    [Fact]
    public void PayingTheReturn_TakesItOffSalesTaxPayableAndCash_NotProfit()
    {
        var data = Books();
        var payableBefore = Amount(data, AccountingReportType.BalanceSheet, "Sales Tax Payable");
        var cashBefore = Amount(data, AccountingReportType.BalanceSheet, "Cash (Estimated)");
        var profitBefore = ProfitCalculator.CalculateNetProfitUSD(data, Year2024.StartDate!.Value, Year2024.EndDate!.Value);

        data.SalesTaxFilings.Add(Filing(new DateTime(2024, 4, 20)));

        Assert.Equal(8m, payableBefore);
        Assert.DoesNotContain(data.Rows(AccountingReportType.BalanceSheet), r => r.Label == "Sales Tax Payable");
        Assert.Equal(cashBefore - 8m, Amount(data, AccountingReportType.BalanceSheet, "Cash (Estimated)"));
        Assert.Equal(profitBefore, ProfitCalculator.CalculateNetProfitUSD(data, Year2024.StartDate!.Value, Year2024.EndDate!.Value));
        Assert.Equal(-8m, Amount(data, AccountingReportType.CashFlowStatement, "Sales Tax Paid"));
    }

    [Fact]
    public void Reminder_WaitsUntilAFrequencyIsChosen_AndStopsOnceFiled()
    {
        var data = Books();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "Texas";
        var rules = SalesTaxRulesService.BuiltInOnly();
        var today = new DateTime(2024, 4, 20);

        Assert.Null(SalesTaxPeriods.ComingDue(data, today, rules: rules));

        data.Settings.Company.SalesTaxFrequency = SalesTaxFrequency.Quarterly;
        var due = SalesTaxPeriods.ComingDue(data, today, rules: rules);
        Assert.Equal(new DateTime(2024, 4, 20), due!.Value.Row.Period.DueDate);

        data.SalesTaxFilings.Add(Filing(today));
        Assert.Null(SalesTaxPeriods.ComingDue(data, today, rules: rules));
    }

    [Fact]
    public void Reminder_UsCompanyWithoutAState_HasNoDueDate_AndIsAskedForItsState()
    {
        var data = Books();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.SalesTaxFrequency = SalesTaxFrequency.Quarterly;
        var rules = SalesTaxRulesService.BuiltInOnly();
        var today = new DateTime(2024, 4, 20);

        Assert.True(RegistrationSuggestions.MissingRegion(data.Settings.Company, rules));
        Assert.Null(SalesTaxPeriods.ComingDue(data, today, rules: rules));
        Assert.All(SalesTaxPeriods.Rows(data, SalesTaxPeriods.CompanyWide(data, SalesTaxFrequency.Quarterly, rules), today, rules),
            row => Assert.Null(row.Period.DueDate));

        data.Settings.Company.ProvinceState = "TX";
        Assert.False(RegistrationSuggestions.MissingRegion(data.Settings.Company, rules));
    }

    [Fact]
    public void Reminder_LeavesOutAPeriodThatOwesNothing()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.SalesTaxFrequency = SalesTaxFrequency.Quarterly;
        data.Revenues.Add(new Revenue { Id = "SAL-1", Date = new DateTime(2024, 2, 10), OriginalCurrency = "USD", Amount = 100m, Total = 100m, TotalUSD = 100m });

        Assert.Null(SalesTaxPeriods.ComingDue(data, new DateTime(2024, 4, 20)));
    }
}

/// <summary>Returns filed per registration, their due dates, and what the Balance Sheet still owes across registrations (docs/Calculations.md §17).</summary>
[Collection("ExchangeRateSingleton")]
public class SalesTaxFilingRegistrationTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30));
    private static readonly SalesTaxPeriods.Period Q2 = new(new DateTime(2027, 4, 1), new DateTime(2027, 6, 30), new DateTime(2027, 7, 31));

    private static TaxRegistration Registration(string country, string agencyId) =>
        new() { Id = agencyId + "-reg", Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly, IsHome = true };

    // A BC sale of 100.00 in January 2027 with 5.00 GST owed to CRA and 7.00 PST owed to BC.
    private static (CompanyData Data, TaxRegistration Cra, TaxRegistration Bc) BcCompany()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        TaxRegistration bc = Registration("CA", "ca-bc");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "BC", "CAD", cra, bc);
        SalesTaxSchemesTests.Sale(data, Rules, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15), "CAD");
        return (data, cra, bc);
    }

    private static SalesTaxFiling File(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, string id)
    {
        SalesTaxFiling filing = SalesTaxReturns.NewFiling(data, reg, period, Rules);
        filing.Id = id;
        filing.PaidDate = period.End.AddDays(20);
        data.SalesTaxFilings.Add(filing);
        return filing;
    }

    private static decimal Amount(AccountingTableData report, string label, int column = 0)
    {
        var formatted = report.Rows.Single(r => r.Label == label).Values[column];
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()), System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') || formatted.StartsWith('-') ? -value : value;
    }

    private static AccountingTableData Report(CompanyData data, AccountingReportType type, DateTime end)
    {
        // With no exchange rates loaded every currency counts one for one, whatever rates an earlier test left behind.
        var instance = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        var prior = instance.GetValue(null);
        instance.SetValue(null, null);
        try
        {
            return new AccountingReportDataService(data, new ReportFilters { StartDate = new DateTime(2027, 1, 1), EndDate = end }) { SalesTaxRules = Rules }
                .GetReportData(type);
        }
        finally
        {
            instance.SetValue(null, prior);
        }
    }

    [Fact]
    public void RowsPerRegistration()
    {
        var (data, cra, bc) = BcCompany();
        SalesTaxFiling craQ1 = File(data, cra, Q1, "STX-001");
        SalesTaxFiling bcQ2 = File(data, bc, Q2, "STX-002");
        var today = new DateTime(2027, 8, 15);

        List<SalesTaxPeriods.Row> craRows = SalesTaxPeriods.Rows(data, cra, today, Rules);
        List<SalesTaxPeriods.Row> bcRows = SalesTaxPeriods.Rows(data, bc, today, Rules);

        Assert.Equal([craQ1], craRows.Where(r => r.Filing != null).Select(r => r.Filing));
        Assert.Equal([bcQ2], bcRows.Where(r => r.Filing != null).Select(r => r.Filing));
        Assert.Same(craQ1, craRows.Single(r => r.Period.Start == Q1.Start).Filing);
        Assert.Null(bcRows.Single(r => r.Period.Start == Q1.Start).Filing);
        Assert.Equal(new DateTime(2027, 4, 30), bcRows.Single(r => r.Period.Start == Q1.Start).Period.DueDate);
        Assert.Equal(5.00m, craQ1.Amount);
    }

    [Fact]
    public void UncheckedCountry_NoDueDateNoReminder()
    {
        TaxRegistration egypt = new() { Id = "eg", Country = "EG", AgencyId = "custom:EG", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        CompanyData data = SalesTaxSchemesTests.Company("Egypt", null, "EGP", egypt);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2027, 2, 10), OriginalCurrency = "EGP", Subtotal = 1000m, Total = 1140m, TotalUSD = 1140m,
            TaxAmount = 140m, TaxAmountUSD = 140m, TaxCodeId = "custom:tax-14",
            TaxParts = [new RecordedTaxPart { AgencyId = "custom:EG", PartId = "custom:tax-14", Name = "Tax", Percent = 14m, Taxable = 1000m, Amount = 140m }]
        });
        var today = new DateTime(2027, 6, 15);

        List<SalesTaxPeriods.Row> rows = SalesTaxPeriods.Rows(data, egypt, today, Rules);

        Assert.All(rows, r => Assert.Null(r.Period.DueDate));
        SalesTaxPeriods.Row q1 = rows.Single(r => r.Period.Start == Q1.Start);
        Assert.Null(q1.Filing);
        Assert.True(q1.Period.End < today);
        Assert.Equal(140.00m, SalesTaxPeriods.OwedFor(data, egypt, q1.Period, Rules));
        Assert.Null(SalesTaxPeriods.ComingDue(data, today, rules: Rules));
    }

    [Fact]
    public void ComingDue_NamesTheRegistration()
    {
        var (data, cra, bc) = BcCompany();
        File(data, cra, Q1, "STX-001");

        var due = SalesTaxPeriods.ComingDue(data, new DateTime(2027, 4, 20), rules: Rules);

        Assert.Same(bc, due!.Value.Registration);
        Assert.Equal(Q1.Start, due.Value.Row.Period.Start);
        Assert.Equal(new DateTime(2027, 4, 30), due.Value.Row.Period.DueDate);
    }

    [Fact]
    public void SchemeFilingStoresOwed()
    {
        (CompanyData data, TaxRegistration cra) = SalesTaxSchemesTests.QuickMethodCompany(Rules);
        Expense equipment = SalesTaxSchemesTests.Purchase(data, Rules, "CA:hst-on", 2000.00m, new DateTime(2027, 3, 1), "CAD");
        ExpenseAssetLink.Apply(data, equipment, null, null, true, AssetType.Equipment, 5m, rules: Rules);
        SalesTaxSchemesTests.Purchase(data, Rules, "CA:hst-on", 500.00m, new DateTime(2027, 3, 2), "CAD");

        SalesTaxFiling filing = SalesTaxReturns.NewFiling(data, cra, Q1, Rules);

        Assert.Equal(621.40m, filing.Owed);
        Assert.Equal(621.40m, filing.Amount);
        Assert.Equal([cra.Id], filing.RegistrationIds);
        Assert.Equal("quick", filing.FilingMethodId);
        Assert.Equal(1300.00m, filing.Parts.Single().Collected);
    }

    [Fact]
    public void BalanceSheetPayable_SumsRegistrations()
    {
        var (data, _, _) = BcCompany();
        var end = new DateTime(2027, 3, 31);

        Assert.Equal(12.00m, Amount(Report(data, AccountingReportType.BalanceSheet, end), "GST/HST Payable"));
        Assert.Equal(12.00m, Amount(Report(data, AccountingReportType.SalesTaxLiability, end), "TOTAL", 5));
    }

    [Fact]
    public void BalanceSheetPayable_LessReturnsPaid()
    {
        var (data, cra, _) = BcCompany();
        File(data, cra, Q1, "STX-001");
        var end = new DateTime(2027, 6, 30);

        Assert.Equal(7.00m, Amount(Report(data, AccountingReportType.BalanceSheet, end), "GST/HST Payable"));
        AccountingTableData liability = Report(data, AccountingReportType.SalesTaxLiability, end);
        Assert.Equal(7.00m, Amount(liability, "TOTAL", 5));
        Assert.Equal(0m, Amount(liability, "Canada Revenue Agency Q1 2027", 5));
    }

    [Fact]
    public void BalanceSheetPayable_LessTaxPaidAhead_WhichLocksNothing()
    {
        var (data, cra, _) = BcCompany();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly, PeriodStart = new DateTime(2027, 1, 1), PeriodEnd = new DateTime(2027, 1, 31),
            Currency = "CAD", RegistrationIds = [cra.Id], Owed = 3.00m, PaidAhead = true, PaidDate = new DateTime(2027, 2, 20)
        });
        var end = new DateTime(2027, 3, 31);

        Assert.Equal(9.00m, Amount(Report(data, AccountingReportType.BalanceSheet, end), "GST/HST Payable"));
        Assert.Equal(9.00m, Amount(Report(data, AccountingReportType.SalesTaxLiability, end), "TOTAL", 5));
        Assert.Equal(12.00m, Amount(Report(data, AccountingReportType.BalanceSheet, new DateTime(2027, 2, 15)), "GST/HST Payable"));
        Assert.False(FiledPeriodLock.IsLocked(data, new DateTime(2027, 1, 15)));
        Assert.Empty(SalesTaxPeriods.FilingsOf(data, cra));
    }

    [Fact]
    public void BalanceSheetPayable_CountsASaleWithoutParts()
    {
        var (data, _, _) = BcCompany();
        data.Revenues.Add(new Revenue
        {
            Id = "REV-9", Date = new DateTime(2027, 2, 1), OriginalCurrency = "CAD", Subtotal = 100m, Total = 113m, TotalUSD = 113m,
            TaxAmount = 13m, TaxAmountUSD = 13m
        });
        var end = new DateTime(2027, 3, 31);
        AccountingTableData sheet = Report(data, AccountingReportType.BalanceSheet, end);

        Assert.Equal(25.00m, Amount(sheet, "GST/HST Payable"));
        Assert.Equal(0m, Amount(sheet, "Owner's Equity"));
        Assert.Equal(25.00m, Amount(Report(data, AccountingReportType.SalesTaxLiability, end), "TOTAL", 5));
    }

    [Fact]
    public void CashBasisRow_IsPendingByPaymentDate()
    {
        TaxRegistration zz = new() { Id = "zz", Country = "ZZ", AgencyId = "zz-tax", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, CashBasis = true };
        CompanyData data = SalesTaxSchemesTests.Company("Zedland", null, "EUR", zz);
        var issued = new DateTime(2027, 1, 20);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve("ZZ:standard", issued)!, 1000m, amountIncludesTax: false);
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", IssueDate = issued, DueDate = issued.AddDays(30), OriginalCurrency = "EUR", Subtotal = 1000m, TaxAmount = 200m,
            Total = 1200m, TotalUSD = 1200m, TaxParts = parts
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = issued, OriginalCurrency = "EUR", InvoiceId = "INV-1", Total = 1200m, TotalUSD = 1200m, TaxAmount = 200m,
            TaxAmountUSD = 200m, TaxCodeId = "ZZ:standard", TaxParts = parts.Select(p => p.Clone()).ToList(), PaymentStatus = RevenuePaymentStatus.Paid
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", Date = new DateTime(2027, 5, 10), OriginalCurrency = "USD", Amount = 1300m, AmountUSD = 1300m,
            IsPendingConversion = true
        });

        List<SalesTaxPeriods.Row> rows = SalesTaxPeriods.Rows(data, zz, new DateTime(2027, 8, 15), Rules);

        Assert.False(rows.Single(r => r.Period.Start == Q1.Start).Pending);
        Assert.True(rows.Single(r => r.Period.Start == Q2.Start).Pending);
        Assert.False(SalesTaxPeriods.IsWaitingForRate(data, Q2));
    }

    [Fact]
    public void LegacyFiling_LeavesALaterRegistrationUnfiled()
    {
        var (data, cra, bc) = BcCompany();
        var legacy = File(data, cra, Q1, "STX-001");
        legacy.RegistrationIds = [cra.Id, bc.Id];
        legacy.Parts = [];
        legacy.Owed = null;
        var later = Registration("ZZ", "zz-tax");
        data.Settings.Company.SalesTaxRegistrations.Add(later);

        Assert.Same(legacy, SalesTaxPeriods.Rows(data, cra, new DateTime(2027, 8, 15), Rules).Single(r => r.Period.Start == Q1.Start).Filing);
        Assert.Null(SalesTaxPeriods.Rows(data, later, new DateTime(2027, 8, 15), Rules).Single(r => r.Period.Start == Q1.Start).Filing);
    }

    [Fact]
    public void CashBasisPayable_CountsAnInvoiceOnceWhenItsSaleHasNoParts()
    {
        TaxRegistration zz = new() { Id = "zz", Country = "ZZ", AgencyId = "zz-tax", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, CashBasis = true };
        CompanyData data = SalesTaxSchemesTests.Company("Zedland", null, "USD", zz);
        var issued = new DateTime(2027, 1, 20);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve("ZZ:standard", issued)!, 1000m, amountIncludesTax: false);
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", IssueDate = issued, DueDate = issued.AddDays(30), OriginalCurrency = "USD", Subtotal = 1000m, TaxAmount = 200m,
            Total = 1200m, TotalUSD = 1200m, TaxParts = parts
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = issued, OriginalCurrency = "USD", InvoiceId = "INV-1", Subtotal = 1000m, Total = 1200m, TotalUSD = 1200m,
            TaxAmount = 200m, TaxAmountUSD = 200m, PaymentStatus = RevenuePaymentStatus.Paid
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", Date = new DateTime(2027, 2, 10), OriginalCurrency = "USD", Amount = 1200m, AmountUSD = 1200m
        });

        Assert.Equal(200m, Amount(Report(data, AccountingReportType.SalesTaxLiability, new DateTime(2027, 3, 31)), "TOTAL", 5));
    }

    [Fact]
    public void QuickMethodBalanceSheetBalances()
    {
        (CompanyData data, _) = SalesTaxSchemesTests.QuickMethodCompany(Rules);
        SalesTaxSchemesTests.Purchase(data, Rules, "CA:hst-on", 500.00m, new DateTime(2027, 3, 2), "CAD");

        AccountingTableData sheet = Report(data, AccountingReportType.BalanceSheet, new DateTime(2027, 3, 31));

        Assert.Equal(881.40m, Amount(sheet, "GST/HST Payable"));
        Assert.Equal(0m, Amount(sheet, "Owner's Equity"));
    }
}

internal static class ReportRows
{
    public static List<AccountingRow> Rows(this CompanyData data, AccountingReportType type) =>
        new AccountingReportDataService(data, new ReportFilters { StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 12, 31) })
            .GetReportData(type).Rows;
}
