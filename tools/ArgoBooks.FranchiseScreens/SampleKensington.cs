using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Franchise;

namespace ArgoBooks.FranchiseScreens;

/// <summary>
/// Kestrel Smoothie Bar Kensington in Calgary, location 112, whose company was started from head office's template on 14 December 2026.
/// Its January 2027 books add up to the design's statement: $47,986.30 of gross sales, fees of $3,988.91 plus $199.45 of GST, and a location profit of $3,361.44.
/// </summary>
internal static class SampleKensington
{
    public const string Name = "2287416 Alberta Ltd.";
    public const string OperatingAs = "Kestrel Smoothie Bar Kensington";

    public static readonly DateTime Started = new(2026, 12, 14);
    public static readonly DateTime December = new(2026, 12, 1);
    public static readonly DateTime January = new(2027, 1, 1);
    public static readonly DateTime DecemberSent = new(2027, 1, 4, 9, 12, 0);
    public static readonly DateTime JanuarySent = new(2027, 2, 3, 10, 41, 0);
    public const string JanuaryNote = "Catering was up with two office orders from the Kensington Road clinics.";

    private const decimal Gst = 5m;

    /// <summary>The file head office handed this location: the template with the location's own number, agreement and key.</summary>
    public static TemplateHandOut HandOut() => new()
    {
        Template = SampleTemplate.Build(),
        Location = SampleTemplate.Location(SampleTemplate.Kensington),
        HandedOut = SampleTemplate.HandedOut
    };

