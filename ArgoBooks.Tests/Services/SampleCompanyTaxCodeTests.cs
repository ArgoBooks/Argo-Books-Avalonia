using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The sample company's sales tax: its registration, a code and parts on every record, and the returns it files for each registration.</summary>
public class SampleCompanyTaxCodeTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly Lazy<Task<CompanyData>> Sample = new(() => BuildAsync(Rules));

    /// <summary>The sample as the app's build makes it, from the workbook, with the given rules in place of the built-in ones.</summary>
    internal static async Task<CompanyData> BuildAsync(SalesTaxRulesService rules, ExchangeRateService? rates = null)
    {
        var path = SampleInventoryResolutionTests.SampleXlsxPath();
        Assert.True(File.Exists(path), $"Sample workbook not found from {Directory.GetCurrentDirectory()}");

        var data = SampleCompanyService.CreateSampleCompanyData(rules);
        await new SpreadsheetImportService(exchangeRateService: rates) { SalesTaxRules = rules }
            .ImportFromExcelAsync(path, data, new ImportOptions { AutoCreateMissingReferences = true });
        SampleCompanyService.CompleteImportedData(data, rules);
        return data;
    }

    private static IEnumerable<(string Id, string? CodeId, decimal Tax, List<RecordedTaxPart> Parts)> Records(CompanyData data) =>
        data.Revenues.Select(r => (r.Id, r.TaxCodeId, r.TaxAmount, r.TaxParts))
            .Concat(data.Expenses.Select(e => (e.Id, e.TaxCodeId, e.TaxAmount, e.TaxParts)))
            .Concat(data.RecurringTransactions.Select(t => t.ExpenseTemplate).OfType<Expense>().Select(e => ("template " + e.Description, e.TaxCodeId, e.TaxAmount, e.TaxParts)))
            // A draft invoice with no lines has nowhere to keep a code, so its parts stand for it.
            .Concat(data.Invoices.Select(i => (i.Id, i.LineItems.Count > 0 ? i.LineItems[0].TaxCodeId : "CA:" + i.TaxParts.FirstOrDefault()?.PartId[3..],
                i.TaxAmount, i.TaxParts)))
            .Concat(data.Quotes.Select(q => (q.Id, q.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(), q.TaxAmount, q.TaxParts)));

    [Fact]
    public async Task TheSample_IsRegisteredWithTheCraQuarterly()
    {
        var data = await Sample.Value;

        var cra = Assert.Single(data.Settings.Company.SalesTaxRegistrations);
        Assert.Equal("CA", cra.Country);
        Assert.Equal("ca-cra", cra.AgencyId);
        Assert.Equal(SalesTaxFrequency.Quarterly, cra.Frequency);
        Assert.Equal(1, cra.YearStartMonth);
        Assert.Equal("regular", cra.FilingMethodId);
        Assert.True(cra.IsHome);
        Assert.Null(data.Settings.Company.SalesTaxFrequency);

        // Already coded, so the update on open leaves it as built.
        Assert.Equal(CompanyManager.TaxCodesHealVersion, data.Settings.TaxCodesHealedVersion);
    }

    [Fact]
    public async Task EverySampleRecord_HasACode_AndPartsAddingUpToItsTax()
    {
        var data = await Sample.Value;
        var catalog = new TaxCodeCatalog(data, Rules);

        var records = Records(data).ToList();
        Assert.True(records.Count > 200);
        Assert.All(records, r =>
        {
            Assert.True(r.CodeId != null, $"{r.Id} has no tax code");
            Assert.StartsWith("CA:", r.CodeId);
            Assert.NotNull(catalog.Resolve(r.CodeId, DateTime.Today));
            Assert.True(TaxPartMath.Tax(r.Parts) == r.Tax, $"{r.Id}: parts {TaxPartMath.Tax(r.Parts)}, tax {r.Tax}");
            Assert.All(r.Parts, p =>
            {
                Assert.Equal("ca-cra", p.AgencyId);
                Assert.True(Math.Abs(TaxPartMath.Round(p.Taxable * p.Percent / 100m) - p.Amount) <= 0.01m,
                    $"{r.Id}: {p.Name} of {p.Amount} is not {p.Percent}% of {p.Taxable}");
            });
        });
        Assert.All(data.Invoices.SelectMany(i => i.LineItems).Concat(data.Quotes.SelectMany(q => q.LineItems)),
            line => Assert.NotNull(line.TaxCodeId));

        // Every rate in the sample is one the CRA sets, so it needs no code of its own.
        Assert.Empty(data.TaxCodes);
    }

    [Fact]
    public async Task EachInvoice_HasTheCodeAndPartsOfTheSaleItBills()
    {
        var data = await Sample.Value;

        var billed = data.Invoices.Where(i => data.Revenues.Any(r => r.InvoiceId == i.Id)).ToList();
        Assert.NotEmpty(billed);
        Assert.All(billed, invoice =>
        {
            var sale = data.Revenues.Single(r => r.InvoiceId == invoice.Id);
            Assert.All(invoice.LineItems, l => Assert.Equal(sale.TaxCodeId, l.TaxCodeId));
            Assert.Equal(sale.TaxParts.Select(p => (p.PartId, p.Amount)), invoice.TaxParts.Select(p => (p.PartId, p.Amount)));
        });
    }

    [Fact]
    public async Task TheSampleMealsExpense_ClaimsHalfItsTax()
    {
        var data = await Sample.Value;

        var meals = data.Categories.Single(c => c.Type == CategoryType.Expense && c.Name == "Meals and Entertainment");
        var meal = Assert.Single(data.Expenses, e => e.LineItems.Any(l => l.ProductId != null && data.GetProduct(l.ProductId)?.CategoryId == meals.Id));
        Assert.Equal("CA:meals-hst-on", meal.TaxCodeId);
        Assert.True(meal.TaxAmount > 0);
        Assert.Equal(Math.Round(meal.TaxAmount / 2m, 2, MidpointRounding.AwayFromZero),
            Math.Round(PurchaseTax.Claimable(meal, PurchaseTax.RuleFor(data, Rules)), 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public async Task TheSampleFilesEachRegistrationsPastReturns_WithWhatTheyOwe()
    {
        var data = await BuildAsync(Rules);
        SampleCompanyService.TimeShiftSampleData(data);
        var today = DateTime.Today;

        Assert.True(SampleCompanyService.FileSampleReturns(data, today, "CAD", (usd, _) => usd, Rules));

        var cra = Assert.Single(data.Settings.Company.SalesTaxRegistrations);
        Assert.All(data.SalesTaxFilings, f => Assert.Equal([cra.Id], f.RegistrationIds));
        var filed = 0;
        foreach (var row in SalesTaxPeriods.Rows(data, cra, today, Rules))
        {
            var owed = SalesTaxReturns.For(data, cra, row.Period, rules: Rules);
            if (row.Filing is { } filing)
            {
                filed++;
                Assert.True(row.Period.DueDate < today);
                Assert.Equal(owed.Owed, filing.Amount);
                Assert.Equal("CAD", filing.Currency);
                Assert.NotEmpty(filing.Parts);
                Assert.Equal(owed.Parts.Sum(p => p.Collected), filing.Collected);
                Assert.InRange(filing.PaidDate, row.Period.End, row.Period.DueDate!.Value);
                Assert.True(filing.Unlocked);
            }
            else
            {
                Assert.True(row.Period.DueDate >= today || owed.Owed == 0);
            }
        }

        Assert.True(filed >= 2);
        Assert.DoesNotContain(data.Revenues, r => FiledPeriodLock.IsLocked(data, r));
    }
}
