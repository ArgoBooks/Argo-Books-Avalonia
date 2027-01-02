using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Saltbush Community Pantry Incorporated, a DGR-endorsed charity in Newcastle NSW with a 1 July to 30 June year, whose 2025-26 figures are the research's.</summary>
internal static class SampleNewcastle
{
    public const string Name = "Saltbush Community Pantry Incorporated";
    public const string Signatory = "Helen Marchetti";

    public static readonly Sample Organization = new(Name, Fill, Signatory);

    public static readonly DateTime GalaDay = new(2026, 6, 20);

    private static readonly string[] FirstNames =
    [
        "Lachlan", "Chloe", "Brendan", "Kylie", "Darren", "Leanne", "Mitchell", "Tegan", "Craig", "Rebecca", "Nathan", "Jodie", "Anh", "Mei",
        "Sanjay", "Aisha", "Tom", "Gemma", "Rhys", "Bronwyn", "Wayne", "Natalie", "Hamish", "Siobhan", "Dylan", "Kirsty", "Marco", "Elena"
    ];

    private static readonly string[] LastNames =
    [
        "Mitchell", "Kowalski", "Tran", "Papadopoulos", "Walsh", "Nguyen", "Fletcher", "Rossi", "Campbell", "Singh", "Hughes", "Kennedy",
        "Dawson", "Brennan", "Li", "McGrath", "Vella", "Morrison", "Chapman", "Haddad", "Gallagher", "Burke", "Ellis", "Turnbull"
    ];

    private static readonly (string Suburb, string Postcode)[] Suburbs =
    [
        ("Islington", "2296"), ("Hamilton", "2303"), ("Mayfield", "2304"), ("Merewether", "2291"), ("Adamstown", "2289"), ("Lambton", "2299"),
        ("Wallsend", "2287"), ("Cooks Hill", "2300"), ("Kotara", "2289"), ("Charlestown", "2290")
    ];

    private static readonly string[] Streets =
    [
        "Maitland Road", "Beaumont Street", "Tudor Street", "Glebe Road", "Brunker Road", "Elder Street", "Darby Street", "Lindsay Street",
        "Union Street", "Kemp Street", "Bridges Road", "Croudace Street"
    ];

    /// <summary>A year of monthly gifts on a yearly receipt that came back in the post and was replaced.</summary>
    public static Customer YearlyDonor { get; private set; } = null!;

    /// <summary>Two gala tickets: a deductible contribution, less the dinner's market value.</summary>
    public static Customer GalaDonor { get; private set; } = null!;

    public static Revenue GalaTickets { get; private set; } = null!;

    /// <summary>One early ticket whose dinner is worth more than 20% of its price, so nothing is deductible.</summary>
    public static Customer EarlyTicketDonor { get; private set; } = null!;

    /// <summary>A freezer given from a business's trading stock, receipted with no value.</summary>
    public static Customer FreezerDonor { get; private set; } = null!;

    /// <summary>A bank transfer from a donor with no address or email on file.</summary>
    public static Customer NoAddressDonor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.Charity;
        company.Country = "Australia";
        company.ProvinceState = "NSW";
        company.City = "Islington";
        company.Address = "88 Maitland Road";
        company.PostalCode = "2296";
        company.Email = "treasurer@saltbushpantry.org.au";
        company.Phone = "(02) 4961 0388";
        company.FinancialYearStartMonth = null;
        company.FinancialYearStartDay = null;
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "AUD";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        var book = new SampleBook(data, "AUD");
        var books = book.Books;
        var people = new SamplePeople(2296, FirstNames, LastNames);
        foreach (var named in new[] { "Margaret A. O'Connell", "James Nguyen", "Priya Sharma", "Robert Tan", Signatory })
            people.Reserve(named);

        var yearStart = new DateTime(2025, 7, 1);
        var general = new Fund
        {
            Id = "FND-001", Name = "General fund", Kind = FundKind.Unrestricted, OpeningBalance = 38_240.60m, OpeningDate = yearStart,
            Purpose = "Food hampers, the Tuesday and Friday pantry, and the van that collects rescued food."
        };
        var coolRoom = new Fund
        {
            Id = "FND-002", Name = "Cool room appeal", Kind = FundKind.Restricted, OpeningDate = yearStart, Goal = 22_500m,
            Purpose = "A walk-in cool room so the pantry can take chilled and frozen food."
        };
        books.Funds.Add(general);
        books.Funds.Add(coolRoom);

