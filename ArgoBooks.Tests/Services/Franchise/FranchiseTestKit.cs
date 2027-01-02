using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Franchise;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>Kestrel Smoothie Bar from the design: its template, three of its locations, and their books on either side.</summary>
internal static class FranchiseTestKit
{
    public const string TemplateId = "kestrel-template";
    public static readonly DateTime December = new(2026, 12, 1);
    public static readonly DateTime January = new(2027, 1, 1);
    public static readonly DateTime Started = new(2026, 12, 14);

    public static FranchiseTemplate Template() => new()
    {
        Id = TemplateId,
        SystemName = "Kestrel Smoothie Bar",
        Version = 1,
        UpdatedAt = new DateTime(2026, 12, 4),
        HeadOffice = new FranchiseHeadOffice
        {
            LegalName = "Kestrel Franchising Inc.", Address = ["Suite 410, 88 Spadina Avenue", "Toronto ON M5V 2J4"],
            ReportsEmail = "reports@kestrelsmoothiebar.ca", Phone = "416-555-0148", GstNumber = "81472 3390 RT0001", CompanyId = "kestrel-head-office"
        },
        Accounts =
        [
            new FranchiseAccount { Number = "4010", Name = "Smoothies", Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true, TaxCode = FranchiseTaxCodes.Sales },
            new FranchiseAccount { Number = "4050", Name = "Catering", Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true, TaxCode = FranchiseTaxCodes.Sales },
            new FranchiseAccount { Number = "4080", Name = "Tips collected for staff", Kind = FranchiseAccountKind.Sales, LeftOutBecause = "Tips belong to the staff." },
            new FranchiseAccount
            {
                Number = "4090", Name = "Gift cards sold", Kind = FranchiseAccountKind.Sales, TaxCode = FranchiseTaxCodes.GiftCards,
                LeftOutBecause = "Counted when a card is spent."
            },
            new FranchiseAccount { Number = "5010", Name = "Fruit and produce", Kind = FranchiseAccountKind.CostOfSales },
            new FranchiseAccount { Number = "6110", Name = "Rent", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Sales },
            new FranchiseAccount { Number = "6410", Name = "Royalties", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Fees },
            new FranchiseAccount { Number = "6420", Name = "Brand fund", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Fees },
            new FranchiseAccount { Number = "6430", Name = "Technology fee", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Fees }
        ],
        Menu =
        [
            new FranchiseMenuItem { Name = "Sunrise Mango", Size = "20 oz", AccountNumber = "4010", Price = 8.75m },
            new FranchiseMenuItem { Name = "Catering tray of 10 smoothies", AccountNumber = "4050", Price = 79.00m, PriceMayChange = false },
            new FranchiseMenuItem { Name = "Gift card", AccountNumber = "4090", PriceMayChange = false }
        ],
        TaxCodes =
        [
            new FranchiseTaxCode { Key = FranchiseTaxCodes.Sales, Name = "Standard rate", Rates = new() { ["AB"] = 5m, ["ON"] = 13m, ["QC"] = 14.975m } },
            new FranchiseTaxCode { Key = FranchiseTaxCodes.GiftCards, Name = "Gift card sales", Rates = new() { ["AB"] = 0m, ["ON"] = 0m, ["QC"] = 0m } },
            new FranchiseTaxCode { Key = FranchiseTaxCodes.Fees, Name = "Franchise fees", Rates = new() { ["AB"] = 5m, ["ON"] = 13m, ["QC"] = 14.975m } }
        ],
        Fees =
        [
            new FranchiseFee { Key = FranchiseFeeKeys.Royalty, Name = "Royalty", Basis = FeeBasis.PercentOfGrossSales, Rate = 6m, AccountNumber = "6410" },
            new FranchiseFee { Key = FranchiseFeeKeys.AdFund, Name = "Brand fund", Basis = FeeBasis.PercentOfGrossSales, Rate = 2m, AccountNumber = "6420" },
            new FranchiseFee { Key = FranchiseFeeKeys.Technology, Name = "Technology fee", Basis = FeeBasis.Monthly, Rate = 150m, AccountNumber = "6430" }
        ]
    };

    public static FranchiseLocation Kensington() => Location(112, "Kensington", "Calgary", "AB", "2287416 Alberta Ltd.", "Nadia Kowalczyk", "4471");

