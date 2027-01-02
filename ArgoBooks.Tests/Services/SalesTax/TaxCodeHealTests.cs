using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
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

    [Fact]
    public void HomeRecordsHealToTheHomeRegionCode()
    {
        var data = Company("Zedland", "North");
        var sale = AddSale(data, 1000m, 200m);

        TaxCodeHeal.HealIfNeeded(data, SalesTaxTestRules.With(SalesTaxTestRules.ZedlandWithHomeRegionCodes()));

        Assert.Equal("ZZ:intra", sale.TaxCodeId);
        Assert.Equal(100.00m, Amount(sale, "zz-central"));
        Assert.Equal(100.00m, Amount(sale, "zz-state"));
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
        Assert.Equal(5.00m, PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, rules)));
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
    public void UsStateAgencySkipsOptionalLocalAgencies()
    {
        SalesTaxRules us = SalesTaxTestRules.Copy("US");
        us.Agency("us-al-local")!.Region = "AL";
        var data = Company("United States", "AL");
        var sale = AddSale(data, 1000m, 40m);

        TaxCodeHeal.HealIfNeeded(data, SalesTaxTestRules.With(us));

        Assert.Equal("us-al", Assert.Single(data.Settings.Company.SalesTaxRegistrations).AgencyId);
        TaxCodePart part = Assert.Single(Custom(data, sale.TaxCodeId).Parts);
        Assert.Equal("us-al", part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);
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

    /// <summary>An Ontario monthly retainer of 1,000.00 for an Ontario customer, saved by the old editor with no tax, and the sales it generated with the given tax.</summary>
    private static (CompanyData Data, RecurringTransaction Schedule) OntarioRetainer(params decimal[] generatedTax)
    {
        var data = Company("Canada", "ON");
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Client", Address = new Address { Country = "Canada", State = "ON" } });
        var start = new DateTime(2026, 1, 1);
        var schedule = new RecurringTransaction
        {
            Id = "REC-1", StartDate = start, NextDate = start.AddMonths(generatedTax.Length), Type = CategoryType.Revenue, Frequency = Frequency.Monthly,
            RevenueTemplate = new Revenue { CustomerId = "CUS-1", Amount = 1000m, Subtotal = 1000m, Total = 1000m, OriginalCurrency = "CAD" }
        };
        data.RecurringTransactions.Add(schedule);
        for (int i = 0; i < generatedTax.Length; i++)
        {
            Revenue sale = AddSale(data, 1000m, generatedTax[i], start.AddMonths(i));
            sale.CustomerId = "CUS-1";
            sale.RecurringScheduleId = schedule.Id;
            sale.OccurrenceDate = sale.Date;
        }

        return (data, schedule);
    }

    [Fact]
    public void AnOlderScheduleWhoseSalesCarryHst_TakesHst_AndItsNextSaleHasHstParts()
    {
        var (data, schedule) = OntarioRetainer(130m, 130m);
        string savedSales = JsonSerializer.Serialize(data.Revenues.Select(r => (r.Total, r.TaxAmount)));

        TaxCodeHeal.HealIfNeeded(data, Rules());
        Transaction next = Assert.Single(RecurringTransactionService.GenerateDue(data, new DateTime(2026, 3, 1), rules: Rules()));

        Assert.Equal("CA:hst-on", schedule.RevenueTemplate!.TaxCodeId);
        Assert.Equal(130m, schedule.RevenueTemplate.TaxAmount);
        Assert.Equal("CA:hst-on", next.TaxCodeId);
        Assert.Equal(130m, Assert.Single(next.TaxParts).Amount);
        Assert.Equal(1130m, next.Total);
        Assert.Equal(savedSales, JsonSerializer.Serialize(data.Revenues.Where(r => r != next).Select(r => (r.Total, r.TaxAmount))));
    }

    [Fact]
    public void AnOlderScheduleWhoseSalesWereLeftWithoutTax_KeepsNoTax()
    {
        var (data, schedule) = OntarioRetainer(0m, 0m);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:none", schedule.RevenueTemplate!.TaxCodeId);
        Assert.Equal(0m, schedule.RevenueTemplate.TaxAmount);
    }

    [Fact]
    public void AnOlderScheduleThatGeneratedNothing_TakesTheChoosersCode()
    {
        var (data, schedule) = OntarioRetainer();

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:hst-on", schedule.RevenueTemplate!.TaxCodeId);
        Assert.Equal(130m, Assert.Single(schedule.RevenueTemplate.TaxParts).Amount);
        Assert.Equal(1130m, schedule.RevenueTemplate.Total);
    }

    [Fact]
    public void AnOlderPurchaseScheduleThatGeneratedNothing_KeepsNoTax_AsItsAmountMayHoldTax()
    {
        var data = Company("Canada", "ON");
        data.Suppliers.Add(new Supplier { Id = "SUP-1", Name = "Landlord", Address = new Address { Country = "Canada", State = "ON" } });
        var start = new DateTime(2026, 1, 1);
        var schedule = new RecurringTransaction
        {
            Id = "REC-2", StartDate = start, NextDate = start, Type = CategoryType.Expense, Frequency = Frequency.Monthly,
            ExpenseTemplate = new Expense { SupplierId = "SUP-1", Amount = 1130m, Total = 1130m, OriginalCurrency = "CAD" }
        };
        data.RecurringTransactions.Add(schedule);

        TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.Equal("CA:none", schedule.ExpenseTemplate!.TaxCodeId);
        Assert.Equal(0m, schedule.ExpenseTemplate.TaxAmount);
        Assert.Equal(1130m, schedule.ExpenseTemplate.Total);
    }

    [Fact]
    public void AFileHealedBeforeSchedulesWereRedone_RedoesOnlyTheSchedules()
    {
        var (data, schedule) = OntarioRetainer(130m);
        TaxCodeHeal.HealIfNeeded(data, Rules());
        schedule.RevenueTemplate!.TaxCodeId = "CA:none";
        schedule.RevenueTemplate.TaxParts = [];
        schedule.RevenueTemplate.TaxAmount = 0m;
        schedule.RevenueTemplate.Total = 1000m;
        data.Settings.TaxCodesHealedVersion = "1";
        Revenue later = AddSale(data, 500m, 0m, new DateTime(2026, 2, 15));

        TaxCodeHealResult result = TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.True(result.Ran);
        Assert.Equal("CA:hst-on", schedule.RevenueTemplate.TaxCodeId);
        Assert.Equal(130m, schedule.RevenueTemplate.TaxAmount);
        Assert.Null(later.TaxCodeId);
        Assert.Equal(CompanyManager.TaxCodesHealVersion, data.Settings.TaxCodesHealedVersion);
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

    [Fact]
    public void BcPurchaseWithShipping_ClaimsTheOldGstOnTheGstPartAlone()
    {
        var data = Company("Canada", "BC");
        var purchase = AddPurchase(data, 100m, 12.00m);
        purchase.ShippingCost = 20m;
        purchase.Total = 132m;
        var rules = Rules();
        Assert.Equal(6.00m, PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, rules)));

        var result = TaxCodeHeal.HealIfNeeded(data, rules);

        Assert.Equal("CA:gst-pst-bc", purchase.TaxCodeId);
        Assert.Equal((5.00m, 7.00m), (Amount(purchase, "ca-gst"), Amount(purchase, "ca-pst-bc")));
        Assert.Equal(6.00m, purchase.TaxParts.Single(p => p.PartId == "ca-gst").Amount * purchase.TaxParts.Single(p => p.PartId == "ca-gst").ClaimableShare);
        Assert.Equal(0m, purchase.TaxParts.Single(p => p.PartId == "ca-pst-bc").ClaimableShare);
        Assert.Equal(6.00m, PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, rules)));
        Assert.Equal(new TaxCodeHealResult(true, 0), result);
    }

    [Fact]
    public void BcPurchaseClaimingHalfACent_ItsGstReturnClaimsTheSameCent()
    {
        var data = Company("Canada", "BC");
        var purchase = AddPurchase(data, 23.70m, 2.84m);
        purchase.OriginalCurrency = "CAD";
        var rules = Rules();
        Assert.Equal(1.185m, PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, rules)));

        TaxCodeHeal.HealIfNeeded(data, rules);

        Assert.Equal((1.18m, 1.66m), (Amount(purchase, "ca-gst"), Amount(purchase, "ca-pst-bc")));
        string gstAgency = purchase.TaxParts.Single(p => p.PartId == "ca-gst").AgencyId;
        var registration = data.Settings.Company.SalesTaxRegistrations.Single(r => r.AgencyId == gstAgency);
        var quarter = new SalesTaxPeriods.Period(new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), null);
        var gst = SalesTaxReturns.For(data, registration, quarter, toCents: true, rules, "CAD").Parts.Single(p => p.PartId == "ca-gst");
        Assert.Equal(1.19m, gst.ClaimedBack);
    }

    [Fact]
    public void ClaimWithNoPartThatGivesCredit_KeepsItsSharesAndIsCounted()
    {
        var data = Company("Canada", "BC");
        var rules = Rules();
        string agency = new TaxCodeCatalog(data, rules).Resolve("CA:gst-pst-bc", Date)!.Parts[0].AgencyId;
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:tax-9", Name = "Tax at 9%", Treatment = TaxTreatment.Standard, Country = "CA",
            Parts = [new TaxCodePart { Id = "p9", AgencyId = agency, Name = "Tax", Percent = 9m, ClaimableShare = 0m }]
        });
        var purchase = AddPurchase(data, 100m, 9.00m);

        var result = TaxCodeHeal.HealIfNeeded(data, rules);

        Assert.Equal("custom:tax-9", purchase.TaxCodeId);
        Assert.Equal(0m, Assert.Single(purchase.TaxParts).ClaimableShare);
        Assert.Equal(new TaxCodeHealResult(true, 1), result);
    }

    [Fact]
    public void FileUpdatedByALaterVersion_IsLeftAlone()
    {
        var data = Company("Canada", "ON");
        var sale = AddSale(data, 100m, 13.00m);
        string later = (int.Parse(CompanyManager.TaxCodesHealVersion, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
        data.Settings.TaxCodesHealedVersion = later;

        var result = TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.False(result.Ran);
        Assert.Equal(later, data.Settings.TaxCodesHealedVersion);
        Assert.Null(sale.TaxCodeId);
        Assert.Empty(sale.TaxParts);
        Assert.False(data.ChangesMade);
    }

    [Fact]
    public void SupplierCreditAndNegativeSale_KeepEveryAmount()
    {
        var data = Company("Canada", "BC");
        AddSale(data, -100m, -12.00m);
        AddPurchase(data, -100m, -12.00m);
        AddPurchase(data, -40m, -5.20m);

        HealKeepsEveryAmount(data);
    }

    [Fact]
    public void ForeignCurrencyRecords_KeepEveryAmount()
    {
        var data = Company("Canada", "ON");
        var sale = AddSale(data, 100m, 13.00m);
        var purchase = AddPurchase(data, 100m, 13.00m);
        foreach (Transaction record in new Transaction[] { sale, purchase })
        {
            record.OriginalCurrency = "EUR";
            record.TaxAmountUSD = 14.17m;
            record.TotalUSD = 123.16m;
        }

        HealKeepsEveryAmount(data);
    }

    [Fact]
    public void TaxOnAZeroBase_KeepsEveryAmount()
    {
        var data = Company("Canada", "ON");
        AddSale(data, 0m, 5.00m);
        AddPurchase(data, 0m, 5.00m);

        HealKeepsEveryAmount(data);
    }

    [Fact]
    public void InvoiceWithAnUnroundedTax_KeepsEveryAmount()
    {
        var data = Company("Canada", "QC");
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", IssueDate = Date, LineItems = [new LineItem { Quantity = 1, UnitPrice = 100.037m }],
            Subtotal = 100.037m, TaxRate = 14.975m, TaxAmount = 14.98054m, Total = 115.01754m
        });

        HealKeepsEveryAmount(data);
    }

    [Fact]
    public void RevenueWhoseTaxDiffersFromItsInvoice_KeepsEveryAmount()
    {
        var data = Company("Canada", "QC");
        var invoice = new Invoice
        {
            Id = "INV-1", IssueDate = Date, LineItems = [new LineItem { Quantity = 1, UnitPrice = 100m }],
            Subtotal = 100m, TaxRate = 14.975m, TaxAmount = 14.98m, Total = 114.98m
        };
        data.Invoices.Add(invoice);
        AddSale(data, 50m, 7.49m).InvoiceId = invoice.Id;

        HealKeepsEveryAmount(data);
        Assert.Equal(2, data.Revenues[0].TaxParts.Count);
    }

    [Fact]
    public void UsCompanyWithNoState_KeepsEveryAmount()
    {
        var data = Company("United States", null);
        AddSale(data, 100m, 8.25m);
        AddPurchase(data, 100m, 7.00m);

        HealKeepsEveryAmount(data);
    }

    [Fact]
    public void UsCompanyThatAddsItsStateAfterTheUpdate_TaxesNewSalesForThatState()
    {
        var rules = SalesTaxTestRules.Every();
        var data = Company("United States", null);
        AddSale(data, 100m, 8.25m);
        TaxCodeHeal.HealIfNeeded(data, rules);
        string healed = Assert.Single(data.Revenues).TaxCodeId!;

        data.Settings.Company.ProvinceState = "TX";
        data.Settings.Company.SalesTaxRegistrations.AddRange(RegistrationSuggestions.For("United States", "TX", rules));
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        TaxChoice choice = chooser.ForSale(new SaleContext(new DateTime(2027, 3, 15), null, null, false));

        Assert.NotEqual(healed, choice.CodeId);
        Assert.StartsWith("US:", choice.CodeId);
        Assert.Equal("us-tx", choice.OwedToAgencyId);
        Assert.All(new TaxCodeCatalog(data, rules).Resolve(choice.CodeId, new DateTime(2027, 3, 15))!.Parts,
            p => Assert.StartsWith("us-tx", p.AgencyId));
        Assert.Contains(new TaxCodeCatalog(data, rules).ForSales(new DateTime(2027, 3, 15)), c => c.Id == healed);
    }

    [Fact]
    public void UsCustomerSoldToOnAStandInCode_GetsTheStatesCodeOnceTheStateIsSet()
    {
        var rules = SalesTaxTestRules.Every();
        var data = Company("United States", null);
        AddSale(data, 100m, 8.25m);
        TaxCodeHeal.HealIfNeeded(data, rules);
        string healed = Assert.Single(data.Revenues).TaxCodeId!;
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = "United States", State = "Texas" } });
        var earlier = AddSale(data, 200m, 16.50m, new DateTime(2027, 2, 1));
        earlier.CustomerId = "cus-1";
        earlier.SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" };
        earlier.TaxCodeId = healed;

        data.Settings.Company.ProvinceState = "TX";
        data.Settings.Company.SalesTaxRegistrations.AddRange(RegistrationSuggestions.For("United States", "TX", rules));
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        TaxChoice choice = chooser.ForSale(new SaleContext(new DateTime(2027, 3, 15), "cus-1", null, false));

        Assert.NotEqual(healed, choice.CodeId);
        Assert.StartsWith("US:", choice.CodeId);
        Assert.Equal("us-tx", choice.OwedToAgencyId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Atlantis")]
    public void NoOrUnknownCountry_DoesNothing(string? country)
    {
        var data = Company(country!, null);
        var sale = AddSale(data, 100m, 13.00m);
        string before = Snapshot(data);

        var result = TaxCodeHeal.HealIfNeeded(data, Rules());

        Assert.False(result.Ran);
        Assert.Null(data.Settings.TaxCodesHealedVersion);
        Assert.Null(sale.TaxCodeId);
        Assert.Equal(before, Snapshot(data));
        Assert.False(data.ChangesMade);
    }

    [Fact]
    public void OregonCompany_GetsNoRegistration_AndItsHomeSalesTakeNoTax()
    {
        var rules = SalesTaxTestRules.Service("US");
        var data = Company("United States", "OR");
        AddSale(data, 100m, 0m);

        TaxCodeHeal.HealIfNeeded(data, rules);

        Assert.Empty(data.Settings.Company.SalesTaxRegistrations);
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        Assert.Equal("US:none", chooser.ForSale(new SaleContext(new DateTime(2027, 3, 15), null, null, false)).CodeId);
    }

    [Fact]
    public void NevadaCompany_GetsTheOwnersAgency_AndItsOwnCodesTaxHomeSales()
    {
        var rules = SalesTaxTestRules.UsWithout("NV");
        var data = Company("United States", "NV");
        var sale = AddSale(data, 100m, 8.38m);

        TaxCodeHeal.HealIfNeeded(data, rules);

        var reg = Assert.Single(data.Settings.Company.SalesTaxRegistrations);
        Assert.Equal("custom:US", reg.AgencyId);
        Assert.True(reg.IsHome);
        Assert.Null(SalesTaxDueDates.For(reg, new DateTime(2027, 3, 31), rules));
        var code = Custom(data, sale.TaxCodeId);
        Assert.Equal("Nevada 8.38%", code.Name);
        Assert.Equal("NV", code.Region);
        Assert.Equal("custom:US", Assert.Single(code.Parts).AgencyId);
        Assert.Equal("custom:US", Assert.Single(sale.TaxParts).AgencyId);

        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        TaxChoice choice = chooser.ForSale(new SaleContext(new DateTime(2027, 3, 15), null, null, false));
        Assert.Equal(sale.TaxCodeId, choice.CodeId);
        Assert.Equal("custom:US", choice.OwedToAgencyId);
    }

    [Fact]
    public void NevadaCompany_AddingACode_OwesItToTheOwnersAgencyForNevada()
    {
        var rules = SalesTaxTestRules.UsWithout("NV");
        var data = Company("United States", "NV");
        TaxCodeHeal.HealIfNeeded(data, rules);

        CustomPartStart start = CustomTaxCodes.StartingPart(data, rules, new DateTime(2027, 3, 15));
        TaxCode code = CustomTaxCodes.Add(data, rules, "Las Vegas", [new CustomPartInput(start.AgencyId, "Sales tax", 8.375m, 0m)]);

        Assert.Equal("custom:US", start.AgencyId);
        Assert.Equal("NV", code.Region);
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        Assert.Equal(code.Id, chooser.ForSale(new SaleContext(new DateTime(2027, 3, 15), null, null, false)).CodeId);
    }

    /// <summary>Runs the update and checks no saved amount or claim moved, by any fraction, and every record's parts add up to its tax exactly.</summary>
    private static void HealKeepsEveryAmount(CompanyData data)
    {
        var rules = Rules();
        var oldRule = PurchaseTax.RuleFor(data, rules);
        var claims = data.Expenses.Select(e => (PurchaseTax.Claimable(e, oldRule), PurchaseTax.ClaimableUSD(e, oldRule))).ToList();
        string amounts = Amounts(data);

        Assert.True(TaxCodeHeal.HealIfNeeded(data, rules).Ran);

        var rule = PurchaseTax.RuleFor(data, rules);
        Assert.Equal(claims, data.Expenses.Select(e => (PurchaseTax.Claimable(e, rule), PurchaseTax.ClaimableUSD(e, rule))).ToList());
        Assert.Equal(amounts, Amounts(data));
        Assert.All(data.Revenues.Concat<Transaction>(data.Expenses), t =>
        {
            Assert.NotNull(t.TaxCodeId);
            Assert.Equal(t.TaxAmount, TaxPartMath.Tax(t.TaxParts));
        });
        Assert.All(data.Invoices, i => Assert.Equal(i.TaxAmount, TaxPartMath.Tax(i.TaxParts)));
    }

    private static string Amounts(CompanyData data) => JsonSerializer.Serialize(new
    {
        Revenues = data.Revenues.Select(r => new[] { r.Amount, r.Subtotal, r.TaxRate, r.TaxAmount, r.Total, r.TaxAmountUSD, r.TotalUSD }),
        Expenses = data.Expenses.Select(e => new[] { e.Amount, e.TaxRate, e.TaxAmount, e.Total, e.TaxAmountUSD, e.TotalUSD }),
        Invoices = data.Invoices.Select(i => new[] { i.Subtotal, i.TaxRate, i.TaxAmount, i.Total })
    });

    private static string Snapshot(CompanyData data) => JsonSerializer.Serialize(new
    {
        data.Revenues, data.Expenses, data.Invoices, data.TaxCodes, data.Settings.Company.SalesTaxRegistrations, data.SalesTaxFilings
    }, FileService.JsonOptions);
}