        var donations = book.Category(CategoryType.Revenue, "Donations", "💝");
        var appeal = book.Category(CategoryType.Revenue, "Cool room appeal donations", "❄️");
        var tins = book.Category(CategoryType.Revenue, "Tin collections", "🥫");
        var governmentGrant = book.Category(CategoryType.Revenue, "Community food grant", "🏛️");
        var galaTickets = book.Category(CategoryType.Revenue, "Gala dinner tickets", "🎟️");
        var auction = book.Category(CategoryType.Revenue, "Gala auction sales", "🔨");
        var interest = book.Category(CategoryType.Revenue, "Term deposit interest", "🏦");

        var wages = book.Category(CategoryType.Expense, "Wages and superannuation", "👥");
        var breakfastGrants = book.Category(CategoryType.Expense, "Grants to school breakfast clubs", "🥣");
        var food = book.Category(CategoryType.Expense, "Food purchases", "🛒");
        var rent = book.Category(CategoryType.Expense, "Rent and utilities", "🏠");
        var van = book.Category(CategoryType.Expense, "Van running costs", "🚐");
        var coolRoomBuild = book.Category(CategoryType.Expense, "Cool room fit-out", "🧊");
        var galaCosts = book.Category(CategoryType.Expense, "Gala dinner venue and catering", "🍽️");
        var insurance = book.Category(CategoryType.Expense, "Insurance and review", "🖇️");

        Customer Person(string? name = null)
        {
            name ??= people.Name();
            var (suburb, postcode) = people.Pick(Suburbs);
            var email = people.Email(name, people.Pick(new[] { "hunternet.com.au", "bigpond.example.au", "newcastlemail.com.au" }));
            return book.Customer(name, $"{1 + people.Next(160)} {people.Pick(Streets)}", suburb, "NSW", postcode, "Australia", email);
        }

        Revenue Give(DateTime day, Category category, decimal amount, string description, Customer? from, Fund? fund = null,
            PaymentMethod method = PaymentMethod.BankTransfer) =>
            book.Revenue(day, category, amount, description, from, fund, gift: new DonationGift(), method: method);

        // Margaret gives $50 on the 15th of every month, from July 2025 on.
        YearlyDonor = book.Customer("Margaret A. O'Connell", "14 Berner Street", "Merewether", "NSW", "2291", "Australia", "margaret.oconnell@example.com");
        var margaretYear = new List<Revenue>();
        for (var day = new DateTime(2025, 7, 15); day <= new DateTime(2026, 12, 15); day = day.AddMonths(1))
        {
            var gift = Give(day, donations, 50m, "Monthly gift", YearlyDonor, method: PaymentMethod.CreditCard);
            if (day < new DateTime(2026, 7, 1))
                margaretYear.Add(gift);
        }

        GalaDonor = book.Customer("James Nguyen", "3/41 Darby Street", "Cooks Hill", "NSW", "2300", "Australia", "james.nguyen@hunternet.com.au");
        GalaTickets = book.Revenue(new DateTime(2026, 5, 2), galaTickets, 500m, "Two Winter Harvest Gala tickets", GalaDonor, quantity: 2,
            method: PaymentMethod.CreditCard,
            gift: new DonationGift { AdvantageAmount = 90m, AdvantageDescription = "Winter Harvest Gala Dinner, 20 June 2026, two dinners at $45.00" });
        EarlyTicketDonor = book.Customer("Priya Sharma", "22 Lindsay Street", "Hamilton", "NSW", "2303", "Australia", "priya.sharma@newcastlemail.com.au");
        book.Revenue(new DateTime(2026, 4, 10), galaTickets, 160m, "Early Winter Harvest Gala ticket", EarlyTicketDonor, method: PaymentMethod.CreditCard,
            gift: new DonationGift { AdvantageAmount = 45m, AdvantageDescription = "Winter Harvest Gala Dinner, 20 June 2026, one dinner" });

        FreezerDonor = book.Customer("Hunter Appliance Centre Pty Ltd", "5 Griffiths Road", "Lambton", "NSW", "2299", "Australia", "accounts@hunterappliance.com.au",
            companyName: "Hunter Appliance Centre Pty Ltd");
        var freezer = book.Revenue(new DateTime(2026, 3, 14), donations, 0m, "Commercial freezer", FreezerDonor, method: PaymentMethod.Other,
            gift: new DonationGift
            {
                IsNonCash = true, PropertyDescription = "one new 700 litre upright commercial freezer, given from the donor's trading stock"
            });

        NoAddressDonor = book.Customer("Robert Tan", string.Empty, string.Empty, string.Empty, string.Empty, "Australia");
        var robert = Give(new DateTime(2026, 6, 28), donations, 1_000m, "Donation by bank transfer", NoAddressDonor);

