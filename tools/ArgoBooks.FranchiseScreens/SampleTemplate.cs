using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;

namespace ArgoBooks.FranchiseScreens;

/// <summary>Kestrel Smoothie Bar's company template and its fourteen locations, as head office keeps them.</summary>
internal static class SampleTemplate
{
    public static readonly DateTime Saved = new(2026, 12, 4);
    public static readonly DateTime HandedOut = new(2026, 12, 7);

    public static FranchiseTemplate Build() => new()
    {
        Id = "c6a9d3f2-5b47-4e1a-9f0c-kestrel-v1",
        SystemName = "Kestrel Smoothie Bar",
        Version = 1,
        UpdatedAt = Saved,
        HeadOffice = new FranchiseHeadOffice
        {
            LegalName = "Kestrel Franchising Inc.",
            Address = ["Suite 410, 88 Spadina Avenue", "Toronto ON M5V 2J4"],
            ReportsEmail = "reports@kestrelsmoothiebar.ca",
            Phone = "416-555-0148",
            GstNumber = "81472 3390 RT0001",
            CompanyId = "kestrel-head-office"
        },
        Accounts =
        [
            Sales("4010", "Smoothies", "🥤"),
            Sales("4020", "Bowls", "🥣"),
            Sales("4030", "Add-ons and boosts", "➕"),
            Sales("4040", "Packaged and retail", "🛍️"),
            Sales("4050", "Catering", "🧺"),
            Sales("4060", "Delivery app sales", "🛵"),
            new FranchiseAccount
            {
                Number = "4080", Name = "Tips collected for staff", Kind = FranchiseAccountKind.Sales, Icon = "💵",
                LeftOutBecause = "Tips belong to the staff and are paid out to them."
            },
            new FranchiseAccount
            {
                Number = "4090", Name = "Gift cards sold", Kind = FranchiseAccountKind.Sales, Icon = "🎁", TaxCode = FranchiseTaxCodes.GiftCards,
                LeftOutBecause = "Counted when a card is spent, as a sale of what it buys."
            },
            Cost("5010", "Fruit and produce", "🍓"),
            Cost("5020", "Dairy and plant milks", "🥛"),
            Cost("5030", "Supplements and boosts", "💊"),
            Cost("5040", "Cups, lids and straws", "🥡"),
            Expense("6010", "Wages", "👥"),
            Expense("6020", "Employer payroll costs", "🧾"),
            Expense("6110", "Rent", "🏬"),
            Expense("6120", "Common area and property tax", "🏢"),
            Expense("6130", "Utilities", "💡"),
            Expense("6210", "Delivery app commissions", "📱"),
            Expense("6220", "Card processing fees", "💳"),
            Expense("6310", "Local marketing", "📣"),
            Expense("6410", "Royalties", "🏷️", FranchiseTaxCodes.Fees),
            Expense("6420", "Brand fund", "📢", FranchiseTaxCodes.Fees),
            Expense("6430", "Technology fee", "💻", FranchiseTaxCodes.Fees),
            Expense("6510", "Repairs and maintenance", "🔧"),
            Expense("6520", "Insurance", "🛡️"),
            Expense("6530", "Cleaning and supplies", "🧽"),
            Expense("6540", "Accounting and bank fees", "🏦")
        ],
        Menu =
        [
            Item("Sunrise Mango", "20 oz", "4010", 8.75m),
            Item("Green Machine", "20 oz", "4010", 9.25m),
            Item("Berry Peak", "20 oz", "4010", 8.75m),
            Item("Peanut Butter Power", "20 oz", "4010", 9.50m),
            Item("Tropical Tide", "20 oz", "4010", 8.75m),
            Item("Acai Bowl", null, "4020", 12.95m),
            Item("Pitaya Bowl", null, "4020", 13.45m),
            Item("Protein boost", null, "4030", 1.75m),
            Item("Collagen boost", null, "4030", 2.00m),
            Item("Cold-pressed juice", "355 ml", "4040", 7.50m),
            Item("Kestrel tumbler", null, "4040", 24.00m, fixedPrice: true),
            Item("Catering tray of 10 smoothies", null, "4050", 79.00m, fixedPrice: true),
            Item("Gift card", null, "4090", null, fixedPrice: true)
        ],
        TaxCodes =
        [
            new FranchiseTaxCode
            {
                Key = FranchiseTaxCodes.Sales, Name = "Standard rate", Rates = new() { ["AB"] = 5m, ["ON"] = 13m },
                UsedFor = "Food and drink, retail, catering and most purchases."
            },
            new FranchiseTaxCode
            {
                Key = FranchiseTaxCodes.GiftCards, Name = "Gift card sales", Rates = new() { ["AB"] = 0m, ["ON"] = 0m },
                UsedFor = "Selling a gift card is not a sale. The tax is charged on what the card buys when it is spent."
            },
            new FranchiseTaxCode
            {
                Key = FranchiseTaxCodes.Fees, Name = "Franchise fees", Rates = new() { ["AB"] = 5m, ["ON"] = 13m },
                UsedFor = "The royalty, brand fund and technology fees head office charges each location."
            }
        ],
        ReportLayout =
        [
            new FranchiseReportLine { Title = "Sales", Accounts = ["4010", "4020", "4030", "4040", "4050", "4060"] },
            new FranchiseReportLine { Title = "Refunds", Accounts = [ReportLayoutFigures.Refunds] },
            new FranchiseReportLine { Title = "Net sales", TotalOf = ["Sales", "Refunds"], IsTotal = true },
            new FranchiseReportLine { Title = "Cost of sales", Accounts = ["5010", "5020", "5030", "5040"], ShowShare = true },
            new FranchiseReportLine { Title = "Gross profit", TotalOf = ["Net sales", "-Cost of sales"], IsTotal = true, ShowShare = true },
            new FranchiseReportLine { Title = "Labour", Accounts = ["6010", "6020"], ShowShare = true },
            new FranchiseReportLine { Title = "Occupancy", Accounts = ["6110", "6120", "6130"], ShowShare = true },
            new FranchiseReportLine { Title = "Franchise fees", Accounts = ["6410", "6420", "6430"], ShowShare = true },
            new FranchiseReportLine { Title = "Other operating costs", Accounts = ["6210", "6220", "6310", "6510", "6520", "6530", "6540"], ShowShare = true },
            new FranchiseReportLine
            {
                Title = "Location profit", TotalOf = ["Gross profit", "-Labour", "-Occupancy", "-Franchise fees", "-Other operating costs"],
                IsTotal = true, ShowShare = true
            }
        ],
        Fees =
        [
            new FranchiseFee
            {
                Key = FranchiseFeeKeys.Royalty, Name = "Royalty", Basis = FeeBasis.PercentOfGrossSales, Rate = 6m, AccountNumber = "6410",
                Purpose = "The right to run a Kestrel Smoothie Bar and use its name, recipes and systems."
            },
            new FranchiseFee
            {
                Key = FranchiseFeeKeys.AdFund, Name = "Brand fund", Basis = FeeBasis.PercentOfGrossSales, Rate = 2m, AccountNumber = "6420",
                Purpose = "Pooled for advertising across the system. Head office reports what the fund spent to every location each year."
            },
            new FranchiseFee
            {
                Key = FranchiseFeeKeys.Technology, Name = "Technology fee", Basis = FeeBasis.Monthly, Rate = 150m, AccountNumber = "6430",
                Purpose = "The point of sale, online ordering and the loyalty app."
            }
        ]
    };

