using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Franchise;
using Xunit;
using static ArgoBooks.Tests.Services.Franchise.FranchiseTestKit;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>A location's books: starting from the template, sending a month, the lock on it, the fee payment, and a corrected report.</summary>
public class FranchiseLocationTests
{
    private static readonly DateTime Sent = new(2027, 2, 3, 10, 41, 0);

    /// <summary>Kensington's January: $48,172.70 of sales, tips left out, and $186.40 of refunds.</summary>
    private static CompanyData KensingtonJanuary()
    {
        var data = LocationBooks(Kensington());
        var smoothies = Sale(data, "4010", new DateTime(2027, 1, 14), 48172.70m, 2408.64m);
        Sale(data, "4080", new DateTime(2027, 1, 17), 1482.15m, 0m);
        Sale(data, "4010", new DateTime(2027, 2, 1), 931.40m, 46.57m);
        data.Payments.Add(new Payment
        {
            Id = "PAY-REFUND-1", Date = new DateTime(2027, 1, 20), IsRefund = true, Amount = -195.72m, RefundTaxAmount = 9.32m, OriginalCurrency = "CAD",
            RevenueId = smoothies.Id
        });
        return data;
    }

    private static SentReport Send(CompanyData data, DateTime month)
    {
        var link = data.Settings.Company.Franchise!;
        return FranchiseLocationBooks.RecordSent(data, link, FranchiseLocationBooks.ReportToSend(data, link, month), ReportDelivery.ThroughArgo, Sent);
    }

    [Fact]
    public void TheTemplate_BecomesTheCompanysCategoriesAndMenu()
    {
        var data = LocationBooks(Kensington());

        Category Account(string number) => data.Categories.Single(c => c.FranchiseAccount == number);
        Assert.Equal(9, data.Categories.Count(c => c.FranchiseAccount != null));
        Assert.Equal(CategoryType.Revenue, Account("4010").Type);
        Assert.Equal(CategoryType.Expense, Account("6410").Type);
        Assert.Equal("CA:gst", Account("4010").TaxCodeId);
        Assert.Equal("CA:none", Account("4090").TaxCodeId);
        Assert.Equal("CA:gst", Account("6410").TaxCodeId);
        Assert.Null(Account("4080").TaxCodeId);
        var mango = data.Products.Single(p => p.Name == "Sunrise Mango 20 oz");
        Assert.Equal(8.75m, mango.UnitPrice);
        Assert.Equal(0.05m, mango.TaxRate);
        Assert.Equal(Account("4010").Id, mango.CategoryId);
        var link = data.Settings.Company.Franchise!;
        Assert.Equal(112, link.Location);
        Assert.Equal("AB", link.Province);
        Assert.Equal(Kensington().ReportKey, link.ReportKey);
    }

    [Fact]
    public void AnExistingCompany_KeepsItsCategories_AndTakesHeadOfficesFixedPrices()
    {
        var data = new CompanyData();
        var smoothies = new Category { Id = "REV-CAT-001", Type = CategoryType.Revenue, Name = "smoothies " };
        data.Categories.Add(smoothies);
        data.Products.Add(new Product { Id = "PRD-001", Name = "Catering tray of 10 smoothies", Type = CategoryType.Revenue, UnitPrice = 75m });
        data.Products.Add(new Product { Id = "PRD-002", Name = "Sunrise Mango 20 oz", Type = CategoryType.Revenue, UnitPrice = 9.00m });

        var applied = FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(Kensington()), January);