        // The tin at Kotara shopping centre: donors can claim up to $10 each without a receipt, so it has no donor.
        book.Revenue(new DateTime(2025, 12, 6), tins, 412.65m, "Tin collection, Kotara shopping centre", method: PaymentMethod.Cash, gift: new DonationGift());

        // Everyday donors give through 2025-26 and on into 2026-27; a bequest, which is not a deductible gift, makes up the $74,350 of general donations.
        decimal[] amounts = [25, 50, 50, 100, 100, 150, 200, 250, 500];
        var everyday = new List<Customer>();
        for (var i = 0; i < 44; i++)
            everyday.Add(Person());
        foreach (var donor in everyday)
            for (var gift = 2 + people.Next(4); gift > 0; gift--)
                Give(yearStart.AddDays(people.Next(365)), donations, people.Pick(amounts), "Donation", donor);
        decimal[] major = [1_000, 1_500, 2_000, 2_500, 5_000];
        for (var i = 0; i < 6; i++)
            Give(new DateTime(2025, 11, 1).AddDays(people.Next(60)), donations, major[i % major.Length], "Christmas appeal gift", Person());
        var bequests = book.Category(CategoryType.Revenue, "Bequests", "🕊️");
        var generalGifts = data.Revenues.Where(r => r.Gift is { AdvantageAmount: 0, IsNonCash: false } && r.FundId == null
                                                  && r.Date >= yearStart && r.Date < new DateTime(2026, 7, 1)).Sum(r => r.Total);
        book.Revenue(new DateTime(2026, 5, 18), bequests, 74_350m - generalGifts, "Bequest, estate of the late Dorothy E. Fenwick",
            book.Customer("Estate of the late Dorothy E. Fenwick", "c/- Hunter Legal, 12 Bolton Street", "Newcastle", "NSW", "2300", "Australia"));
        foreach (var donor in everyday.Take(30))
            Give(new DateTime(2026, 7, 1).AddDays(people.Next(170)), donations, people.Pick(amounts), "Donation", donor);

        var appealParts = SampleBook.Split(22_500m, 30, 72);
        for (var i = 0; i < appealParts.Count; i++)
            Give(new DateTime(2025, 9, 1).AddDays(i * 6), appeal, Math.Round(appealParts[i], 2), "Cool room appeal gift", everyday[(i * 7) % everyday.Count], coolRoom);

        var nsw = book.Customer("NSW Department of Communities and Justice", "6 Parramatta Square, 10 Darcy Street", "Parramatta", "NSW", "2150", "Australia");
        nsw.Tags.Add(AustralianAis.GovernmentTag);
        book.Revenue(new DateTime(2025, 8, 4), governmentGrant, 21_000m, "Community food grant, first payment", nsw);
        book.Revenue(new DateTime(2026, 2, 2), governmentGrant, 21_000m, "Community food grant, second payment", nsw);

        // 62 gala tickets at $250 and 5 early tickets at $160 came to $16,300; James's and Priya's are on their own, the rest came in as batches.
        book.Revenue(GalaDay, galaTickets, 15_000m, "Winter Harvest Gala tickets (online, batch)", quantity: 60, method: PaymentMethod.CreditCard);
        book.Revenue(new DateTime(2026, 4, 12), galaTickets, 640m, "Early gala tickets (batch)", quantity: 4, method: PaymentMethod.CreditCard);
        book.Revenue(GalaDay, auction, 2_100m, "Gala silent auction sales", method: PaymentMethod.CreditCard);
        foreach (var (month, amount) in new[] { (9, 301.20m), (12, 306.40m), (3, 310.10m), (6, 317.70m) })
            book.Revenue(new DateTime(month >= 7 ? 2025 : 2026, month, 28), interest, amount, "Term deposit interest");

