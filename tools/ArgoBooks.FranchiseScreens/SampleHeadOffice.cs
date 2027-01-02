using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;

namespace ArgoBooks.FranchiseScreens;

/// <summary>
/// Kestrel Franchising Inc. in Toronto, head office of 14 Kestrel Smoothie Bars in Ontario and Alberta, on Friday 12 February 2027.
/// Twelve locations have sent January's report, for $506,887.15 of gross sales and $46,144.99 of fees with tax; Waterloo and Downtown Edmonton have not.
/// </summary>
internal static class SampleHeadOffice
{
    public const string Name = "Kestrel Franchising Inc.";

    public static readonly DateTime January = new(2027, 1, 1);
    public static readonly DateTime December = new(2026, 12, 1);

    private static readonly string[] SalesAccounts = ["4010", "4020", "4030", "4040", "4050", "4060"];
    private static readonly decimal[] SalesShares = [0.656m, 0.165m, 0.050m, 0.023m, 0.035m];

    /// <summary>A location's January profit and loss as shares of its net sales: cost of sales, labour, occupancy and other operating costs.</summary>
    private static readonly Dictionary<int, (decimal Cost, decimal Labour, decimal Occupancy, decimal Other)> Shares = new()
    {
        [101] = (29.8m, 30.9m, 19.6m, 6.0m),
        [102] = (30.2m, 31.2m, 16.8m, 6.1m),
        [103] = (30.6m, 34.1m, 17.2m, 6.4m),
        [104] = (29.4m, 29.8m, 18.1m, 5.8m),
        [105] = (30.9m, 31.6m, 15.2m, 6.2m),
        [106] = (33.4m, 32.2m, 12.8m, 6.5m),
        [107] = (30.1m, 31.8m, 14.9m, 6.3m),
        [108] = (31.5m, 32.8m, 15.9m, 6.6m),
        [109] = (31.2m, 32.5m, 13.6m, 6.4m),
        [110] = (30.0m, 30.6m, 15.1m, 6.0m),
        [111] = (30.4m, 31.4m, 15.8m, 6.2m),
        [113] = (31.0m, 32.0m, 13.9m, 6.3m),
        [114] = (32.2m, 33.1m, 17.4m, 6.7m)
    };

    /// <summary>December's gross sales against January's, since the malls are busier before the holidays and the high streets quieter.</summary>
    private static readonly Dictionary<int, decimal> DecemberFactor = new()
    {
        [101] = 0.914m, [102] = 0.936m, [103] = 0.902m, [104] = 1.042m, [105] = 0.948m, [106] = 0.921m, [107] = 0.897m,
        [108] = 0.933m, [109] = 0.908m, [110] = 0.889m, [111] = 0.917m, [113] = 0.924m, [114] = 0.951m
    };

    /// <summary>When each January report came in, and how; a missing location has none.</summary>
    private static readonly Dictionary<int, (DateTime At, ReportDelivery How)> JanuaryReceived = new()
    {
        [104] = (new DateTime(2027, 2, 1, 16, 22, 0), ReportDelivery.ThroughArgo),
        [101] = (new DateTime(2027, 2, 2, 9, 5, 0), ReportDelivery.ThroughArgo),
        [110] = (new DateTime(2027, 2, 2, 20, 48, 0), ReportDelivery.ThroughArgo),
        [102] = (new DateTime(2027, 2, 3, 8, 37, 0), ReportDelivery.ThroughArgo),
        [107] = (new DateTime(2027, 2, 3, 9, 54, 0), ReportDelivery.ThroughArgo),
        [112] = (SampleKensington.JanuarySent, ReportDelivery.ThroughArgo),
        [103] = (new DateTime(2027, 2, 4, 11, 16, 0), ReportDelivery.ThroughArgo),
        [105] = (new DateTime(2027, 2, 4, 14, 3, 0), ReportDelivery.ThroughArgo),
        [111] = (new DateTime(2027, 2, 4, 21, 30, 0), ReportDelivery.ThroughArgo),
        [109] = (new DateTime(2027, 2, 5, 10, 12, 0), ReportDelivery.ThroughArgo),
        [113] = (new DateTime(2027, 2, 5, 17, 45, 0), ReportDelivery.ThroughArgo),
        [106] = (new DateTime(2027, 2, 6, 13, 28, 0), ReportDelivery.File)
    };