    private static FranchiseAccount Sales(string number, string name, string icon) => new()
    {
        Number = number, Name = name, Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true, TaxCode = FranchiseTaxCodes.Sales, Icon = icon
    };

    private static FranchiseAccount Cost(string number, string name, string icon) => new()
    {
        Number = number, Name = name, Kind = FranchiseAccountKind.CostOfSales, Icon = icon
    };

    private static FranchiseAccount Expense(string number, string name, string icon, string? taxCode = null) => new()
    {
        Number = number, Name = name, Kind = FranchiseAccountKind.Expense, Icon = icon, TaxCode = taxCode
    };

    private static FranchiseMenuItem Item(string name, string? size, string account, decimal? price, bool fixedPrice = false) => new()
    {
        Name = name, Size = size, AccountNumber = account, Price = price, PriceMayChange = !fixedPrice
    };

    /// <summary>One location as head office keeps it, with the franchisee, the agreement and the customer its fees are invoiced to.</summary>
    public sealed record Site(int Number, string Name, string City, string Province, string Address, string PostalCode, string LegalName, string Owner,
        string Email, string Phone, DateTime Opened, DateTime Signed, string AccountEnding, decimal January, decimal? Royalty = null);

    public static readonly Site[] Sites =
    [
        new(101, "Queen West", "Toronto", "ON", "612 Queen Street West", "M6J 1E4", "2511034 Ontario Inc.", "Marco Bellini", "marco@queenwestblends.ca",
            "416-555-0171", new(2017, 5, 6), new(2017, 5, 1), "2208", 52418.60m, Royalty: 5m),
        new(102, "Yonge and Eglinton", "Toronto", "ON", "2350 Yonge Street", "M4P 2E4", "Sunrise Blends Inc.", "Grace Oyelaran", "grace@sunriseblends.ca",
            "416-555-0192", new(2019, 3, 16), new(2019, 2, 11), "6613", 46905.35m),
        new(103, "Liberty Village", "Toronto", "ON", "85 Hanna Avenue", "M6K 3S3", "2608817 Ontario Inc.", "Daniel Cho", "daniel@libertysmoothies.ca",
            "647-555-0133", new(2019, 9, 7), new(2019, 7, 22), "3390", 41276.90m),
        new(104, "Square One", "Mississauga", "ON", "100 City Centre Drive", "L5B 2C9", "Mehta Foods Ltd.", "Rohan Mehta", "rohan@mehtafoods.ca",
            "905-555-0118", new(2020, 2, 1), new(2019, 11, 18), "7721", 58632.15m),
        new(105, "Kerr Street", "Oakville", "ON", "174 Kerr Street", "L6K 3A7", "Lakeshore Smoothies Inc.", "Julie Fournier", "julie@lakeshoresmoothies.ca",
            "905-555-0164", new(2021, 6, 12), new(2021, 4, 6), "1184", 38114.70m),
        new(106, "Locke Street", "Hamilton", "ON", "231 Locke Street South", "L8P 4B4", "2703355 Ontario Inc.", "Sam Petrovic", "sam@lockestblends.ca",
            "905-555-0109", new(2021, 10, 2), new(2021, 8, 30), "5046", 33487.25m),
        new(107, "The Glebe", "Ottawa", "ON", "812 Bank Street", "K1S 3W1", "Glebe Blends Ltd.", "Aisha Rahman", "aisha@glebeblends.ca",
            "613-555-0126", new(2022, 4, 23), new(2022, 2, 14), "9037", 36958.40m),
        new(108, "Uptown Waterloo", "Waterloo", "ON", "42 King Street North", "N2J 2W8", "2755120 Ontario Inc.", "Kevin Tran", "kevin@uptownblends.ca",
            "519-555-0147", new(2022, 11, 5), new(2022, 9, 19), "2875", 29846.55m),
        new(109, "Richmond Row", "London", "ON", "515 Richmond Street", "N6A 3E9", "Forest City Fresh Inc.", "Laura Mendes", "laura@forestcityfresh.ca",
            "519-555-0182", new(2023, 5, 13), new(2023, 3, 27), "4402", 31702.80m),
        new(110, "Beltline", "Calgary", "AB", "1015 17 Avenue SW", "T2T 0A9", "2198834 Alberta Ltd.", "Chris Olsen", "chris@beltlineblends.ca",
            "403-555-0135", new(2023, 9, 9), new(2023, 7, 10), "8160", 44319.65m),
        new(111, "Mission", "Calgary", "AB", "2119 4 Street SW", "T2S 1W8", "Elbow River Blends Ltd.", "Fatima Haddad", "fatima@elbowriverblends.ca",
            "403-555-0158", new(2024, 3, 2), new(2024, 1, 15), "6294", 39870.10m),
        new(112, "Kensington", "Calgary", "AB", "1142 Kensington Road NW", "T2N 3P5", "2287416 Alberta Ltd.", "Nadia Kowalczyk", "nadia@kensingtonblends.ca",
            "403-555-0117", new(2024, 8, 17), new(2024, 6, 3), "4471", 47986.30m),
        new(113, "Whyte Avenue", "Edmonton", "AB", "10342 82 Avenue NW", "T6E 1Z8", "2240091 Alberta Ltd.", "Jordan Lee", "jordan@whyteaveblends.ca",
            "780-555-0121", new(2025, 2, 8), new(2024, 12, 2), "3318", 35214.95m),
        new(114, "Downtown", "Edmonton", "AB", "10150 Jasper Avenue", "T5J 1W4", "2301776 Alberta Ltd.", "Harpreet Gill", "harpreet@jasperblends.ca",
            "780-555-0143", new(2025, 9, 13), new(2025, 7, 21), "7059", 27658.40m)
    ];

    /// <summary>The key a location's reports are locked with, made up the same on every run.</summary>
    public static string ReportKey(int number) => Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"kestrel-{number}")));

    public static FranchiseLocation Location(Site site, string? customerId = null)
    {
        var agreement = new FranchiseAgreement
        {
            Signed = site.Signed,
            TermEnds = site.Signed.AddYears(10).AddDays(-1),
            Collection = FeeCollection.PreAuthorizedDebit,
            AccountEnding = site.AccountEnding
        };
        if (site.Royalty is { } royalty)
            agreement.Rates[FranchiseFeeKeys.Royalty] = royalty;
        return new FranchiseLocation
        {
            Number = site.Number, Name = site.Name, City = site.City, Province = site.Province, Address = site.Address, LegalName = site.LegalName,
            Owner = site.Owner, Email = site.Email, Phone = site.Phone, Opened = site.Opened, Agreement = agreement, CustomerId = customerId,
            ReportKey = ReportKey(site.Number), TemplateVersion = 1, TemplateHandedOut = HandedOut
        };
    }

    public static Site Kensington => Sites.First(s => s.Number == 112);
}