    public static void Fill(CompanyData data)
    {
        var book = new SampleBook(data);
        book.Company(Name, "AB", "Calgary", "1142 Kensington Road NW", "T2N 3P5", "nadia@kensingtonblends.ca", "403-555-0117");
        FranchiseCompanyBuilder.Apply(data, HandOut(), Started, OperatingAs);

        var clinics = book.Category(CategoryType.Revenue, "Clinic orders", "🩺", book.Account("4050"));
        book.ItemFor(clinics, "Clinic catering order");
        var familyClinic = book.Customer("Dr. Amira Saleh", "Kensington Road Family Clinic", "1220 Kensington Road NW", "Calgary", "AB", "T2N 3P7",
            "office@kensingtonfamilyclinic.ca", "403-555-0190");
        var physio = book.Customer("Owen Brandt", "Kensington Road Physiotherapy", "1306 Kensington Road NW", "Calgary", "AB", "T2N 3R1",
            "front@kensingtonphysio.ca", "403-555-0162");
        var headOffice = book.Supplier("Kestrel Franchising Inc.", "Toronto", "ON", "reports@kestrelsmoothiebar.ca");
        var suppliers = new Suppliers(book);

        Month(book, suppliers, December, new Figures
        {
            Smoothies = 26940.35m, Bowls = 6512.80m, AddOns = 2051.40m, Packaged = 1488.60m, Delivery = 3894.25m, Tips = 1296.40m,
            GiftCards = [500, 250, 100, 75, 300, 150, 200, 125, 400, 250, 100, 350, 175, 225, 300, 160, 200],
            Catering =
            [
                (new DateTime(2026, 12, 4), "Catering, Riley Park Dental holiday lunch", 474.00m),
                (new DateTime(2026, 12, 11), "Catering, SAIT faculty office party", 632.00m),
                (new DateTime(2026, 12, 17), "Catering, Hillhurst Community Association", 395.00m),
                (new DateTime(2026, 12, 19), "Catering, Kensington BIA volunteer night", 809.00m)
            ],
            Refunds = [(new DateTime(2026, 12, 9), 38.60m, "Order made with the wrong milk"), (new DateTime(2026, 12, 22), 52.10m, "Delivery order arrived late")],
            Produce = 7620.40m, Dairy = 2571.15m, Supplements = 1062.80m, Cups = 1498.35m, Wages = 13480.90m, PayrollCosts = 1139.20m,
            Utilities = 688.75m, DeliveryCommissions = 974.60m, CardFees = 761.30m, Marketing = 650.00m, Repairs = 0m, Cleaning = 198.40m
        }, seed: 12);

        Month(book, suppliers, January, new Figures
        {
            Smoothies = 31482.50m, Bowls = 7916.25m, AddOns = 2384.75m, Packaged = 1126.40m, Delivery = 3412.80m, Tips = 1482.15m,
            GiftCards = [250, 100, 75, 150, 200, 50, 125, 225, 100],
            Catering =
            [
                (new DateTime(2027, 1, 8), "Catering, Riley Park Dental team lunch", 237.00m),
                (new DateTime(2027, 1, 15), "Catering, Kensington Yoga open house", 316.00m),
                (new DateTime(2027, 1, 22), "Catering, SAIT staff meeting", 395.00m),
                (new DateTime(2027, 1, 29), "Catering, Hillhurst Community Association", 191.00m)
            ],
            Refunds =
            [
                (new DateTime(2027, 1, 6), 48.20m, "Order made with the wrong milk"), (new DateTime(2027, 1, 13), 61.40m, "Delivery order arrived late"),
                (new DateTime(2027, 1, 20), 34.20m, "Smoothie remade for an allergy"), (new DateTime(2027, 1, 27), 42.60m, "Order not picked up")
            ],
            Produce = 8642.15m, Dairy = 2914.60m, Supplements = 1208.35m, Cups = 1687.90m, Wages = 13920.40m, PayrollCosts = 1176.25m,
            Utilities = 642.30m, DeliveryCommissions = 853.20m, CardFees = 842.55m, Marketing = 400.00m, Repairs = 318.40m, Cleaning = 214.85m
        }, seed: 1);
        book.Revenue(new DateTime(2027, 1, 12), clinics, 316.00m, Gst, "Clinic order, staff lunch", "Clinic catering order", familyClinic, PaymentMethod.BankTransfer);
        book.Revenue(new DateTime(2027, 1, 26), clinics, 395.00m, Gst, "Clinic order, open house", "Clinic catering order", physio, PaymentMethod.BankTransfer);

        // The first two days of February, so the month in progress shows its sales so far.
        foreach (var (day, sales) in new[]
                 {
                     (new DateTime(2027, 2, 1), new[] { 931.40m, 236.75m, 71.25m, 33.60m, 139.60m }),
                     (new DateTime(2027, 2, 2), new[] { 908.25m, 229.50m, 69.75m, 36.00m, 143.95m })
                 })
        {
            string[] accounts = ["4010", "4020", "4030", "4040", "4060"];
            for (var i = 0; i < accounts.Length; i++)
                book.Revenue(day, book.Account(accounts[i]), sales[i], Gst, accounts[i] == "4060" ? "Delivery app orders" : "Point of sale, " + day.ToString("MMM d"));
        }
        book.Expense(new DateTime(2027, 2, 1), book.Account("6110"), 6250.00m, Gst, "Rent, February", suppliers.Landlord);
        book.Expense(new DateTime(2027, 2, 1), book.Account("6120"), 1180.00m, Gst, "Common area and property tax, February", suppliers.Landlord);

        var link = data.Settings.Company.Franchise!;
        data.InvalidateLookupCaches();
        var december = MonthlyReportBuilder.Build(data, link, December);
        var payment = book.Expense(december.PaymentDate,
            december.Fees.Select(f => (book.Account(f.Account), f.Amount)).ToList(), Gst, "Kestrel franchise fees, December", headOffice);
        link.Sent.Add(new SentReport
        {
            Month = December, SentAt = DecemberSent, Delivery = ReportDelivery.ThroughArgo, Total = december.Total, GrossSales = december.GrossSales,
            ExpenseId = payment.Id
        });
        data.InvalidateLookupCaches();
    }

    /// <summary>A month's report as it reached head office, built from the location's own books.</summary>
    public static MonthlyReport ReportAsSent(DateTime month)
    {
        var data = Sample.Kensington.Build();
        var report = MonthlyReportBuilder.Build(data, data.Settings.Company.Franchise!, month);
        report.SentBy = "Nadia Kowalczyk";
        report.SentAt = month == January ? JanuarySent : DecemberSent;
        report.Note = month == January ? JanuaryNote : null;
        return report;
    }