    /// <summary>Queen West, whose older agreement has a 5% royalty.</summary>
    public static FranchiseLocation QueenWest()
    {
        var location = Location(101, "Queen West", "Toronto", "ON", "2511034 Ontario Inc.", "Marco Bellini", "2208");
        location.Agreement.Rates[FranchiseFeeKeys.Royalty] = 5m;
        return location;
    }

    public static FranchiseLocation Plateau() => Location(115, "Plateau", "Montréal", "QC", "9412-3358 Québec inc.", "Élise Gagnon", "5520");

    private static FranchiseLocation Location(int number, string name, string city, string province, string legalName, string owner, string ending) => new()
    {
        Number = number, Name = name, City = city, Province = province, Address = "1 Main Street", LegalName = legalName, Owner = owner,
        Email = $"{name.Replace(" ", string.Empty).ToLowerInvariant()}@example.ca", Opened = new DateTime(2024, 8, 17),
        ReportKey = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"kestrel-{number}"))),
        Agreement = new FranchiseAgreement
        {
            Signed = new DateTime(2024, 6, 3), TermEnds = new DateTime(2034, 6, 2), Collection = FeeCollection.PreAuthorizedDebit, AccountEnding = ending
        }
    };

    public static TemplateHandOut HandOut(FranchiseLocation location, FranchiseTemplate? template = null) => new()
    {
        Template = template ?? Template(), Location = location, HandedOut = new DateTime(2026, 12, 7)
    };

    /// <summary>A month's report with the counted sales, refunds, and tips and gift cards left out, worked out at the location's rates.</summary>
    public static MonthlyReport Report(FranchiseLocation location, DateTime month, decimal sales, decimal refunds, FranchiseTemplate? template = null)
    {
        var report = new MonthlyReport
        {
            Location = location.Number, LocationName = location.Name, LegalName = location.LegalName, Province = location.Province, Month = month,
            TemplateVersion = 1, TemplateId = TemplateId, Refunds = refunds,
            Sales =
            [
                new AccountAmount { Account = "4010", Name = "Smoothies", Amount = sales, Counts = true },
                new AccountAmount { Account = "4080", Name = "Tips collected for staff", Amount = 1482.15m, LeftOutBecause = "Tips belong to the staff." },
                new AccountAmount { Account = "4090", Name = "Gift cards sold", Amount = 1275.00m, LeftOutBecause = "Counted when a card is spent." }
            ]
        };
        RoyaltyCalculator.Work(report, template ?? Template(), location.Agreement);
        return report;
    }

    /// <summary>Kestrel Franchising Inc.'s company, with its franchise books holding the template and the given locations.</summary>
    public static CompanyData HeadOffice(params FranchiseLocation[] locations)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Kestrel Franchising Inc.";
        company.Address = "Suite 410, 88 Spadina Avenue";
        company.City = "Toronto";
        company.ProvinceState = "ON";
        company.PostalCode = "M5V 2J4";
        company.Country = "Canada";
        data.Settings.Localization.Currency = "CAD";
        data.Franchise = new FranchiseBooks { Template = Template(), Locations = [.. locations] };
        return data;
    }

    /// <summary>A location's company, started from its template file.</summary>
    public static CompanyData LocationBooks(FranchiseLocation location)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = location.LegalName;
        company.City = location.City;
        company.ProvinceState = location.Province;
        company.Country = "Canada";
        data.Settings.Localization.Currency = "CAD";
        FranchiseCompanyBuilder.Apply(data, HandOut(location), Started, "Kestrel Smoothie Bar " + location.Name);
        return data;
    }

    /// <summary>A sale booked to one of the template's accounts, through a product in that account's category.</summary>
    public static Revenue Sale(CompanyData data, string account, DateTime date, decimal beforeTax, decimal tax)
    {
        var category = data.Categories.First(c => c.FranchiseAccount == account);
        var product = data.Products.FirstOrDefault(p => p.CategoryId == category.Id);
        if (product == null)
        {
            product = new Product { Id = new IdGenerator(data).NextProductId(), Name = category.Name, CategoryId = category.Id, Type = CategoryType.Revenue };
            data.Products.Add(product);
        }
        var revenue = new Revenue
        {
            Id = new IdGenerator(data).NextRevenueId(date), Date = date, OriginalCurrency = "CAD", Amount = beforeTax, TaxAmount = tax, Total = beforeTax + tax,
            LineItems = [new LineItem { ProductId = product.Id, Description = category.Name, Quantity = 1, UnitPrice = beforeTax }]
        };
        data.Revenues.Add(revenue);
        data.InvalidateLookupCaches();
        return revenue;
    }
}