    public static void Fill(CompanyData data)
    {
        var book = new SampleBook(data);
        book.Company(Name, "ON", "Toronto", "Suite 410, 88 Spadina Avenue", "M5V 2J4", "reports@kestrelsmoothiebar.ca", "416-555-0148");
        book.Category(CategoryType.Revenue, "Royalties", "🏷️");
        book.Category(CategoryType.Revenue, "Brand fund contributions", "📢");
        book.Category(CategoryType.Revenue, "Technology fees", "💻");
        book.Category(CategoryType.Revenue, "Initial franchise fees", "🔑");
        book.Category(CategoryType.Expense, "Head office salaries", "👥");
        book.Category(CategoryType.Expense, "Brand fund advertising", "📣");
        book.Category(CategoryType.Expense, "Point of sale and app licences", "💻");
        book.Category(CategoryType.Expense, "Office rent", "🏢");
        book.Category(CategoryType.Expense, "Professional fees", "⚖️");

        var template = SampleTemplate.Build();
        var books = new FranchiseBooks { Template = template };
        foreach (var site in SampleTemplate.Sites)
        {
            var customer = book.Customer(site.Owner, site.LegalName, site.Address, site.City, site.Province, site.PostalCode, site.Email, site.Phone);
            books.Locations.Add(SampleTemplate.Location(site, customer.Id));
        }

        var invoice = 0;
        foreach (var location in books.Locations.OrderBy(l => l.Number))
        {
            var site = SampleTemplate.Sites.First(s => s.Number == location.Number);
            var report = location.Number == 112
                ? SampleKensington.ReportAsSent(December)
                : Generated(template, location, December, Math.Round(site.January * DecemberFactor[location.Number], 2), location.Number * 7);
            var received = location.Number == 112 ? SampleKensington.DecemberSent : new DateTime(2027, 1, 2 + location.Number % 4, 9 + location.Number % 9, 14, 0);
            report.SentAt ??= received;
            report.SentBy ??= location.Owner;
            books.Reports.Add(new ReceivedReport
            {
                Report = report, ReceivedAt = received, Delivery = ReportDelivery.ThroughArgo, InvoiceId = $"INV-2027-{++invoice:0000}",
                Payment = ReportPayment.Paid, PaymentDate = report.PaymentDate
            });
        }

        foreach (var (number, (at, how)) in JanuaryReceived.OrderBy(r => r.Value.At))
        {
            var location = books.Locations.First(l => l.Number == number);
            var site = SampleTemplate.Sites.First(s => s.Number == number);
            var report = number == 112 ? SampleKensington.ReportAsSent(January) : Generated(template, location, January, site.January, number);
            report.SentAt ??= at;
            report.SentBy ??= location.Owner;
            var returned = number == 103;
            books.Reports.Add(new ReceivedReport
            {
                Report = report, ReceivedAt = at, Delivery = how, InvoiceId = $"INV-2027-{++invoice:0000}",
                Payment = returned ? ReportPayment.Returned : ReportPayment.Paid,
                PaymentDate = returned ? report.PaymentDate.AddDays(1) : report.PaymentDate
            });
        }
        books.Reminders.Add(new ReportReminder { Location = 108, Month = January, SentAt = new DateTime(2027, 2, 8, 9, 30, 0) });
        data.Franchise = books;
    }

    /// <summary>A location's report made from its gross sales and the shares of its profit and loss, worked out the way the location's own books would.</summary>
    private static MonthlyReport Generated(FranchiseTemplate template, FranchiseLocation location, DateTime month, decimal gross, int seed)
    {
        var refunds = Math.Round(gross * 0.0039m, 2, MidpointRounding.AwayFromZero);
        var counted = gross + refunds;
        var sales = SalesShares.Select(s => Math.Round(counted * s, 2, MidpointRounding.AwayFromZero)).ToList();
        sales.Add(counted - sales.Sum());
        var report = new MonthlyReport
        {
            Location = location.Number, LocationName = location.Name, LegalName = location.LegalName, Province = location.Province, Month = month,
            TemplateVersion = template.Version, Refunds = refunds
        };
        for (var i = 0; i < SalesAccounts.Length; i++)
        {
            var account = template.Account(SalesAccounts[i])!;
            report.Sales.Add(new AccountAmount { Account = account.Number, Name = account.Name, Amount = sales[i], Counts = true });
        }
        foreach (var (number, share) in new[] { ("4080", 0.031m), ("4090", month.Month == 12 ? 0.089m : 0.026m) })
        {
            var account = template.Account(number)!;
            report.Sales.Add(new AccountAmount
            {
                Account = number, Name = account.Name, Amount = Math.Round(gross * share, 2), Counts = false, LeftOutBecause = account.LeftOutBecause
            });
        }
        RoyaltyCalculator.Work(report, template, location.Agreement);

        var (cost, labour, occupancy, other) = Shares[location.Number];
        var wobble = month.Month == 12 ? 0.4m * ((seed % 5) - 2) / 2 : 0m;
        var amounts = new Dictionary<string, decimal>();
        for (var i = 0; i < SalesAccounts.Length; i++)
            amounts[SalesAccounts[i]] = sales[i];
        SplitInto(amounts, gross * (cost + wobble) / 100m, ("5010", 0.598m), ("5020", 0.202m), ("5030", 0.084m), ("5040", 0m));
        SplitInto(amounts, gross * (labour - wobble) / 100m, ("6010", 0.922m), ("6020", 0m));
        SplitInto(amounts, gross * occupancy / 100m, ("6110", 0.774m), ("6120", 0.146m), ("6130", 0m));
        SplitInto(amounts, gross * other / 100m, ("6210", 0.283m), ("6220", 0.2795m), ("6310", 0.1327m), ("6510", 0.1056m), ("6520", 0.0879m),
            ("6530", 0.0713m), ("6540", 0m));
        foreach (var fee in report.Fees)
            amounts[fee.Account] = fee.Amount;
        foreach (var account in template.Accounts.Where(a => a.Kind != FranchiseAccountKind.Sales || a.CountsTowardGrossSales))
            report.ProfitAndLoss.Add(new AccountAmount { Account = account.Number, Name = account.Name, Amount = amounts.GetValueOrDefault(account.Number) });
        return report;
    }

    /// <summary>Splits a line's total over its accounts, with the last account taking what is left so the parts add up to the cent.</summary>
    private static void SplitInto(Dictionary<string, decimal> amounts, decimal total, params (string Account, decimal Share)[] parts)
    {
        total = Math.Round(total, 2, MidpointRounding.AwayFromZero);
        var left = total;
        for (var i = 0; i < parts.Length; i++)
        {
            var amount = i == parts.Length - 1 ? left : Math.Round(total * parts[i].Share, 2, MidpointRounding.AwayFromZero);
            amounts[parts[i].Account] = amount;
            left -= amount;
        }
    }
}
