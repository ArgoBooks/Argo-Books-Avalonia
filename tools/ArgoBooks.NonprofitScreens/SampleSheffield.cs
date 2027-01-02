using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Hollins Lane Community Garden, a registered charity in Sheffield, for the Gift Aid page and the Statement of Financial Activities.</summary>
internal static class SampleSheffield
{
    public const string Name = "Hollins Lane Community Garden";
    public const string Signatory = "Helen Brammall";

    public static readonly Sample Organization = new(Name, Fill, Signatory);

    private static readonly string[] FirstNames =
    [
        "Margaret", "David", "Susan", "Peter", "Aisha", "Gareth", "Joanne", "Simon", "Rachel", "Ian", "Claire", "Mark", "Fiona", "Stephen",
        "Nadia", "Owen", "Bethany", "Graham", "Laura", "Imran", "Kathryn", "Neil", "Sophie", "Tom", "Harriet", "Callum", "Ruth", "Adam"
    ];

    private static readonly string[] LastNames =
    [
        "Thornley", "Holt", "Whitworth", "Lomas", "Rahman", "Beever", "Staniforth", "Hague", "Crookes", "Marsden", "Wragg", "Fox", "Ibbotson",
        "Sheldon", "Hussain", "Barraclough", "Gregory", "Senior", "Dungworth", "Khan", "Hinchliffe", "Pearson", "Walton", "Revill", "Ashworth"
    ];

    private static readonly string[] Streets =
    [
        "Vicarage Road", "Walkley Bank Road", "Bole Hill Road", "Rivelin Valley Road", "Loxley Road", "Stannington Road", "Fir Street",
        "Howard Road", "Tay Street", "Heavygate Road", "Cundy Street", "Burnaby Crescent", "Carr Road", "Hollins Lane"
    ];

    /// <summary>A donor whose declaration was given on the phone and whose confirmation still has to go out.</summary>
    public static Customer OralDonor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.Charity;
        company.Country = "United Kingdom";
        company.ProvinceState = string.Empty;
        company.City = "Sheffield";
        company.Address = "Hollins Lane";
        company.PostalCode = "S6 5GH";
        company.Email = "hello@hollinslanegarden.org.uk";
        company.Phone = "0114 496 0321";
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "GBP";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        var book = new SampleBook(data, "GBP");
        var people = new SamplePeople(6512, FirstNames, LastNames);
        foreach (var named in new[] { "David Holt", "Aisha Rahman", "Peter Lomas", "Susan Whitworth", Signatory })
            people.Reserve(named);
        var books = book.Books;

        var yearStart = new DateTime(2026, 1, 1);
        Fund NewFund(string name, FundKind kind, decimal opening, string purpose)
        {
            var fund = new Fund
            {
                Id = "FND-" + (books.Funds.Count + 1).ToString("000"), Name = name, Kind = kind, OpeningBalance = opening, OpeningDate = yearStart,
                Purpose = purpose
            };
            books.Funds.Add(fund);
            return fund;
        }
        NewFund("General fund", FundKind.Unrestricted, 8_420m, "Running the garden, the volunteer days and the open day.");
        var orchard = NewFund("Orchard planting", FundKind.Restricted, 0m, "Forty fruit trees and a hedge along the lane, funded by the community foundation.");
        var tools = NewFund("Tool library", FundKind.Restricted, 1_200m, "Tools neighbours can borrow. The restriction ends once the shed is stocked.");

        var donations = book.Category(CategoryType.Revenue, "Donations", "💝");
        var grants = book.Category(CategoryType.Revenue, "Grants", "📜");
        var plots = book.Category(CategoryType.Revenue, "Plot rents", "🌱");
        var plantSale = book.Category(CategoryType.Revenue, "Plant sale", "🪴");

        var supplies = book.Category(CategoryType.Expense, "Seeds, plants and compost", "🌻");
        var trees = book.Category(CategoryType.Expense, "Fruit trees and hedging", "🌳");
        var equipment = book.Category(CategoryType.Expense, "Tools and equipment", "🛠️");
        var rent = book.Category(CategoryType.Expense, "Rent and water", "💧");
        var volunteers = book.Category(CategoryType.Expense, "Volunteer expenses", "🤝");
        var governance = book.Category(CategoryType.Expense, "Insurance and independent examination", "🖇️");
        var openDay = book.Category(CategoryType.Expense, "Open day costs", "🎪");

