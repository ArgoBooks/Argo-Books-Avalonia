using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.NonprofitScreens;

/// <summary>
/// Cedar Valley Youth Sports League in Cedar Rapids, a 501(c)(3) whose 2026 statement of activities shows a change in net assets
/// of $3,152 without donor restrictions and $8,026 with them, with $225,310 of expenses split into program, management and fundraising.
/// </summary>
internal static class SampleLeague
{
    public const string Name = "Cedar Valley Youth Sports League";
    public const string Signatory = "Marcus Heidt";

    public static readonly DateTime BanquetDay = new(2026, 3, 14);

    private static readonly string[] LastNames =
    [
        "Novak", "Vasquez", "Hruska", "Kacena", "Schultz", "Miller", "Jensen", "Kramer", "Hoffman", "Walker", "Nguyen", "Patel", "Johnson",
        "Peterson", "Svoboda", "Dvorak", "Hansen", "Becker", "Wagner", "Garcia", "Thompson", "Lee", "Kim", "Reyes", "Sorensen", "Olson",
        "Fischer", "Meyer", "Clark", "Harris", "Moore", "Taylor", "Anderson", "Murphy", "Kowalski", "Price", "Reed", "Brandt", "Vogel",
        "Stastny", "Pavlik", "Ramirez", "Okafor", "Lindstrom", "Brooks", "Carter", "Sandoval", "Weber"
    ];

    private static readonly string[] Streets =
    [
        "1st Avenue SE", "Edgewood Road NE", "Bowling Street SW", "Mount Vernon Road SE", "Oakland Road NE", "Johnson Avenue NW",
        "Ellis Boulevard NW", "Kirkwood Boulevard SW", "C Street SW", "Wilson Avenue SW", "42nd Street NE", "Blairs Ferry Road NE",
        "Center Point Road NE", "Dean Road SE", "Grande Avenue SE", "Memorial Drive SE", "Regent Street NE", "Sinclair Drive NE"
    ];

    public static Customer AnnualDonor { get; private set; } = null!;

    public static Customer TableSponsor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.NonProfit;
        company.Country = "United States";
        company.ProvinceState = "IA";
        company.City = "Cedar Rapids";
        company.Address = "418 Kirkwood Court SW";
        company.PostalCode = "52404";
        company.Email = "treasurer@cedarvalleyyouth.org";
        company.Phone = "(319) 555-0172";
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "USD";
        data.Settings.Localization.DateFormat = "MMM D, YYYY";

        var book = new SampleBook(data, "USD");
        var people = new SamplePeople(501, lastNames: LastNames);
        foreach (var named in new[] { "Jennifer L. Vasquez", "Thomas R. Brennan", "Marcus Heidt" })
            people.Reserve(named);
        var books = book.Books;

        var fees = book.Category(CategoryType.Revenue, "Program service fees", "⚾");
        var contributions = book.Category(CategoryType.Revenue, "Contributions", "💝");
        var sponsorships = book.Category(CategoryType.Revenue, "Sponsorships", "🏆");
        var grantsIn = book.Category(CategoryType.Revenue, "Grants", "📜");
        var special = book.Category(CategoryType.Revenue, "Special event revenue", "🎟️");
        var investment = book.Category(CategoryType.Revenue, "Investment return", "📈");

        var referees = book.Category(CategoryType.Expense, "Referee and umpire fees", "🧑‍⚖️");
        var fields = book.Category(CategoryType.Expense, "Field rental and lights", "🏟️");
        var uniforms = book.Category(CategoryType.Expense, "Uniforms and equipment", "👕");
        var maintenance = book.Category(CategoryType.Expense, "Field maintenance and equipment", "🛠️");
        var coaching = book.Category(CategoryType.Expense, "Coaching clinics and background checks", "📋");
        var insurance = book.Category(CategoryType.Expense, "Insurance", "🛡️");
        var salaries = book.Category(CategoryType.Expense, "Salaries and wages", "👥");
        var office = book.Category(CategoryType.Expense, "Office, software and bank fees", "🖇️");
        var accounting = book.Category(CategoryType.Expense, "Accounting and legal", "⚖️");
        var fundraising = book.Category(CategoryType.Expense, "Fundraising costs", "📣");
        var banquet = book.Category(CategoryType.Expense, "Banquet costs", "🍽️");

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
        NewFund("General fund", FundKind.Unrestricted, 48_215m, "Seasons, fields, referees and the league office.");
        var assistance = NewFund("Player assistance", FundKind.Restricted, 11_300m, "Uniforms and equipment for players whose families can't afford them.");
        var fieldFund = NewFund("Field improvements", FundKind.Restricted, 0m, "Lighting and drainage at the Ellis Park fields.");
        var endowment = NewFund("Endowment", FundKind.Endowment, 50_000m, "Gifts kept for good. Its return stays restricted until the board releases it.");

