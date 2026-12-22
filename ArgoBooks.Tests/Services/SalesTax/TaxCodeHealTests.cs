using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class TaxCodeHealTests
{
    private static readonly DateTime Date = new(2026, 3, 15);

    private static SalesTaxRulesService Rules() => SalesTaxTestRules.Service("CA");

    private static CompanyData Company(string country, string? province)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        return data;
    }

    private static Revenue AddSale(CompanyData data, decimal beforeTax, decimal tax, DateTime? date = null)
    {
        var revenue = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1),
            Date = date ?? Date,
            Amount = beforeTax,
            Subtotal = beforeTax,
            TaxRate = beforeTax != 0 ? tax / beforeTax * 100 : 0,
            TaxAmount = tax,
            Total = beforeTax + tax
        };
        data.Revenues.Add(revenue);
        return revenue;
    }

    private static Expense AddPurchase(CompanyData data, decimal beforeTax, decimal tax)
    {
        var expense = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1),
            Date = Date,
            Amount = beforeTax,
            TaxRate = beforeTax != 0 ? tax / beforeTax * 100 : 0,
            TaxAmount = tax,
            Total = beforeTax + tax
        };
        data.Expenses.Add(expense);
        return expense;
    }

    private static decimal Amount(Transaction txn, string partId) => txn.TaxParts.Single(p => p.PartId == partId).Amount;

    private static TaxCode Custom(CompanyData data, string? codeId) => data.TaxCodes.Single(c => c.Id == codeId);

    [Fact]
    public void OntarioSale()
    {
        var data = Company("Canada", "ON");
        var sale = AddSale(data, 100m, 13.00m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:hst-on", sale.TaxCodeId);
        Assert.Equal(13.00m, Assert.Single(sale.TaxParts).Amount);
    }

    [Theory]
    [InlineData("QC", "14.98", "5.00", "9.98")]
    [InlineData("Quebec", "15.00", "5.01", "9.99")]
    public void QuebecSale(string province, string tax, string gst, string qst)
    {
        var data = Company("Canada", province);
        var sale = AddSale(data, 100m, decimal.Parse(tax, CultureInfo.InvariantCulture));

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:gst-qst", sale.TaxCodeId);
        Assert.Equal(2, sale.TaxParts.Count);
        Assert.Equal(decimal.Parse(gst, CultureInfo.InvariantCulture), Amount(sale, "ca-gst"));
        Assert.Equal(decimal.Parse(qst, CultureInfo.InvariantCulture), Amount(sale, "ca-qst"));
    }

    [Fact]
    public void BcSale()
    {
        var data = Company("Canada", "British Columbia");
        var sale = AddSale(data, 100m, 12.00m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:gst-pst-bc", sale.TaxCodeId);
        Assert.Equal(5.00m, Amount(sale, "ca-gst"));
        Assert.Equal(7.00m, Amount(sale, "ca-pst-bc"));
    }

    [Fact]
    public void UnmatchedRate()
    {
        var data = Company("Canada", "QC");
        var sale = AddSale(data, 100m, 7.00m);
        var rules = Rules();

        TaxCodeHeal.HealIfNeeded(data, rules);

        var code = Custom(data, sale.TaxCodeId);
        Assert.Equal("Tax at 7%", code.Name);
        var part = Assert.Single(code.Parts);
        Assert.Equal(7m, part.Percent);
        Assert.False(string.IsNullOrEmpty(part.Id));
        string homeAgency = new TaxCodeCatalog(data, rules).Resolve("CA:gst-qst", Date)!.Parts[0].AgencyId;
        Assert.Equal(homeAgency, part.AgencyId);
        var recorded = Assert.Single(sale.TaxParts);
        Assert.Equal((7.00m, homeAgency, part.Id), (recorded.Amount, recorded.AgencyId, recorded.PartId));
    }

    [Fact]
    public void BcHstPurchaseKeepsClaim()
    {
        var data = Company("Canada", "BC");
        var purchase = AddPurchase(data, 100m, 13.00m);
        var rules = Rules();
        Assert.Equal(5.00m, PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, rules)));

        TaxCodeHeal.HealIfNeeded(data, rules);

        Assert.Equal("Tax at 13%", Custom(data, purchase.TaxCodeId).Name);
        Assert.Equal(13.00m, Assert.Single(purchase.TaxParts).Amount);
        Assert.Equal(5.00m, TaxPartMath.Round(PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, rules))));
    }

    [Fact]
    public void TexasRates()
    {
        var data = Company("United States", "TX");
        var austin = AddSale(data, 100m, 8.25m);
        var rural = AddSale(data, 200m, 12.50m);
        var dallas = AddSale(data, 50m, 4.13m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal(["Texas 6.25%", "Texas 8.25%"], data.TaxCodes.Select(c => c.Name).Order().ToArray());
        Assert.Equal(austin.TaxCodeId, dallas.TaxCodeId);
        Assert.Equal("Texas 8.25%", Custom(data, austin.TaxCodeId).Name);
        Assert.Equal("Texas 6.25%", Custom(data, rural.TaxCodeId).Name);
        Assert.All(data.TaxCodes, c => Assert.Equal("us-tx", Assert.Single(c.Parts).AgencyId));
        Assert.All(data.TaxCodes, c => Assert.Equal("TX", c.Region));
        Assert.All(data.Revenues, r => Assert.Equal("us-tx", Assert.Single(r.TaxParts).AgencyId));
        Assert.Equal(4.13m, Assert.Single(dallas.TaxParts).Amount);
        Assert.Contains(data.Settings.Company.SalesTaxRegistrations, r => r.AgencyId == "us-tx" && r.IsHome);
    }

    [Fact]
    public void UncheckedCountry()
    {
        var data = Company("Egypt", null);
        var sale = AddSale(data, 100m, 14.00m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        var code = Custom(data, sale.TaxCodeId);
        Assert.Equal("Tax at 14%", code.Name);
        Assert.Equal("custom:EG", Assert.Single(code.Parts).AgencyId);
        Assert.Equal(14.00m, Assert.Single(sale.TaxParts).Amount);
        var reg = Assert.Single(data.Settings.Company.SalesTaxRegistrations);
        Assert.Equal(("EG", "custom:EG", true), (reg.Country, reg.AgencyId, reg.IsHome));
    }

    [Fact]
    public void ZeroTax_CheckedCountry_GetsItsNoTaxCode()
    {
        var data = Company("Canada", "ON");
        var sale = AddSale(data, 100m, 0m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:none", sale.TaxCodeId);
        Assert.Empty(sale.TaxParts);
    }

    [Fact]
    public void ZeroTax_UncheckedCountry_GetsTheCustomNoTaxCode()
    {
        var data = Company("Egypt", null);
        var sale = AddSale(data, 100m, 0m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal(TaxCodeChooser.CustomNoTaxId, sale.TaxCodeId);
        var code = Custom(data, sale.TaxCodeId);
        Assert.Equal((TaxCodeChooser.CustomNoTaxName, TaxTreatment.OutOfScope, "EG"), (code.Name, code.Treatment, code.Country));
        Assert.Empty(code.Parts);
        Assert.Empty(sale.TaxParts);
    }

    [Fact]
    public void FixedTaxInvoice()
    {
        var data = Company("Canada", "ON");
        var invoice = new Invoice
        {
            Id = "INV-1",
            IssueDate = Date,
            LineItems =
            [
                new LineItem { Description = "Design", Quantity = 1, UnitPrice = 150m },
                new LineItem { Description = "Hosting", Quantity = 1, UnitPrice = 50m }
            ],
            Subtotal = 200m,
            TaxIsFixed = true,
            TaxRate = 25m,
            TaxAmount = 25m,
            Total = 225m
        };
        data.Invoices.Add(invoice);
        var revenue = AddSale(data, 200m, 25m);
        revenue.InvoiceId = invoice.Id;

        TaxCodeHeal.HealIfNeeded(data, Rules());

        var code = Custom(data, invoice.LineItems[0].TaxCodeId);
        Assert.Equal("Tax at 12.5%", code.Name);
        Assert.All(invoice.LineItems, l => Assert.Equal(code.Id, l.TaxCodeId));
        Assert.Equal(25.00m, Assert.Single(invoice.TaxParts).Amount);
        Assert.Equal(225m, invoice.Total);
        Assert.Equal((25m, 25m), (invoice.TaxAmount, invoice.TaxRate));
        Assert.Equal(code.Id, revenue.TaxCodeId);
        Assert.Equal(JsonSerializer.Serialize(invoice.TaxParts), JsonSerializer.Serialize(revenue.TaxParts));
    }

    [Fact]
    public void QuoteAndTemplates_GetCodes()
    {
        var data = Company("Canada", "ON");
        data.Quotes.Add(new Quote
        {
            Id = "QUO-1", IssueDate = Date, LineItems = [new LineItem { Quantity = 1, UnitPrice = 100m }],
            Subtotal = 100m, TaxRate = 13m, TaxAmount = 13m, Total = 113m
        });
        data.RecurringInvoices.Add(new RecurringInvoice
        {
            Id = "REC-INV-1", StartDate = Date,
            Template = new Invoice { LineItems = [new LineItem { Quantity = 1, UnitPrice = 100m }], Subtotal = 100m, TaxRate = 13m, TaxAmount = 13m, Total = 113m }
        });
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-1", StartDate = Date, Type = CategoryType.Expense,
            ExpenseTemplate = new Expense { Amount = 100m, TaxRate = 13m, TaxAmount = 13m, Total = 113m }
        });

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:hst-on", data.Quotes[0].LineItems[0].TaxCodeId);
        Assert.Equal(13m, Assert.Single(data.Quotes[0].TaxParts).Amount);
        Assert.Equal("CA:hst-on", data.RecurringInvoices[0].Template!.LineItems[0].TaxCodeId);
        Assert.Equal(13m, Assert.Single(data.RecurringInvoices[0].Template!.TaxParts).Amount);
        Assert.Equal("CA:hst-on", data.RecurringTransactions[0].ExpenseTemplate!.TaxCodeId);
        Assert.Equal(13m, Assert.Single(data.RecurringTransactions[0].ExpenseTemplate!.TaxParts).Amount);
    }

    [Fact]
    public void Registrations_TakeTheCompanysFrequencyAndYearStart()
    {
        var data = Company("Canada", "QC");
        data.Settings.Company.SalesTaxFrequency = SalesTaxFrequency.Monthly;
        data.Settings.Company.SalesTaxYearStartMonth = 4;

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.NotEmpty(data.Settings.Company.SalesTaxRegistrations);
        Assert.All(data.Settings.Company.SalesTaxRegistrations, r =>
        {
            Assert.Equal((SalesTaxFrequency.Monthly, 4, true), (r.Frequency, r.YearStartMonth, r.IsHome));
            Assert.False(r.CashBasis);
        });
    }

    [Fact]
    public void Registrations_AustraliaStartsItsYearInJuly()
    {
        var data = Company("Australia", null);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal(7, Assert.Single(data.Settings.Company.SalesTaxRegistrations).YearStartMonth);
    }

    [Fact]
    public void ExistingFilings_NameEveryHomeRegistration_AndKeepTheirAmounts()
    {
        var data = Company("Canada", "BC");
        var filing = new SalesTaxFiling
        {
            Id = "STX-1", PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 3, 31),
            Collected = 120m, Refunded = 5m, ClaimedBack = 30m
        };
        data.SalesTaxFilings.Add(filing);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        var home = data.Settings.Company.SalesTaxRegistrations.Where(r => r.IsHome).Select(r => r.Id).Order().ToList();
        Assert.Equal(2, home.Count);
        Assert.Equal(home, filing.RegistrationIds.Order().ToList());
        Assert.Empty(filing.Parts);
        Assert.Null(filing.Owed);
        Assert.Equal(85m, filing.Amount);
    }

    [Fact]
    public void LeavesTaxRateAndTaxAmount()
    {
        var data = Company("Canada", "QC");
        var sale = AddSale(data, 100m, 15.00m);
        decimal rate = sale.TaxRate;

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal((rate, 15.00m, 115.00m), (sale.TaxRate, sale.TaxAmount, sale.Total));
    }

    [Fact]
    public async Task RunsOnce()
    {
        var data = Company("Canada", "QC");
        AddSale(data, 100m, 7.00m);
        AddPurchase(data, 100m, 14.98m);
        var rules = Rules();

        TaxCodeHeal.HealIfNeeded(data, rules);
        Assert.Equal(CompanyManager.TaxCodesHealVersion, data.Settings.TaxCodesHealedVersion);
        Assert.True(data.ChangesMade);
        string before = Snapshot(data);
        data.MarkAsSaved();

        TaxCodeHeal.HealIfNeeded(data, rules);

        Assert.Equal(before, Snapshot(data));
        Assert.False(data.ChangesMade);

        var service = new FileService(new CompressionService(), new FooterService());
        var temp = Path.Combine(Path.GetTempPath(), $"argo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            await service.SaveCompanyDataAsync(temp, data);
            var loaded = await service.LoadCompanyDataAsync(temp);

            Assert.Equal(CompanyManager.TaxCodesHealVersion, loaded.Settings.TaxCodesHealedVersion);
            TaxCodeHeal.HealIfNeeded(loaded, rules);
            Assert.Equal(before, Snapshot(loaded));
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NoCountryFiles_DoesNothing()
    {
        var data = Company("Canada", "ON");
        var sale = AddSale(data, 100m, 13.00m);
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        var empty = new SalesTaxRulesService(new UsCachePlatformService(cache), builtIn: false);

        TaxCodeHeal.HealIfNeeded(data, empty);

        Assert.Null(data.Settings.TaxCodesHealedVersion);
        Assert.Null(sale.TaxCodeId);
        Assert.Empty(sale.TaxParts);
        Assert.Empty(data.TaxCodes);
        Assert.Empty(data.Settings.Company.SalesTaxRegistrations);
        Assert.False(data.ChangesMade);
    }

    private static string Snapshot(CompanyData data) => JsonSerializer.Serialize(new
    {
        data.Revenues, data.Expenses, data.Invoices, data.TaxCodes, data.Settings.Company.SalesTaxRegistrations, data.SalesTaxFilings
    }, FileService.JsonOptions);
}