        Customer Person(string? name = null, bool postcode = true)
        {
            name ??= people.Name();
            var street = $"{1 + people.Next(140)} {people.Pick(Streets)}";
            var zip = postcode ? $"S6 {1 + people.Next(5)}{(char)('A' + people.Next(20))}{(char)('A' + people.Next(20))}" : string.Empty;
            var email = people.Email(name, people.Pick(new[] { "sheffieldmail.co.uk", "hillsborough.org.uk", "walkleynet.co.uk" }));
            return book.Customer(name, street, "Sheffield", string.Empty, zip, "United Kingdom", email);
        }

        void Declare(Customer donor, DateTime madeOn, bool oral = false, DateTime? confirmed = null, DateTime? cancelled = null) =>
            books.GiftAidDeclarations.Add(new GiftAidDeclaration
            {
                DonorId = donor.Id, MadeOn = madeOn, IsOral = oral, ConfirmationSentOn = confirmed, CancelledOn = cancelled
            });

        void Monthly(Customer donor, decimal amount, int fromMonth)
        {
            for (var at = new DateTime(2026, fromMonth, 1); at <= new DateTime(2027, 1, 1); at = at.AddMonths(1))
                book.Revenue(at, donations, amount, "Monthly gift", donor, gift: new DonationGift());
        }

        // Regular givers with written declarations, most of them from the garden's sign-up form.
        decimal[] monthly = [5, 5, 10, 10, 10, 15, 20, 25];
        for (var i = 0; i < 14; i++)
        {
            var donor = Person();
            Declare(donor, new DateTime(2024, 3, 1).AddDays(people.Next(700)));
            Monthly(donor, people.Pick(monthly), 1 + people.Next(4));
        }
        decimal[] oneOff = [25, 30, 50, 50, 75, 100, 150, 250];
        for (var i = 0; i < 9; i++)
        {
            var donor = Person();
            Declare(donor, new DateTime(2025, 6, 1).AddDays(people.Next(500)));
            for (var gift = people.Next(3); gift >= 0; gift--)
                book.Revenue(new DateTime(2026, 2, 1).AddDays(people.Next(340)), donations, people.Pick(oneOff), "Donation", donor, gift: new DonationGift());
        }

        // An oral declaration confirmed in writing the same day, and one taken on the phone this week whose letter hasn't gone.
        var aisha = Person("Aisha Rahman");
        Declare(aisha, new DateTime(2026, 11, 3), oral: true, confirmed: new DateTime(2026, 11, 3));
        book.Revenue(new DateTime(2026, 11, 3), donations, 200m, "Donation by card at the open day", aisha, gift: new DonationGift());
        OralDonor = Person("David Holt");
        Declare(OralDonor, new DateTime(2027, 1, 12), oral: true);
        book.Revenue(new DateTime(2027, 1, 12), donations, 120m, "Donation by phone", OralDonor, gift: new DonationGift());
        book.Revenue(new DateTime(2026, 12, 14), donations, 60m, "Donation", OralDonor, gift: new DonationGift());

        // A declaration with no postcode on file, and one the donor cancelled in the summer.
        var peter = Person("Peter Lomas", postcode: false);
        Declare(peter, new DateTime(2025, 9, 20));
        Monthly(peter, 10m, 6);
        var susan = Person("Susan Whitworth");
        Declare(susan, new DateTime(2024, 5, 2), cancelled: new DateTime(2026, 8, 1));
        Monthly(susan, 15m, 1);

        // Donors who haven't made a declaration yet.
        for (var i = 0; i < 4; i++)
            book.Revenue(new DateTime(2026, 5, 1).AddDays(people.Next(250)), donations, people.Pick(oneOff), "Donation", Person(), gift: new DonationGift());

