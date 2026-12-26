using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Core.Services.TaxSetAside;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The sample company the app's build makes, and the bank statement the sample offers to try Bank Matching with.</summary>
public class SampleCompanyBuildTests
{
    [Fact]
    public async Task TheAppShipsTheSampleCompanyBuiltFromItsWorkbook()
    {
        var (data, footer, _) = await OpenShippedSampleAsync();

        Assert.Equal("Sample Company", data.Settings.Company.Name);
        Assert.NotEmpty(data.Revenues);
        Assert.NotEmpty(data.Expenses);
        Assert.NotEmpty(data.Quotes);
        Assert.NotEmpty(data.OwnerMoney);
        Assert.NotEmpty(data.Loans);
        Assert.NotEmpty(data.Trips);
        Assert.NotEmpty(data.MileageYears);

        // Stamped with this version, or the app throws the copy away and makes it again on every open.
        Assert.Equal(AppInfo.VersionNumber, footer?.Version);
    }

    [Fact]
    public async Task TheSampleIsASoleProprietorship_WithTheT2125AndTheSetAsideCard()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        var company = data.Settings.Company;

        Assert.Equal(CompanyInfo.SoleProprietorship, company.BusinessType);
        Assert.Contains(company.BusinessType, BusinessTypes.For(company.Country));
        Assert.Equal(TaxForm.T2125, TaxSummaryService.FormFor(data));
        Assert.Null(TaxSummaryService.OtherReturnFor(data));
        Assert.Equal(SetAsideAvailability.Offered, SetAsideForTaxes.Availability(company).Availability);
    }

    [Fact]
    public async Task EverySampleInvoiceListsItsItemsWithTheirTaxCodes()
    {
        var (data, _, _) = await OpenShippedSampleAsync();

        Assert.All(data.Invoices, invoice => Assert.True(InvoiceMath.HasTaxCodes(invoice.LineItems), invoice.Id));
    }

    [Fact]
    public async Task MovingTheSampleLeavesNothingWaitingForARateItHolds()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        Assert.True(SampleCompanyService.TimeShiftSampleData(data));

        // The open fetches the rates for these dates, so each must sit on its stock record's moved date.
        var stockCosts = data.PendingConversions.Where(e => e.TransactionType == PendingConversionType.InventoryItem).ToList();
        Assert.NotEmpty(stockCosts);
        Assert.All(stockCosts, e =>
            Assert.Equal(data.Inventory.Single(i => i.Id == e.TransactionId).LastUpdated, e.TransactionDate));

        SampleCompanyService.ConvertAtShiftedDates(data, (_, _) => 1m);

        // Anything still queued is converted after the sample saves itself, which shows it as edited.
        Assert.Empty(data.PendingConversions);
    }

    [Fact]
    public async Task TheSampleStatementMatchesTheSampleBooks()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);
        ConvertAtOneToOne(data);
        Assert.True(SampleCompanyService.FileSampleReturns(data, DateTime.Today, "CAD", (usd, _) => usd, SalesTaxRulesService.BuiltInOnly()));

        var statement = SampleBankStatement.Build(data, DateTime.Today);
        SampleBankStatement.PairTwins(statement.Lines, statement, data);
        var result = new BankMatchingService().MatchDeterministic(statement.Lines, data, new BankMatchingOptions());

        // One line to confirm, two charges the books are missing, and every other line matched.
        Assert.Equal(1, result.SuggestedCount);
        Assert.Equal(2, result.UnmatchedLineCount);
        Assert.Equal(statement.Lines.Count - 3, statement.Lines.Count(l => l.MatchStatus == BankLineMatchStatus.Matched));
        Assert.NotEmpty(statement.SourcesOfTwins);
        Assert.True(result.AutoMatchedCount > statement.SourcesOfTwins.Count);
    }

    [Fact]
    public async Task TheSampleStatementLeavesOutMoneyNotYetPaid()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        var unpaid = data.Revenues.Where(r => !RevenueAggregator.IsCollected(r)).Select(r => r.Total)
            .Concat(data.Expenses.Where(e => !e.IsPaid).Select(e => -e.Total))
            .ToList();
        Assert.NotEmpty(unpaid);

        var statement = SampleBankStatement.Build(data, DateTime.Today);
        SampleBankStatement.PairTwins(statement.Lines, statement, data);
        var result = new BankMatchingService().MatchDeterministic(statement.Lines, data, new BankMatchingOptions());

        // Besides the unpaid ones, only the newest record, which hasn't cleared, and the one shown by the bank's code wait, and a $0 record moved no money so it is left out.
        Assert.Equal(unpaid.Count + 2, result.UnmatchedBookRecords.Count(r => r.Amount != 0m && r.Type is BookRecordType.Revenue or BookRecordType.Expense));
    }

    [Fact]
    public async Task TheSampleImportStatementNamesOneProductAndOneSupplierOrCustomerPerLine()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);

        var lines = SampleBankStatement.BuildUnrecorded(data, DateTime.Today);

        Assert.Equal(4, lines.Count(l => l.Amount < 0));
        Assert.Equal(2, lines.Count(l => l.Amount > 0));
        foreach (var line in lines)
        {
            var text = MerchantNormalizer.Normalize(line.Description);
            bool Named(string name) => MerchantNormalizer.Normalize(name) is { Length: >= 3 } n && text.Contains(n, StringComparison.Ordinal);

            var kind = line.Amount > 0 ? CategoryType.Revenue : CategoryType.Expense;
            Assert.Single(data.Products.Where(p => p.Type == kind && Named(p.Name)));
            Assert.Single(line.Amount > 0
                ? data.Customers.Select(c => c.Name).Where(Named)
                : data.Suppliers.Select(s => s.Name).Where(Named));
            Assert.InRange(line.Date, DateTime.Today.AddDays(-8), DateTime.Today);
        }
    }

    [Fact]
    public async Task TheSampleHasALogoOnTheCompanyAndItsInvoices()
    {
        var (data, _, logoFile) = await OpenShippedSampleAsync();

        Assert.NotNull(logoFile);
        Assert.NotEmpty(data.InvoiceTemplates);
        Assert.All(data.InvoiceTemplates, t => Assert.Equal(Convert.ToBase64String(logoFile), t.LogoBase64));
    }

    [Fact]
    public async Task TheSampleReceiptsMatchTheirPurchasesAfterTheDatesMove()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);
        SampleReceipts.Attach(data);

        Assert.Equal(6, data.Receipts.Count);
        Assert.Equal(6, data.Receipts.Select(r => r.Supplier).Distinct().Count());
        foreach (var receipt in data.Receipts)
        {
            var expense = Assert.Single(data.Expenses, e => e.Id == receipt.TransactionId);
            Assert.Equal(receipt.Id, expense.ReceiptId);
            Assert.Equal(expense.Total, receipt.Amount);
            Assert.Equal(expense.Date, receipt.Date);
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], Convert.FromBase64String(receipt.FileData!).Take(4));
        }
    }

    [Fact]
    public async Task TheSampleRecurringExpensesArePaidEveryMonthUpToToday()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);

        Assert.Equal(2, data.RecurringTransactions.Count);
        foreach (var schedule in data.RecurringTransactions)
        {
            var paid = data.Expenses.Where(e => e.RecurringScheduleId == schedule.Id).OrderBy(e => e.Date).ToList();
            Assert.InRange(paid.Count, 12, 14);
            Assert.All(paid, e => Assert.False(e.NeedsReview));
            Assert.Equal(paid[0].Date, schedule.StartDate);
            Assert.InRange(schedule.NextDate, DateTime.Today, DateTime.Today.AddDays(31));
        }
    }

    // A line holds its tax rate as a fraction, so 13% is 0.13; a 13 there shows as 1300% on the Tax Summary.
    [Fact]
    public async Task EveryLineInTheSampleHoldsItsTaxRateAsAFraction()
    {
        var (data, _, _) = await OpenShippedSampleAsync();

        var lines = data.Revenues.SelectMany(r => r.LineItems)
            .Concat(data.Expenses.SelectMany(e => e.LineItems))
            .Concat(data.Invoices.SelectMany(i => i.LineItems))
            .Concat(data.RecurringTransactions.SelectMany(r => r.ExpenseTemplate?.LineItems ?? []))
            .ToList();

        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.InRange(line.TaxRate, 0m, 0.5m));
    }

    [Fact]
    public async Task TheShippedSample_FilesQuarterlyWithTheCra_AndClaimsHalfTheTaxOnMeals()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        var rules = SalesTaxRulesService.BuiltInOnly();

        var cra = Assert.Single(data.Settings.Company.SalesTaxRegistrations, r => r.AgencyId == "ca-cra");
        Assert.Equal(SalesTaxFrequency.Quarterly, cra.Frequency);

        var meals = data.Categories.Single(c => c.Type == CategoryType.Expense && c.Name == "Meals and Entertainment");
        var meal = Assert.Single(data.Expenses, e => e.LineItems.Any(l => l.ProductId != null && data.GetProduct(l.ProductId)?.CategoryId == meals.Id));
        Assert.True(meal.TaxAmount > 0);
        Assert.Equal(Math.Round(meal.TaxAmount / 2m, 2, MidpointRounding.AwayFromZero),
            Math.Round(PurchaseTax.Claimable(meal, PurchaseTax.RuleFor(data, rules)), 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public async Task TheSampleFilesEveryReturnPastItsDueDateAndNoOther()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);
        ConvertAtOneToOne(data);

        var rules = SalesTaxRulesService.BuiltInOnly();
        Assert.True(SampleCompanyService.FileSampleReturns(data, DateTime.Today, "CAD", (usd, _) => usd, rules));

        var registrations = data.Settings.Company.SalesTaxRegistrations;
        Assert.Contains(registrations, r => r.AgencyId == "ca-cra");
        foreach (var registration in registrations)
        {
            foreach (var row in SalesTaxPeriods.Rows(data, registration, DateTime.Today, rules))
            {
                var owed = SalesTaxReturns.For(data, registration, row.Period, rules: rules).Owed;
                if (row.Filing is { } filing)
                {
                    Assert.True(row.Period.DueDate < DateTime.Today);
                    Assert.Equal(owed, filing.Amount);
                    Assert.InRange(filing.PaidDate, row.Period.End, row.Period.DueDate!.Value);
                }
                else
                {
                    Assert.True(row.Period.DueDate >= DateTime.Today || owed == 0);
                }
            }
        }

        var cra = registrations.Single(r => r.AgencyId == "ca-cra");
        Assert.Contains(data.SalesTaxFilings, f => f.RegistrationIds.Contains(cra.Id));
        Assert.All(data.SalesTaxFilings, f => Assert.True(f.Unlocked));
        Assert.DoesNotContain(data.Revenues, r => FiledPeriodLock.IsLocked(data, r.Date));
    }

    [Fact]
    public async Task TheSampleSpreadsheetImportsWithoutTheAiAndLinksToTheSamplesOwnRecords()
    {
        var (data, _, _) = await OpenShippedSampleAsync();
        SampleCompanyService.TimeShiftSampleData(data);
        var customers = data.Customers.Count;
        var products = data.Products.Count;
        var revenues = data.Revenues.Count;

        var dir = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, SampleSpreadsheet.FileName);
            var analysis = SampleSpreadsheet.Write(data, DateTime.Today, path);
            var import = new SpreadsheetImportService();

            var validation = await import.ValidateWithMappingsAsync(path, data, analysis);
            Assert.Empty(validation.Errors);
            Assert.False(validation.HasNonAutoFixableIssues);

            var result = await import.ImportWithMappingsAsync(path, data, analysis, new ImportOptions { AutoCreateMissingReferences = true, SkipExistingRecords = true });

            Assert.Equal(3, analysis.Sheets[0].RowCount);
            Assert.Equal(5, analysis.Sheets[1].RowCount);
            Assert.Equal(8, result.TotalImported);
            Assert.Equal(customers + 3, data.Customers.Count);
            Assert.Equal(products, data.Products.Count);
            var orders = data.Revenues.Skip(revenues).ToList();
            Assert.Equal(5, orders.Count);
            Assert.All(orders, order =>
            {
                Assert.Contains(data.Customers.Take(customers), c => c.Id == order.CustomerId);
                Assert.True(order.Total > order.TaxAmount && order.TaxAmount > 0);
                Assert.InRange(order.Date, DateTime.Today.AddDays(-5), DateTime.Today.AddDays(-1));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Stands in for the rates the app fetches when the sample opens, which a test has no connection for.</summary>
    private static void ConvertAtOneToOne(CompanyData data)
    {
        foreach (var revenue in data.Revenues) UsdConversion.Apply(data, revenue, 1m);
        foreach (var expense in data.Expenses) UsdConversion.Apply(data, expense, 1m);
        foreach (var payment in data.Payments) UsdConversion.Apply(data, payment, 1m);
    }

    private static async Task<(CompanyData Data, FileFooter? Footer, byte[]? LogoFile)> OpenShippedSampleAsync()
    {
        await using var resource = typeof(App).Assembly.GetManifestResourceStream("ArgoBooks.Resources.SampleCompany.argo");
        Assert.NotNull(resource);

        var dir = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "Sample Company.argo");
            await using (var file = File.Create(path))
            {
                await resource.CopyToAsync(file);
            }

            var footers = new FooterService();
            var files = new FileService(new CompressionService(), footers);
            var footer = await footers.ReadFooterAsync(path);
            var extracted = await files.OpenCompanyAsync(path);
            try
            {
                var data = await files.LoadCompanyDataAsync(Directory.GetDirectories(extracted).Single());
                var logo = data.Settings.Company.LogoFileName is { } name && File.Exists(Path.Combine(extracted, name))
                    ? await File.ReadAllBytesAsync(Path.Combine(extracted, name))
                    : null;
                return (data, footer, logo);
            }
            finally
            {
                Directory.Delete(extracted, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