        var foundation = book.Customer("Five Seasons Community Foundation", "324 3rd Street SE", "Cedar Rapids", "IA", "52401", "United States",
            "grants@fiveseasonsfoundation.org");
        var bank = book.Customer("Linn Valley Bank", "200 1st Avenue NE", "Cedar Rapids", "IA", "52401", "United States");
        var fieldGrant = new Grant
        {
            Id = "GRT-001", Name = "Field lighting and drainage", FunderId = foundation.Id, FunderReference = "FSCF-2026-044", FundId = fieldFund.Id,
            Amount = 20_000m, StartDate = new DateTime(2026, 4, 1), EndDate = new DateTime(2026, 10, 31), Stage = GrantStage.Closed,
            Budget = [new GrantBudgetLine { CategoryId = maintenance.Id, Amount = 20_000m }],
            Reports = [new GrantReport { Kind = GrantReportKind.Final, PeriodStart = new DateTime(2026, 4, 1), PeriodEnd = new DateTime(2026, 10, 31),
                DueDate = new DateTime(2026, 11, 30), SentOn = new DateTime(2026, 11, 20) }]
        };
        books.Grants.Add(fieldGrant);
        var grantPaid = book.Revenue(new DateTime(2026, 4, 10), grantsIn, 20_000m, "Field lighting and drainage grant", foundation, fieldFund, fieldGrant);
        fieldGrant.Installments = [new GrantInstallment { DueDate = new DateTime(2026, 4, 1), Amount = 20_000m, RevenueId = grantPaid.Id }];

        // Registrations, taken online in batches: 949 players at $150.
        foreach (var (day, amount, season) in new[]
                 {
                     (new DateTime(2026, 2, 15), 48_300m, "Spring"), (new DateTime(2026, 3, 1), 31_650m, "Spring"), (new DateTime(2026, 5, 15), 22_800m, "Summer"),
                     (new DateTime(2026, 8, 15), 24_900m, "Fall"), (new DateTime(2026, 9, 1), 14_700m, "Fall")
                 })
            book.Revenue(day, fees, amount, $"{season} registrations, online (batch)", method: PaymentMethod.CreditCard);

        Customer Person(string? name = null)
        {
            name ??= people.Name();
            var zip = people.Pick(new[] { "52402", "52403", "52404", "52405", "52411", "52302", "52233" });
            var city = zip switch { "52302" => "Marion", "52233" => "Hiawatha", _ => "Cedar Rapids" };
            var email = people.Next(10) < 8 ? people.Email(name, people.Pick(new[] { "cedarmail.net", "eastiowa.net", "fiveseasons.net" })) : string.Empty;
            return book.Customer(name, $"{100 + people.Next(4900)} {people.Pick(Streets)}", city, "IA", zip, "United States", email,
                $"(319) 555-{people.Next(10_000):0000}");
        }

        // Contributions without donor restrictions: $21,870.
        AnnualDonor = Person("Jennifer L. Vasquez");
        book.Revenue(new DateTime(2026, 2, 14), contributions, 100m, "Donation", AnnualDonor, gift: new DonationGift(), method: PaymentMethod.CreditCard);
        book.Revenue(new DateTime(2026, 6, 5), contributions, 300m, "Spring season appeal", AnnualDonor, gift: new DonationGift(), method: PaymentMethod.CreditCard);
        book.Revenue(new DateTime(2026, 12, 3), contributions, 500m, "Year-end gift", AnnualDonor, gift: new DonationGift(), method: PaymentMethod.Check);
        var donors = new List<Customer> { AnnualDonor };
        var left = 21_870m - 900m;
        decimal[] sizes = [25, 50, 50, 75, 100, 100, 150, 200, 250, 250, 300, 500];
        while (left > 3_000m)
        {
            var donor = Person();
            donors.Add(donor);
            for (var i = people.Next(100) < 70 ? 1 : 2; i > 0; i--)
            {
                var amount = people.Pick(sizes);
                book.Revenue(people.GivingDay(2026), contributions, amount, "Donation", donor, gift: new DonationGift(),
                    method: people.Pick(new[] { PaymentMethod.CreditCard, PaymentMethod.CreditCard, PaymentMethod.Check }));
                left -= amount;
            }
        }
        book.Revenue(new DateTime(2026, 12, 20), contributions, left, "Year-end gift", Person("Thomas R. Brennan"), gift: new DonationGift(), method: PaymentMethod.Check);