    private sealed class Figures
    {
        public decimal Smoothies, Bowls, AddOns, Packaged, Delivery, Tips;
        public int[] GiftCards = [];
        public (DateTime Day, string What, decimal Amount)[] Catering = [];
        public (DateTime Day, decimal BeforeTax, string Reason)[] Refunds = [];
        public decimal Produce, Dairy, Supplements, Cups, Wages, PayrollCosts, Utilities, DeliveryCommissions, CardFees, Marketing, Repairs, Cleaning;
    }

    private sealed class Suppliers(SampleBook book)
    {
        public readonly Supplier Landlord = book.Supplier("Hillhurst Kensington Properties Ltd.", "Calgary", "AB");
        public readonly Supplier Produce = book.Supplier("Bow Valley Fresh Produce", "Calgary", "AB");
        public readonly Supplier Dairy = book.Supplier("Foothills Dairy and Plant Milks", "Calgary", "AB");
        public readonly Supplier Supplements = book.Supplier("Prairie Nutrition Supply", "Edmonton", "AB");
        public readonly Supplier Packaging = book.Supplier("WestPak Foodservice Packaging", "Calgary", "AB");
        public readonly Supplier Power = book.Supplier("ENMAX", "Calgary", "AB");
        public readonly Supplier Gas = book.Supplier("ATCO Energy", "Calgary", "AB");
        public readonly Supplier DeliveryApp = book.Supplier("SkipTheDishes", "Winnipeg", "MB");
        public readonly Supplier Cards = book.Supplier("Moneris", "Toronto", "ON");
        public readonly Supplier Bank = book.Supplier("ATB Financial", "Calgary", "AB");
        public readonly Supplier Insurer = book.Supplier("Intact Insurance", "Calgary", "AB");
        public readonly Supplier Cleaning = book.Supplier("Chinook Janitorial Supply", "Calgary", "AB");
        public readonly Supplier Repairs = book.Supplier("Calgary Blender Service", "Calgary", "AB");
        public readonly Supplier Marketing = book.Supplier("Kensington Business Improvement Area", "Calgary", "AB");
    }

