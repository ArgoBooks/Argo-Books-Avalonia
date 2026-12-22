using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The sample company's sales tax: its registrations, a code and parts on every record, and the returns it files for each registration.</summary>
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

    private static IEnumerable<(string Id, string? CodeId, decimal Tax, List<RecordedTaxPart> Parts)> Records(CompanyData data, TaxCodeCatalog catalog)
    {
        var invoices = data.Invoices.ToDictionary(i => i.Id);
        return data.Revenues.Select(r => (r.Id, r.TaxCodeId, r.TaxAmount, r.TaxParts))
            .Concat(data.Expenses.Select(e => (e.Id, e.TaxCodeId, e.TaxAmount, e.TaxParts)))
            .Concat(data.RecurringTransactions.Select(t => t.ExpenseTemplate).OfType<Expense>().Select(e => ("template " + e.Description, e.TaxCodeId, e.TaxAmount, e.TaxParts)))
            .Concat(data.Invoices.Select(i => (i.Id, i.LineItems.Count > 0 ? i.LineItems[0].TaxCodeId : CodeWithParts(catalog, i.IssueDate, i.TaxParts),
                i.TaxAmount, i.TaxParts)))
            .Concat(data.Quotes.Select(q => (q.Id, q.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(), q.TaxAmount, q.TaxParts)))
            .Concat(data.Payments.Where(p => p.IsRefund).Select(p => Refund(data, p, invoices)))
            .Concat(data.Rentals.SelectMany(rental => data.Revenues.Where(r => r.Id == rental.RevenueId)
                .Select(r => ("rental " + rental.Id + " " + r.Id, r.TaxCodeId, r.TaxAmount, r.TaxParts))
                .Concat(rental.InvoiceIds.Select(invoices.GetValueOrDefault).OfType<Invoice>()
                    .Select(i => ("rental " + rental.Id + " " + i.Id, i.LineItems.Count > 0 ? i.LineItems[0].TaxCodeId : CodeWithParts(catalog, i.IssueDate, i.TaxParts), i.TaxAmount, i.TaxParts)))));
    }

    /// <summary>The sales code whose parts a record holds, for a draft invoice with no lines to keep its code on.</summary>
    private static string? CodeWithParts(TaxCodeCatalog catalog, DateTime date, List<RecordedTaxPart> parts) =>
        catalog.ForSales(date).SingleOrDefault(c => c.Parts.Count > 0 && c.Parts.Select(p => p.PartId).SequenceEqual(parts.Select(p => p.PartId)))?.Id;

    /// <summary>A refund with the code of the sale it gives back, as the returns find it, and that sale's parts scaled to the tax it returns.</summary>
    private static (string, string?, decimal, List<RecordedTaxPart>) Refund(CompanyData data, Payment refund, IReadOnlyDictionary<string, Invoice> invoices)
    {
        var sale = SalesTaxReturns.SaleOf(data, refund, invoices);
        var parts = RefundAggregator.TaxParts(refund, sale.Parts, invoices).Select(share =>
        {
            var whole = sale.Parts.Single(p => p.PartId == share.PartId);
            share.Taxable = whole.Taxable * share.Amount / whole.Amount;
            return share;
        }).ToList();
        return ("refund " + refund.Id, data.Revenues.FirstOrDefault(r => r.Id == sale.RevenueId)?.TaxCodeId, RefundAggregator.TaxPortion(refund, invoices), parts);
    }

    private static Product? FirstProduct(CompanyData data, IEnumerable<LineItem> lines) =>
        lines.Select(l => l.ProductId).FirstOrDefault(id => !string.IsNullOrEmpty(id)) is { } id ? data.GetProduct(id) : null;

    [Fact]
    public async Task TheSample_IsRegisteredWithTheCraAndBc_Quarterly()
    {
        var data = await Sample.Value;

        var registrations = data.Settings.Company.SalesTaxRegistrations;
        Assert.Equal(["ca-cra", "ca-bc"], registrations.Select(r => r.AgencyId));
        Assert.All(registrations, r =>
        {
            Assert.Equal("CA", r.Country);
            Assert.Equal(SalesTaxFrequency.Quarterly, r.Frequency);
            Assert.Equal(1, r.YearStartMonth);
            Assert.Equal("regular", r.FilingMethodId);
            Assert.True(r.IsHome);
        });
        Assert.Null(data.Settings.Company.SalesTaxFrequency);

        // Already coded, so the update on open leaves it as built.
        Assert.Equal(CompanyManager.TaxCodesHealVersion, data.Settings.TaxCodesHealedVersion);
    }

    [Fact]
    public async Task EverySampleRecord_HasACode_AndPartsAddingUpToItsTax()
    {
        var data = await Sample.Value;
        var catalog = new TaxCodeCatalog(data, Rules);

        var agencies = data.Settings.Company.SalesTaxRegistrations.Select(r => r.AgencyId).ToList();

        var records = Records(data, catalog).ToList();
        Assert.True(records.Count > 200);
        Assert.Contains(records, r => r.Id.StartsWith("refund ", StringComparison.Ordinal));
        var credits = data.Expenses.Where(e => e.Total < 0 && data.Returns.Any(r => r.RefundRecordId == e.Id)).ToList();
        Assert.NotEmpty(credits);
        Assert.All(credits, c => Assert.Contains(records, r => r.Id == c.Id));
        Assert.All(records, r =>
        {
            Assert.True(r.CodeId != null, $"{r.Id} has no tax code");
            Assert.StartsWith("CA:", r.CodeId);
            Assert.NotNull(catalog.Resolve(r.CodeId, DateTime.Today));
            Assert.True(TaxPartMath.Tax(r.Parts) == r.Tax, $"{r.Id}: parts {TaxPartMath.Tax(r.Parts)}, tax {r.Tax}");
            Assert.All(r.Parts, p =>
            {
                Assert.Contains(p.AgencyId, agencies);
                Assert.True(Math.Abs(TaxPartMath.Round(p.Taxable * p.Percent / 100m) - p.Amount) <= 0.01m,
                    $"{r.Id}: {p.Name} of {p.Amount} is not {p.Percent}% of {p.Taxable}");
            });
        });
        Assert.All(data.Invoices.SelectMany(i => i.LineItems).Concat(data.Quotes.SelectMany(q => q.LineItems)),
            line => Assert.NotNull(line.TaxCodeId));

        // Every rate in the sample is one Canada's rules set, so it needs no code of its own.
        Assert.Empty(data.TaxCodes);
    }

    [Fact]
    public async Task EveryWorkbookSaleAndPurchase_IsCodedForItsPlace_AsTheChooserWould()
    {
        var data = await Sample.Value;
        var catalog = new TaxCodeCatalog(data, Rules);
        var chooser = new TaxCodeChooser(data, catalog, Rules);
        var fromWorkbook = new Regex(@"^(SAL|PUR)-\d{4}-\d{3}$");

        var sales = data.Revenues.Where(r => fromWorkbook.IsMatch(r.Id)).ToList();
        Assert.Equal(90, sales.Count);
        Assert.All(sales, sale =>
        {
            var product = FirstProduct(data, sale.LineItems);
            var isService = product?.ItemType == "Service";
            var expected = chooser.ForSale(new SaleContext(sale.Date, sale.CustomerId, product?.Id, isService)).CodeId;
            // BC charges no PST on the IT services the sample sells, so they take GST alone.
            if (expected == "CA:gst-pst-bc" && isService)
                expected = "CA:gst";
            Assert.True(expected == sale.TaxCodeId, $"{sale.Id} to {sale.CustomerId}: {sale.TaxCodeId}, not {expected}");
        });
        Assert.Contains(sales, s => s.TaxCodeId == "CA:hst-on");
        Assert.Contains(sales, s => s.TaxCodeId == "CA:gst-pst-bc");
        Assert.Contains(sales, s => s.TaxCodeId == "CA:gst");
        Assert.Contains(sales, s => s.TaxCodeId == "CA:export" && s.TaxAmount == 0);

        var purchases = data.Expenses.Where(e => fromWorkbook.IsMatch(e.Id)).ToList();
        Assert.Equal(38, purchases.Count);
        Assert.All(purchases, purchase =>
        {
            var product = FirstProduct(data, purchase.LineItems);
            var expected = chooser.ForPurchase(new PurchaseContext(purchase.Date, purchase.SupplierId, product?.Id, null, product?.ItemType == "Service")).CodeId;
            Assert.True(expected == purchase.TaxCodeId, $"{purchase.Id} from {purchase.SupplierId}: {purchase.TaxCodeId}, not {expected}");
        });
        Assert.Contains(purchases, p => p.TaxCodeId == "CA:none" && p.TaxAmount == 0 && p.Total > 0);

        Assert.All(data.Quotes, quote => Assert.All(quote.LineItems, line =>
        {
            var product = FirstProduct(data, [line]);
            Assert.Equal(chooser.ForSale(new SaleContext(quote.IssueDate, quote.CustomerId, product?.Id, product?.ItemType == "Service")).CodeId, line.TaxCodeId);
        }));

        var unbilled = data.Invoices.Where(i => data.Revenues.All(r => r.InvoiceId != i.Id)).ToList();
        Assert.NotEmpty(unbilled);
        Assert.All(unbilled, invoice => Assert.Equal(chooser.ForSale(new SaleContext(invoice.IssueDate, invoice.CustomerId, null, false)).CodeId,
            invoice.LineItems.Count > 0 ? invoice.LineItems[0].TaxCodeId : CodeWithParts(catalog, invoice.IssueDate, invoice.TaxParts)));
    }

    [Fact]
    public async Task TheMayNeedToRegisterList_NamesOnlyThePlacesOfCustomersWhoArentBusinesses()
    {
        // Every country the sample's customers are in, so the list is the one the app shows once their rules are built in.
        var rules = SalesTaxTestRules.Service("CA", "GB", "IE", "FR", "DE", "ES", "IT", "NL", "CH", "AU", "NZ", "US", "EU");
        var data = await BuildAsync(rules);
        SampleCompanyService.TimeShiftSampleData(data);

        var places = UnregisteredSales.ByPlace(data, DateTime.Today.Year, rules, DateTime.Today);

        Assert.Equal(["Germany", "Texas"], places.Select(p => p.Name));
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

        var registrations = data.Settings.Company.SalesTaxRegistrations;
        Assert.All(data.SalesTaxFilings, f => Assert.Contains(Assert.Single(f.RegistrationIds), registrations.Select(r => r.Id)));
        var filedBy = new Dictionary<string, int>();
        foreach (var registration in registrations)
        {
            filedBy[registration.AgencyId] = 0;
            foreach (var row in SalesTaxPeriods.Rows(data, registration, today, Rules))
            {
                var owed = SalesTaxReturns.For(data, registration, row.Period, rules: Rules);
                if (row.Filing is { } filing)
                {
                    filedBy[registration.AgencyId]++;
                    Assert.Equal([registration.Id], filing.RegistrationIds);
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
        }

        Assert.True(filedBy["ca-cra"] >= 2);
        Assert.True(filedBy["ca-bc"] >= 1);
        Assert.DoesNotContain(data.Revenues, r => FiledPeriodLock.IsLocked(data, r));
    }
}