        // Contributions with donor restrictions: $9,550 for player assistance and $5,000 for the fields.
        var forPlayers = 9_550m;
        while (forPlayers > 0)
        {
            var amount = forPlayers <= 1_000m ? forPlayers : people.Pick(new[] { 50m, 100m, 100m, 150m, 250m, 500m });
            book.Revenue(new DateTime(2026, 8, 1).AddDays(people.Next(140)), contributions, amount, "Player assistance fund", people.Pick(donors),
                assistance, gift: new DonationGift(), method: PaymentMethod.CreditCard);
            forPlayers -= amount;
        }
        var whitcomb = Person("Dale and Karen Whitcomb");
        book.Revenue(new DateTime(2026, 5, 2), contributions, 5_000m, "Gift for the field lights", whitcomb, fieldFund, gift: new DonationGift(), method: PaymentMethod.Check);

        // Twelve season sponsors at $2,000, whose banners are an acknowledgment rather than a benefit.
        string[] sponsorNames =
        [
            "Kirkwood Family Dental", "Czech Village Bakery", "Marion Tire and Auto", "Prairie Creek Orthodontics", "Riverside Pizza Co.",
            "Bohemian Hardware", "Edgewood Insurance Agency", "Five Seasons Realty", "Twin Oaks Veterinary", "Cedar River Chiropractic",
            "Northland Heating and Cooling", "Hawk Ridge Physical Therapy"
        ];
        var sponsors = sponsorNames.Select(n => book.Customer(n, $"{1000 + people.Next(8000)} {people.Pick(Streets)}", "Cedar Rapids", "IA",
            people.Pick(new[] { "52402", "52403", "52404", "52405" }), "United States",
            $"office@{new string(n.ToLowerInvariant().Where(char.IsLetter).Take(14).ToArray())}.com")).ToList();
        foreach (var sponsor in sponsors)
            book.Revenue(new DateTime(2026, 3, 1).AddDays(people.Next(45)), sponsorships, 2_000m, "2026 season sponsorship", sponsor, method: PaymentMethod.Check);

        // The Season Kickoff Banquet: 250 tickets at $60, and three tables of eight at $1,200 with dinners worth $35 each.
        book.Revenue(BanquetDay, special, 15_000m, "Season Kickoff Banquet tickets, 250 at $60 (batch)", method: PaymentMethod.CreditCard);
        TableSponsor = sponsors[0];
        foreach (var sponsor in new[] { sponsors[0], sponsors[9], sponsors[10] })
            book.Revenue(BanquetDay.AddDays(-20 + people.Next(10)), special, 1_200m, "Season Kickoff Banquet table sponsorship", sponsor, method: PaymentMethod.Check,
                gift: new DonationGift { AdvantageAmount = 280m, AdvantageDescription = "a table for eight at the Season Kickoff Banquet (eight dinners at $35)" });

        foreach (var quarter in new[] { 3, 6, 9, 12 })
        {
            var day = new DateTime(2026, quarter, DateTime.DaysInMonth(2026, quarter));
            book.Revenue(day, investment, 103m, "Interest, operating savings", bank);
            book.Revenue(day, investment, 226.50m, "Endowment return", bank, endowment);
        }

        var officials = book.Supplier("Eastern Iowa Officials Association", "Cedar Rapids", "IA", "United States");
        var complex = book.Supplier("Cedar River Sports Complex", "Cedar Rapids", "IA", "United States");
        var teamSports = book.Supplier("Midwest Team Sports", "Iowa City", "IA", "United States");
        var turf = book.Supplier("Prairie Turf and Drainage", "Marion", "IA", "United States");
        var clinic = book.Supplier("Iowa Youth Coaches Clinic", "Des Moines", "IA", "United States");
        var screening = book.Supplier("SafeCheck Screening", "Cedar Rapids", "IA", "United States");
        var insurer = book.Supplier("Heartland Sports Insurance", "Des Moines", "IA", "United States");
        var software = book.Supplier("LeagueDesk Software", "Omaha", "NE", "United States");
        var cpas = book.Supplier("Kessler and Vogt CPAs", "Cedar Rapids", "IA", "United States");
        var printer = book.Supplier("Five Seasons Print and Sign", "Cedar Rapids", "IA", "United States");
        var hall = book.Supplier("Longbranch Banquet Hall", "Cedar Rapids", "IA", "United States");