    /// <summary>A month of the location's records: daily till totals, weekly delivery app payouts, catering orders, and the month's bills.</summary>
    private static void Month(SampleBook book, Suppliers to, DateTime month, Figures f, int seed)
    {
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var dates = Enumerable.Range(0, days).Select(d => month.AddDays(d)).ToList();
        var tills = new Dictionary<string, List<Revenue>>();
        foreach (var (account, total, offset) in new[] { ("4010", f.Smoothies, 0), ("4020", f.Bowls, 1), ("4030", f.AddOns, 2), ("4040", f.Packaged, 3) })
        {
            var parts = SampleBook.Split(total, days, seed * 10 + offset);
            tills[account] = dates.Select((day, i) => book.Revenue(day, book.Account(account), parts[i], Gst, "Point of sale, " + day.ToString("MMM d"))).ToList();
        }

        var weeks = dates.Where(d => d.DayOfWeek == DayOfWeek.Sunday).ToList();
        var delivery = SampleBook.Split(f.Delivery, weeks.Count, seed * 10 + 4);
        var tips = SampleBook.Split(f.Tips, weeks.Count, seed * 10 + 5);
        var commissions = SampleBook.Split(f.DeliveryCommissions, weeks.Count, seed * 10 + 6);
        for (var i = 0; i < weeks.Count; i++)
        {
            var week = "week ending " + weeks[i].ToString("MMM d");
            book.Revenue(weeks[i], book.Account("4060"), delivery[i], Gst, "Delivery app orders, " + week, method: PaymentMethod.BankTransfer);
            book.Revenue(weeks[i], book.Account("4080"), tips[i], 0m, "Tips collected, " + week, "Card tips");
            book.Expense(weeks[i], book.Account("6210"), commissions[i], Gst, "Delivery app commission, " + week, to.DeliveryApp);
        }

        for (var i = 0; i < f.GiftCards.Length; i++)
            book.Revenue(month.AddDays(1 + i * (days - 3) / f.GiftCards.Length), book.Account("4090"), f.GiftCards[i], 0m, "Gift card sold");
        foreach (var (day, what, amount) in f.Catering)
            book.Revenue(day, book.Account("4050"), amount, Gst, what, method: PaymentMethod.CreditCard);
        foreach (var (day, beforeTax, reason) in f.Refunds)
            book.Refund(day, tills["4010"][day.Day - 1], beforeTax, Gst, reason);

        var produce = SampleBook.Split(f.Produce, 9, seed * 10 + 7);
        for (var i = 0; i < produce.Count; i++)
            book.Expense(month.AddDays((int)Math.Round(1 + i * 3.4)), book.Account("5010"), produce[i], 0m, "Fruit and produce delivery", to.Produce);
        var dairy = SampleBook.Split(f.Dairy, 5, seed * 10 + 8);
        for (var i = 0; i < dairy.Count; i++)
            book.Expense(month.AddDays(2 + i * 6), book.Account("5020"), dairy[i], 0m, "Dairy and plant milk delivery", to.Dairy);
        var supplements = SampleBook.Split(f.Supplements, 2, seed * 10 + 9);
        book.Expense(month.AddDays(3), book.Account("5030"), supplements[0], Gst, "Protein and collagen powders", to.Supplements);
        book.Expense(month.AddDays(17), book.Account("5030"), supplements[1], Gst, "Protein and collagen powders", to.Supplements);
        var cups = SampleBook.Split(f.Cups, 2, seed * 10 + 10);
        book.Expense(month.AddDays(4), book.Account("5040"), cups[0], Gst, "Cups, lids and straws", to.Packaging);
        book.Expense(month.AddDays(18), book.Account("5040"), cups[1], Gst, "Cups, lids and straws", to.Packaging);

        var wages = SampleBook.Split(f.Wages, 2, seed * 10 + 11);
        var payroll = SampleBook.Split(f.PayrollCosts, 2, seed * 10 + 12);
        var middle = month.AddDays(14);
        var end = month.AddDays(days - 1);
        book.Expense(middle, book.Account("6010"), wages[0], 0m, "Wages, first half of " + month.ToString("MMMM"));
        book.Expense(end, book.Account("6010"), wages[1], 0m, "Wages, second half of " + month.ToString("MMMM"));
        book.Expense(middle, book.Account("6020"), payroll[0], 0m, "CPP, EI and WCB, first half of " + month.ToString("MMMM"));
        book.Expense(end, book.Account("6020"), payroll[1], 0m, "CPP, EI and WCB, second half of " + month.ToString("MMMM"));

        book.Expense(month, book.Account("6110"), 6250.00m, Gst, "Rent, " + month.ToString("MMMM"), to.Landlord);
        book.Expense(month, book.Account("6120"), 1180.00m, Gst, "Common area and property tax, " + month.ToString("MMMM"), to.Landlord);
        var power = Math.Round(f.Utilities * 0.62m, 2);
        book.Expense(month.AddDays(11), book.Account("6130"), power, Gst, "Electricity", to.Power);
        book.Expense(month.AddDays(13), book.Account("6130"), f.Utilities - power, Gst, "Natural gas", to.Gas);
        book.Expense(end, book.Account("6220"), f.CardFees, 0m, "Card processing, " + month.ToString("MMMM"), to.Cards);
        if (f.Marketing > 0)
            book.Expense(month.AddDays(6), book.Account("6310"), f.Marketing, Gst, "Kensington winter passport listing", to.Marketing);
        if (f.Repairs > 0)
            book.Expense(month.AddDays(20), book.Account("6510"), f.Repairs, Gst, "Blender motor repair", to.Repairs);
        book.Expense(month.AddDays(1), book.Account("6520"), 265.00m, 0m, "Business insurance, " + month.ToString("MMMM"), to.Insurer);
        var cleaning = Math.Round(f.Cleaning * 0.55m, 2);
        book.Expense(month.AddDays(5), book.Account("6530"), cleaning, Gst, "Cleaning supplies", to.Cleaning);
        book.Expense(month.AddDays(19), book.Account("6530"), f.Cleaning - cleaning, Gst, "Cleaning supplies", to.Cleaning);
        book.Expense(end, book.Account("6540"), 120.00m, 0m, "Bookkeeping and bank fees", to.Bank);
    }
}