        var foundation = book.Customer("South Yorkshire Community Foundation", "Unit 3, Eyre Street", "Sheffield", string.Empty, "S1 4QZ", "United Kingdom");
        var grant = new Grant
        {
            Id = "GRT-001", Name = "Orchard planting", FunderId = foundation.Id, FunderReference = "SYCF-2026-0418", FundId = orchard.Id, Amount = 6_000m,
            StartDate = new DateTime(2026, 3, 1), EndDate = new DateTime(2027, 2, 28), Stage = GrantStage.Awarded,
            Purpose = "Forty fruit trees and a native hedge along Hollins Lane.",
            Budget = [new GrantBudgetLine { CategoryId = trees.Id, Amount = 6_000m }],
            Installments = [new GrantInstallment { DueDate = new DateTime(2026, 3, 10), Amount = 6_000m }],
            Reports = [new GrantReport { Kind = GrantReportKind.Final, PeriodStart = new DateTime(2026, 3, 1), PeriodEnd = new DateTime(2027, 2, 28), DueDate = new DateTime(2027, 3, 31) }]
        };
        books.Grants.Add(grant);
        var payment = book.Revenue(new DateTime(2026, 3, 10), grants, 6_000m, "Orchard planting grant", foundation, orchard, grant);
        grant.Installments[0].RevenueId = payment.Id;

        foreach (var (amount, month) in new[] { (1_140m, 4), (1_140m, 10) })
            book.Revenue(new DateTime(2026, month, 1), plots, amount, "Plot rents, half year (batch)", method: PaymentMethod.BankTransfer);
        book.Revenue(new DateTime(2026, 5, 16), plantSale, 1_286.50m, "Spring plant sale takings", method: PaymentMethod.Cash);

        var nursery = book.Supplier("Rivelin Valley Nurseries", "Sheffield", string.Empty, "United Kingdom");
        var council = book.Supplier("Sheffield City Council allotments", "Sheffield", string.Empty, "United Kingdom");
        var insurer = book.Supplier("Peak Community Insurance", "Chesterfield", string.Empty, "United Kingdom");
        book.Expenses(2_310m, 8, new DateTime(2026, 2, 12), new DateTime(2026, 10, 20), supplies, _ => "Seeds, plants and compost", nursery, seed: 61);
        book.Expenses(4_865m, 3, new DateTime(2026, 11, 5), new DateTime(2026, 12, 10), trees, _ => "Fruit trees and hedging whips", nursery, orchard, grant, seed: 62);
        book.Expenses(940m, 2, new DateTime(2026, 4, 2), new DateTime(2026, 7, 8), equipment, _ => "Tools for the tool library", fund: tools, seed: 63);
        book.Expenses(1_620m, 4, new DateTime(2026, 1, 15), new DateTime(2026, 10, 15), rent, _ => "Site rent and water, quarter", council, seed: 64);
        book.Expenses(780m, 6, new DateTime(2026, 3, 7), new DateTime(2026, 12, 5), volunteers, _ => "Volunteer day lunches and travel", seed: 65);
        book.Expenses(1_010m, 2, new DateTime(2026, 2, 1), new DateTime(2026, 11, 30), governance, _ => "Insurance and the independent examination", insurer, seed: 66);
        book.Expenses(460m, 2, new DateTime(2026, 5, 10), new DateTime(2026, 11, 2), openDay, _ => "Open day and plant sale costs", seed: 67);

        // The tool library was stocked by the summer, so what was left of its restriction went to the general fund.
        books.Transfers.Add(new FundTransfer
        {
            Date = new DateTime(2026, 9, 30), FromFundId = tools.Id, ToFundId = books.Funds[0].Id, Amount = 260m, Reason = "Tool library stocked; restriction met"
        });

        company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "1184307",
            NameOnFile = Name,
            AddressOnFile = "Hollins Lane\nSheffield S6 5GH",
            SignatoryName = Signatory,
            SignatoryTitle = "Treasurer",
            SignatureFileName = Sample.SignatureFile,
            ReceiptPrefix = "HL-",
            NextReceiptNumber = 1,
            Functions =
            [
                new ExpenseFunctionSplit { CategoryId = supplies.Id },
                new ExpenseFunctionSplit { CategoryId = trees.Id },
                new ExpenseFunctionSplit { CategoryId = equipment.Id },
                new ExpenseFunctionSplit { CategoryId = rent.Id, ProgramPercent = 85, ManagementPercent = 15 },
                new ExpenseFunctionSplit { CategoryId = volunteers.Id },
                new ExpenseFunctionSplit { CategoryId = governance.Id, ProgramPercent = 0, ManagementPercent = 100 },
                new ExpenseFunctionSplit { CategoryId = openDay.Id, ProgramPercent = 0, FundraisingPercent = 100 }
            ]
        };
        book.Renumber();

        // The claim made in October for every covered gift up to the end of September.
        GiftAid.Record(books, GiftAid.Unclaimed(data, new DateTime(2026, 9, 30)), new DateTime(2026, 10, 5));
    }
}