        string Month(DateTime d) => d.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
        book.Expenses(41_470m, 20, new DateTime(2026, 4, 15), new DateTime(2026, 11, 15), referees, d => $"Referees and umpires, {Month(d)}", officials, seed: 41);
        book.Expenses(46_800m, 12, new DateTime(2026, 1, 5), new DateTime(2026, 12, 5), fields, d => $"Field rental and lights, {Month(d)}", complex, seed: 42);
        book.Expenses(34_200m, 8, new DateTime(2026, 2, 20), new DateTime(2026, 9, 10), uniforms, _ => "Team uniforms and equipment", teamSports, seed: 43);
        book.Expenses(7_430m, 5, new DateTime(2026, 3, 10), new DateTime(2026, 9, 20), uniforms, _ => "Uniforms for assisted players", teamSports, assistance, seed: 44);
        book.Expenses(20_000m, 3, new DateTime(2026, 5, 18), new DateTime(2026, 9, 28), maintenance, _ => "Field lighting and drainage", turf, fieldFund, fieldGrant, 45);
        book.Expenses(6_240m, 4, new DateTime(2026, 2, 7), new DateTime(2026, 8, 1), coaching, _ => "Coaching clinic", clinic, seed: 46);
        book.Expenses(3_620m, 6, new DateTime(2026, 2, 1), new DateTime(2026, 9, 1), coaching, _ => "Volunteer background checks", screening, seed: 47);
        book.Expenses(12_600m, 2, new DateTime(2026, 1, 10), new DateTime(2026, 7, 10), insurance, _ => "General liability and accident insurance", insurer, seed: 48);
        book.Expenses(38_000m, 24, new DateTime(2026, 1, 15), new DateTime(2026, 12, 31), salaries, d => $"League coordinator payroll, {Month(d)}", seed: 49);
        book.Expenses(6_310m, 12, new DateTime(2026, 1, 20), new DateTime(2026, 12, 20), office, d => $"Registration software and bank fees, {Month(d)}", software, seed: 50);
        book.Expenses(3_180m, 2, new DateTime(2026, 3, 20), new DateTime(2026, 11, 20), accounting, _ => "Annual review and Form 990", cpas, seed: 51);
        book.Expenses(5_460m, 3, new DateTime(2026, 2, 10), new DateTime(2026, 11, 5), fundraising, _ => "Banquet flyers and appeal mailing", printer, seed: 52);
        book.Expense(BanquetDay, banquet, 6_200m, "Season Kickoff Banquet dinners and hall", hall);

        company.Nonprofit = new NonprofitSetup
        {
            Ein = "84-3019276",
            NameOnFile = "Cedar Valley Youth Sports League, Inc.",
            AddressOnFile = "418 Kirkwood Court SW\nCedar Rapids, IA 52404",
            SignatoryName = Signatory,
            SignatoryTitle = "Treasurer",
            SignatureFileName = Sample.SignatureFile,
            EmailSubject = "Your 2026 giving statement from Cedar Valley Youth Sports League",
            EmailMessage = "Thank you for keeping kids on the field in 2026. Your written acknowledgment for tax purposes is attached.",
            Functions =
            [
                new ExpenseFunctionSplit { CategoryId = referees.Id },
                new ExpenseFunctionSplit { CategoryId = fields.Id },
                new ExpenseFunctionSplit { CategoryId = uniforms.Id },
                new ExpenseFunctionSplit { CategoryId = maintenance.Id },
                new ExpenseFunctionSplit { CategoryId = coaching.Id },
                new ExpenseFunctionSplit { CategoryId = insurance.Id, ProgramPercent = 80, ManagementPercent = 20 },
                new ExpenseFunctionSplit { CategoryId = salaries.Id, ProgramPercent = 60, ManagementPercent = 30, FundraisingPercent = 10 },
                new ExpenseFunctionSplit { CategoryId = office.Id, ProgramPercent = 0, ManagementPercent = 100 },
                new ExpenseFunctionSplit { CategoryId = accounting.Id, ProgramPercent = 0, ManagementPercent = 100 },
                new ExpenseFunctionSplit { CategoryId = fundraising.Id, ProgramPercent = 0, FundraisingPercent = 100 },
                new ExpenseFunctionSplit { CategoryId = banquet.Id, ProgramPercent = 0, IsEventDirectCost = true }
            ]
        };
        book.Renumber();
    }
}