        Assert.Equal(new TemplateApplied(CategoriesAdded: 8, CategoriesMatched: 1, ProductsAdded: 1, ProductsRepriced: 1), applied);
        Assert.Equal("4010", smoothies.FranchiseAccount);
        Assert.Equal("Smoothies", smoothies.Name);
        Assert.Equal(79.00m, data.GetProduct("PRD-001")!.UnitPrice);
        Assert.Equal(9.00m, data.GetProduct("PRD-002")!.UnitPrice);
    }

    [Fact]
    public void AnExistingCompanysOwnCategories_AreListedUntilTheyAreMoved()
    {
        var data = new CompanyData();
        data.Categories.Add(new Category { Id = "REV-CAT-001", Type = CategoryType.Revenue, Name = "Smoothies" });
        data.Categories.Add(new Category { Id = "REV-CAT-002", Type = CategoryType.Revenue, Name = "T-shirts" });

        FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(Kensington()), January);

        Assert.Equal(["T-shirts"], FranchiseCompanyBuilder.UnmappedCategories(data));
    }

    [Fact]
    public void ANewCompany_KeepsOnlyTheTemplatesCategories()
    {
        var data = new CompanyData();
        StarterCategories.AddTo(data, null);
        Assert.Contains(data.Categories, c => c.Name == "Office Supplies");

        FranchiseCompanyBuilder.Apply(data, HandOut(Kensington()), Started);

        Assert.All(data.Categories, c => Assert.NotNull(c.FranchiseAccount));
        Assert.Empty(FranchiseCompanyBuilder.UnmappedCategories(data));
    }

    [Fact]
    public void ANewerTemplateVersion_KeepsTheMonthsAlreadySent()
    {
        var data = KensingtonJanuary();
        Send(data, January);
        var version2 = Template();
        version2.Version = 2;
        version2.Accounts.Add(new FranchiseAccount { Number = "4070", Name = "Online orders", Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true });

        var applied = FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(Kensington(), version2), new DateTime(2027, 3, 1));

        Assert.Equal(1, applied.CategoriesAdded);
        Assert.Equal(9, applied.CategoriesMatched);
        var link = data.Settings.Company.Franchise!;
        Assert.Equal(2, link.Template.Version);
        Assert.Single(link.Sent);
        Assert.Equal(Started, link.StartedFromTemplate);
    }

    [Fact]
    public void ANewRateInANewerVersion_LeavesTheMonthsAlreadySentAsTheyWere()
    {
        var data = KensingtonJanuary();
        var sent = Send(data, January);
        var before = FranchiseLocationBooks.LockedFingerprints(data);
        var version2 = Template();
        version2.Version = 2;
        version2.Fees.Single(f => f.Key == FranchiseFeeKeys.Royalty).Rate = 7m;

        FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(Kensington(), version2), new DateTime(2027, 3, 1));

        var link = data.Settings.Company.Franchise!;
        Assert.Equal(1, sent.TemplateVersion);
        Assert.Equal(before, FranchiseLocationBooks.LockedFingerprints(data));
        Assert.False(FranchiseLocationBooks.NeedsCorrection(data, link, Assert.Single(link.Sent)));
        Assert.Equal(7m, FranchiseLocationBooks.ReportToSend(data, link, new DateTime(2027, 2, 1)).Fees.Single(f => f.Key == FranchiseFeeKeys.Royalty).Rate);
    }

    [Fact]
    public void ATemplateForAnotherSystemLocationOrAnOlderVersion_IsRefused()
    {
        var data = LocationBooks(Kensington());
        data.Settings.Company.Franchise!.Template.Version = 3;
        var otherSystem = Template();
        otherSystem.Id = "another-system";
        otherSystem.Version = 4;
        var newer = Template();
        newer.Version = 4;

        Assert.Contains("another franchise system",
            Assert.Throws<FranchiseFileException>(() => FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(Kensington(), otherSystem), January)).Message);
        Assert.Contains("another location",
            Assert.Throws<FranchiseFileException>(() => FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(QueenWest(), newer), January)).Message);
        Assert.Contains("newer version",
            Assert.Throws<FranchiseFileException>(() => FranchiseCompanyBuilder.ApplyToExisting(data, HandOut(Kensington()), January)).Message);
    }

    [Fact]
    public void TheMonthsReport_IsBuiltFromTheBooks()
    {
        var data = KensingtonJanuary();

        var report = FranchiseLocationBooks.ReportToSend(data, data.Settings.Company.Franchise!, January);

        Assert.Equal(186.40m, report.Refunds);
        Assert.Equal(47986.30m, report.GrossSales);
        Assert.Equal(4188.36m, report.Total);
        Assert.Equal(1482.15m, report.Sales.Single(s => s.Account == "4080").Amount);
        Assert.Equal(0, report.Correction);
        Assert.Equal(TemplateId, report.TemplateId);
    }

    [Fact]
    public void AGiftCardOnTheSecondLine_IsLeftOutOfGrossSales()
    {
        var data = LocationBooks(Kensington());
        var mango = data.Products.Single(p => p.Name == "Sunrise Mango 20 oz");
        var giftCard = data.Products.Single(p => p.Name == "Gift card");
        data.Revenues.Add(new Revenue
        {
            Id = "REV-MIXED-1", Date = new DateTime(2027, 1, 14), OriginalCurrency = "CAD", Amount = 925m, TaxAmount = 43.75m, Total = 968.75m,
            LineItems =
            [
                new LineItem { ProductId = mango.Id, Description = mango.Name, Quantity = 100, UnitPrice = 8.75m },
                new LineItem { ProductId = giftCard.Id, Description = giftCard.Name, Quantity = 1, UnitPrice = 50m }
            ]
        });
        data.InvalidateLookupCaches();

        var report = FranchiseLocationBooks.ReportToSend(data, data.Settings.Company.Franchise!, January);

        Assert.Equal(875m, report.Sales.Single(s => s.Account == "4010").Amount);
        Assert.Equal(50m, report.Sales.Single(s => s.Account == "4090").Amount);
        Assert.Equal(875m, report.GrossSales);
        Assert.Equal(52.50m, report.Fee(FranchiseFeeKeys.Royalty));
    }

    [Fact]
    public void OnlyRefundsOfCountedSales_ComeOffGrossSales()
    {
        var data = LocationBooks(Kensington());
        Sale(data, "4010", new DateTime(2027, 1, 14), 1000m, 50m);
        var tip = Sale(data, "4080", new DateTime(2027, 1, 14), 100m, 0m);
        data.Payments.Add(new Payment { Id = "PAY-REFUND-1", Date = new DateTime(2027, 1, 20), IsRefund = true, Amount = -100m, RefundTaxAmount = 0m, OriginalCurrency = "CAD", RevenueId = tip.Id });
        data.Payments.Add(new Payment { Id = "PAY-REFUND-2", Date = new DateTime(2027, 1, 21), IsRefund = true, Amount = -50m, RefundTaxAmount = 0m, OriginalCurrency = "CAD" });

        var report = FranchiseLocationBooks.ReportToSend(data, data.Settings.Company.Franchise!, January);

        Assert.Equal(0m, report.Refunds);
        Assert.Equal(1000m, report.GrossSales);
    }

    [Fact]
    public void SalesOutsideTheTemplatesAccounts_AreNamed()
    {
        var data = LocationBooks(Kensington());
        var link = data.Settings.Company.Franchise!;
        Sale(data, "4010", new DateTime(2027, 1, 14), 1000m, 50m);
        Assert.Empty(MonthlyReportBuilder.UnmappedSales(data, link, January));

        data.Categories.Add(new Category { Id = "REV-CAT-900", Type = CategoryType.Revenue, Name = "T-shirts" });
        data.Products.Add(new Product { Id = "PRD-900", Name = "Kestrel T-shirt", CategoryId = "REV-CAT-900", Type = CategoryType.Revenue });
        data.InvalidateLookupCaches();
        data.Revenues.Add(new Revenue
        {
            Id = "REV-SHIRT-1", Date = new DateTime(2027, 1, 18), OriginalCurrency = "CAD", Amount = 25m, Total = 25m,
            LineItems = [new LineItem { ProductId = "PRD-900", Description = "Kestrel T-shirt", Quantity = 1, UnitPrice = 25m }]
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-SHIRT-2", Date = new DateTime(2027, 2, 18), OriginalCurrency = "CAD", Amount = 25m, Total = 25m,
            LineItems = [new LineItem { Description = "Sticker", Quantity = 1, UnitPrice = 25m }]
        });

        Assert.Equal(["T-shirts"], MonthlyReportBuilder.UnmappedSales(data, link, January));
        Assert.Equal(["No category"], MonthlyReportBuilder.UnmappedSales(data, link, new DateTime(2027, 2, 1)));
    }

    [Fact]
    public void Sending_LocksTheMonth_AndBooksTheFeesAsOnePaymentToHeadOffice()
    {
        var data = KensingtonJanuary();
        var link = data.Settings.Company.Franchise!;

        var sent = Send(data, January);

        Assert.True(FranchiseLocationBooks.IsLocked(link, new DateTime(2027, 1, 31)));
        Assert.False(FranchiseLocationBooks.IsLocked(link, new DateTime(2027, 2, 1)));
        var expense = Assert.Single(data.Expenses);
        Assert.Equal(expense.Id, sent.ExpenseId);
        Assert.Equal(new DateTime(2027, 2, 10), expense.Date);
        Assert.Equal(new DateTime(2027, 2, 10), expense.PaidDate);
        Assert.Equal([2879.18m, 959.73m, 150.00m], expense.LineItems.Select(l => l.UnitPrice));
        Assert.Equal(199.45m, expense.TaxAmount);
        Assert.Equal(4188.36m, expense.Total);
        Assert.Equal("CA:gst", expense.TaxCodeId);
        Assert.Contains("4471", expense.Notes);
        var headOffice = data.Suppliers.Single(s => s.Id == expense.SupplierId);
        Assert.Equal("Kestrel Franchising Inc.", headOffice.Name);
        Assert.Equal("81472 3390 RT0001", headOffice.TaxNumber);
        Assert.Equal(["6410", "6420", "6430"],
            expense.LineItems.Select(l => data.GetCategory(data.GetProduct(l.ProductId!)!.CategoryId!)!.FranchiseAccount));
    }

    [Fact]
    public void AChangeToASentMonth_NeedsACorrection()
    {
        var data = KensingtonJanuary();
        var link = data.Settings.Company.Franchise!;
        var sent = Send(data, January);
        Assert.False(FranchiseLocationBooks.NeedsCorrection(data, link, sent));

        Sale(data, "4010", new DateTime(2027, 2, 2), 908.25m, 45.41m);
        Assert.False(FranchiseLocationBooks.NeedsCorrection(data, link, sent));

        Sale(data, "4010", new DateTime(2027, 1, 31), 1000m, 50m);
        Assert.True(FranchiseLocationBooks.NeedsCorrection(data, link, sent));
    }

    [Fact]
    public void ACorrectedReport_ReplacesTheFeePayment()
    {
        var data = KensingtonJanuary();
        var link = data.Settings.Company.Franchise!;
        Send(data, January);

        FranchiseLocationBooks.Reopen(link, January);
        Assert.False(FranchiseLocationBooks.IsLocked(link, new DateTime(2027, 1, 15)));
        Sale(data, "4010", new DateTime(2027, 1, 31), 1000m, 50m);
        var corrected = FranchiseLocationBooks.ReportToSend(data, link, January);
        FranchiseLocationBooks.RecordSent(data, link, corrected, ReportDelivery.File, Sent.AddDays(5));

        Assert.Equal(1, corrected.Correction);
        var sent = Assert.Single(link.Sent);
        Assert.Equal(1, sent.Correction);
        Assert.False(sent.Reopened);
        Assert.Equal(4272.36m, Assert.Single(data.Expenses).Total);
        Assert.True(FranchiseLocationBooks.IsLocked(link, new DateTime(2027, 1, 15)));
    }

    [Fact]
    public void AQuebecLocation_ClaimsTheGstAndQstItWasCharged()
    {
        var data = LocationBooks(Plateau());
        Sale(data, "4010", new DateTime(2027, 1, 14), 20001.25m, 2995.19m);

        Send(data, January);

        var expense = Assert.Single(data.Expenses);
        Assert.Equal("CA:gst-qst", expense.TaxCodeId);
        Assert.Equal([87.51m, 174.57m], expense.TaxParts.Select(p => p.Amount));
        Assert.Equal(262.08m, expense.TaxAmount);
        Assert.Equal(1750.11m + 262.08m, expense.Total);
    }

    [Fact]
    public void LockedFingerprints_CoverOnlyMonthsStillLocked()
    {
        var data = KensingtonJanuary();
        var link = data.Settings.Company.Franchise!;
        Send(data, January);
        Assert.Equal([January], FranchiseLocationBooks.LockedFingerprints(data).Keys);

        FranchiseLocationBooks.Reopen(link, January);

        Assert.Empty(FranchiseLocationBooks.LockedFingerprints(data));
    }
}