        var landlord = book.Supplier("Islington Property Trust", "Islington", "NSW", "Australia");
        var wholesaler = book.Supplier("Hunter Fresh Wholesale", "Sandgate", "NSW", "Australia");
        var hall = book.Supplier("Newcastle City Hall", "Newcastle", "NSW", "Australia");
        book.Expenses(61_200m, 26, new DateTime(2025, 7, 10), new DateTime(2026, 6, 25), wages, d => $"Pantry coordinator pay, fortnight to {d:dd/MM}", seed: 81);
        book.Expenses(4_000m, 2, new DateTime(2026, 2, 3), new DateTime(2026, 5, 4), breakfastGrants, _ => "Grant to a school breakfast club", seed: 82);
        book.Expenses(38_000m, 24, new DateTime(2025, 7, 7), new DateTime(2026, 6, 22), food, _ => "Staples for the pantry", wholesaler, seed: 83);
        book.Expenses(14_400m, 12, new DateTime(2025, 7, 1), new DateTime(2026, 6, 1), rent, d => $"Rent and power, {d:MMMM yyyy}", landlord, seed: 84);
        book.Expenses(5_215.40m, 10, new DateTime(2025, 7, 20), new DateTime(2026, 6, 18), van, _ => "Fuel, tolls and servicing", seed: 85);
        book.Expenses(15_400m, 3, new DateTime(2026, 2, 16), new DateTime(2026, 4, 20), coolRoomBuild, _ => "Cool room panels and refrigeration", fund: coolRoom, seed: 86);
        book.Expenses(4_800m, 1, GalaDay, GalaDay, galaCosts, _ => "Gala dinner venue hire and catering", hall, seed: 87);
        book.Expenses(1_800m, 2, new DateTime(2025, 9, 30), new DateTime(2026, 3, 31), insurance, _ => "Insurance and the independent review", seed: 88);
        book.Expenses(7_200m, 6, new DateTime(2026, 7, 1), new DateTime(2026, 12, 1), rent, d => $"Rent and power, {d:MMMM yyyy}", landlord, seed: 89);
        book.Expenses(19_600m, 12, new DateTime(2026, 7, 7), new DateTime(2026, 12, 22), food, _ => "Staples for the pantry", wholesaler, seed: 90);

        company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "53 736 184 925",
            NameOnFile = "Saltbush Community Pantry",
            AddressOnFile = "88 Maitland Road\nIslington NSW 2296",
            SignatoryName = Signatory,
            SignatoryTitle = "Treasurer",
            SignatureFileName = Sample.SignatureFile,
            ReceiptPrefix = "2026-",
            NextReceiptNumber = 413
        };
        company.Nonprofit.SetField(AustraliaNonprofitRules.DgrFromKey, "1/03/2019");
        book.Renumber();

        DonationReceipt Issued(string number, Customer donor, DonationReceiptKind kind, DateTime issuedOn, IReadOnlyList<Revenue> gifts, decimal eligible,
            ReceiptDelivery delivery = ReceiptDelivery.Email, bool sent = true)
        {
            var receipt = new DonationReceipt
            {
                Number = number, DonorId = donor.Id, Kind = kind, GiftYear = 2026, GiftDate = gifts[0].Date, IssuedOn = issuedOn, SentOn = sent ? issuedOn : null,
                GiftAmount = gifts.Sum(g => g.Total), AdvantageAmount = gifts.Sum(g => g.Gift!.AdvantageAmount),
                AdvantageDescription = gifts[0].Gift!.AdvantageDescription, EligibleAmount = eligible, PropertyDescription = gifts[0].Gift!.PropertyDescription,
                RevenueIds = [.. gifts.Select(g => g.Id)], Delivery = delivery
            };
            books.Receipts.Add(receipt);
            return receipt;
        }

        Issued("2026-0298", FreezerDonor, DonationReceiptKind.NonCash, new DateTime(2026, 3, 16), [freezer], 0m);
        Issued("2026-0355", GalaDonor, DonationReceiptKind.Single, new DateTime(2026, 5, 2), [GalaTickets], 410m);
        Issued("2026-0401", NoAddressDonor, DonationReceiptKind.Single, new DateTime(2026, 6, 29), [robert], 1_000m, ReceiptDelivery.Mail, sent: false);
        var returned = Issued("2026-0412", YearlyDonor, DonationReceiptKind.Annual, new DateTime(2026, 7, 3), margaretYear, 600m, ReceiptDelivery.Mail);
        returned.CancelledOn = new DateTime(2027, 1, 12);

        var replacement = Issued("2026-0519", YearlyDonor, DonationReceiptKind.Annual, new DateTime(2027, 1, 12), margaretYear, 600m);
        replacement.ReplacesNumber = returned.Number;

        // The everyday donors' 2025-26 receipts went out in July, after the income year closed.
        var setup = company.Nonprofit;
        foreach (var page in new[] { 2026, 2025 })
        foreach (var row in DonationReceipts.For(data, page).Where(r => r.State == ReceiptState.Ready && r.Gifts.All(g => g.Date < new DateTime(2026, 7, 1))))
        {
            var receipt = NonprofitDocuments.Draft(row, NonprofitDocuments.NumberFor(setup, setup.NextReceiptNumber++), new DateTime(2026, 7, 3));
            receipt.SentOn = receipt.IssuedOn;
            books.Receipts.Add(receipt);
        }
        setup.NextReceiptNumber = 520;
    }
}
