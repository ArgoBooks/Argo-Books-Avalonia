using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.NonprofitScreens;

/// <summary>
/// Lakeview Harvest Food Bank in Regina, a registered charity whose 2026 books are closed and whose 2026 receipts are about to go out.
/// Its statement for 2026 adds up to the design's figures: $340,270.00 of general fund revenue against $339,682.45 of expenses,
/// $85,885.00 into the restricted funds against $64,327.70 spent, and a $5,000.00 bequest to the endowment.
/// </summary>
internal static class SampleFoodBank
{
    public const string Name = "Lakeview Harvest Food Bank";
    public const string Signatory = "Dana Whitford";

    public static readonly DateTime GalaDay = new(2026, 10, 3);

    private static readonly string[] Streets =
    [
        "Albert Street", "Victoria Avenue", "Dewdney Avenue", "College Avenue", "Angus Street", "Garnet Street", "Rae Street",
        "McIntosh Street", "Elphinstone Street", "Cameron Street", "Athol Street", "Robinson Street", "Queen Street", "Montague Street",
        "Argyle Street", "Lakeview Avenue", "Hill Avenue", "Regina Avenue", "Pasqua Street", "Rochdale Boulevard", "Gordon Road",
        "Arcola Avenue", "Sherwood Drive", "Kramer Boulevard", "McCarthy Boulevard", "Harbour Landing Drive", "Woodland Grove Drive",
        "Parliament Avenue", "Grant Drive", "Massey Road", "Wascana Street", "Broad Street", "Toronto Street", "Winnipeg Street"
    ];

    private static readonly string[] Domains = ["prairienet.ca", "wascanamail.ca", "queencitymail.ca", "sasklink.ca"];

    /// <summary>The records the screens and documents open, found again after every fill.</summary>
    public static Revenue GalaTickets { get; private set; } = null!;

    public static Revenue Refrigerator { get; private set; } = null!;

    public static Expense SnackPurchase { get; private set; } = null!;

    public static Customer AnnualDonor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.Charity;
        company.Country = "Canada";
        company.ProvinceState = "SK";
        company.City = "Regina";
        company.Address = "1842 Broad Street";
        company.PostalCode = "S4P 1Y2";
        company.Email = "info@lakeviewharvest.ca";
        company.Phone = "(306) 555-0148";
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Localization.DateFormat = "MMM D, YYYY";

        var book = new SampleBook(data, "CAD");
        var people = new SamplePeople(2026);
        foreach (var named in new[] { "Lorraine T. Kowalchuk", "Margaret A. Lindqvist", "Gordon M. Lipinski", "Harpreet K. Sandhu", "Curtis J. Fehr", "Dana Whitford" })
            people.Reserve(named);
        var books = book.Books;

        var individual = book.Category(CategoryType.Revenue, "Individual donations", "💝");
        var corporate = book.Category(CategoryType.Revenue, "Corporate and community donations", "🏢");
        var grantsIn = book.Category(CategoryType.Revenue, "Grants", "📜");
        var events = book.Category(CategoryType.Revenue, "Fundraising events", "🎟️");
        var investment = book.Category(CategoryType.Revenue, "Investment income", "📈");
        var bequests = book.Category(CategoryType.Revenue, "Bequests", "🕊️");

        var food = book.Category(CategoryType.Expense, "Food purchases", "🥫");
        var salaries = book.Category(CategoryType.Expense, "Salaries and benefits", "👥");
        var rent = book.Category(CategoryType.Expense, "Rent and occupancy", "🏠");
        var utilities = book.Category(CategoryType.Expense, "Utilities", "💡");
        var vehicle = book.Category(CategoryType.Expense, "Vehicle and delivery", "🚚");
        var supplies = book.Category(CategoryType.Expense, "Program supplies and packaging", "📦");
        var office = book.Category(CategoryType.Expense, "Office and administration", "🖇️");
        var insurance = book.Category(CategoryType.Expense, "Insurance", "🛡️");
        var fundraising = book.Category(CategoryType.Expense, "Fundraising costs", "📣");
        var equipment = book.Category(CategoryType.Expense, "Equipment", "🧊");

        var yearStart = new DateTime(2026, 1, 1);
        Fund NewFund(string name, FundKind kind, decimal opening, string purpose)
        {
            var fund = new Fund
            {
                Id = "FND-" + (books.Funds.Count + 1).ToString("000"), Name = name, Kind = kind, OpeningBalance = opening,
                OpeningDate = yearStart, Purpose = purpose
            };
            books.Funds.Add(fund);
            return fund;
        }
        var general = NewFund("General fund", FundKind.Unrestricted, 86_420.55m,
            "Day-to-day work: food distribution, staff, the warehouse and administration.");
        var snack = NewFund("Children's snack program", FundKind.Restricted, 0m,
            "Healthy snacks for children at 14 Regina schools, paid for by the Prairie Lights Foundation.");
        var goodFood = NewFund("Good Food Box", FundKind.Restricted, 2_150m,
            "Boxes of fresh produce sold at cost to households on low incomes.");
        var freezer = NewFund("Warehouse freezer", FundKind.Restricted, 8_300m, "A walk-in freezer for the Broad Street warehouse.");
        freezer.Goal = 40_000m;
        var endowment = NewFund("Harvest endowment", FundKind.Endowment, 120_000m,
            "Capital kept for good. Its income pays for general operations.");
        endowment.IncomeFundId = general.Id;

        var prairieLights = book.Customer("Prairie Lights Foundation", "2400 College Avenue, Suite 310", "Regina", "SK", "S4P 1C8", "Canada",
            "grants@prairielights.ca", "(306) 555-0190");
        var harwood = book.Customer("Harwood Family Foundation", "55 Lakeshore Drive", "Saskatoon", "SK", "S7H 0A1", "Canada",
            "office@harwoodfamilyfoundation.ca", "(306) 555-0127");
        var queenCity = book.Customer("Queen City Community Foundation", "1150 Hamilton Street", "Regina", "SK", "S4R 2B2", "Canada",
            "grants@qccfoundation.ca", "(306) 555-0163");
        var wheatland = book.Customer("Wheatland Investment Counsel", "1874 Scarth Street, Suite 900", "Regina", "SK", "S4P 4B3", "Canada",
            "service@wheatlandcounsel.ca");

        // Grants, the oldest first, as the Grants page numbers them.
        var lastYearBox = new Grant
        {
            Id = "GRT-001", Name = "Good Food Box 2025", FunderId = harwood.Id, FunderReference = "HFF-25-017", FundId = goodFood.Id, Amount = 22_000m,
            StartDate = new DateTime(2025, 1, 1), EndDate = new DateTime(2025, 12, 31), Stage = GrantStage.Closed,
            Purpose = "Fresh produce, packing supplies and delivery for the Good Food Box in 2025.",
            Reports = [new GrantReport { Kind = GrantReportKind.Final, PeriodStart = new DateTime(2025, 1, 1), PeriodEnd = new DateTime(2025, 12, 31),
                DueDate = new DateTime(2026, 2, 28), SentOn = new DateTime(2026, 2, 19) }]
        };
        var snackGrant = new Grant
        {
            Id = "GRT-002", Name = "Children's Snack Program 2026-27", FunderId = prairieLights.Id, FunderReference = "PLF-2026-118", FundId = snack.Id,
            Amount = 48_000m, StartDate = new DateTime(2026, 4, 1), EndDate = new DateTime(2027, 3, 31), Stage = GrantStage.Awarded,
            Purpose = "Daily healthy snacks for about 1,900 children at 14 Regina elementary schools through the 2026-27 school year.",
            Contact = "Elaine Moberly, Program Officer, emoberly@prairielights.ca, (306) 555-0191",
            Budget =
            [
                new GrantBudgetLine { CategoryId = food.Id, Amount = 30_000m, Note = "Fruit, cheese, crackers and granola bars" },
                new GrantBudgetLine { CategoryId = salaries.Id, Amount = 12_000m, Note = "Program coordinator, 10 hours a week" },
                new GrantBudgetLine { CategoryId = vehicle.Id, Amount = 3_600m, Note = "Weekly school deliveries" },
                new GrantBudgetLine { CategoryId = supplies.Id, Amount = 2_400m, Note = "Snack bags and bins" }
            ],
            Reports =
            [
                new GrantReport { Kind = GrantReportKind.Interim, PeriodStart = new DateTime(2026, 4, 1), PeriodEnd = new DateTime(2026, 9, 30),
                    DueDate = new DateTime(2026, 10, 15), SentOn = new DateTime(2026, 10, 6) },
                new GrantReport { Kind = GrantReportKind.Interim, PeriodStart = new DateTime(2026, 10, 1), PeriodEnd = new DateTime(2026, 12, 31),
                    DueDate = new DateTime(2027, 1, 31),
                    Explanation = "Program supplies are over budget because snack bags for the whole school year were bought in the fall. " +
                                  "The general fund covers the difference." },
                new GrantReport { Kind = GrantReportKind.Final, PeriodStart = new DateTime(2026, 4, 1), PeriodEnd = new DateTime(2027, 3, 31),
                    DueDate = new DateTime(2027, 4, 30) }
            ],
            Notes = "The last $12,000 is paid once the final report is accepted."
        };
        var boxGrant = new Grant
        {
            Id = "GRT-003", Name = "Good Food Box 2026", FunderId = harwood.Id, FunderReference = "HFF-26-041", FundId = goodFood.Id, Amount = 25_000m,
            StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 12, 31), Stage = GrantStage.Awarded,
            Purpose = "Fresh produce, packing supplies and delivery for the Good Food Box in 2026.",
            Contact = "Ruth Harwood, Executive Director, office@harwoodfamilyfoundation.ca",
            Budget =
            [
                new GrantBudgetLine { CategoryId = food.Id, Amount = 19_500m },
                new GrantBudgetLine { CategoryId = supplies.Id, Amount = 3_000m },
                new GrantBudgetLine { CategoryId = vehicle.Id, Amount = 2_500m }
            ],
            Reports = [new GrantReport { Kind = GrantReportKind.Final, PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 12, 31),
                DueDate = new DateTime(2027, 2, 28) }]
        };
        var freezerGrant = new Grant
        {
            Id = "GRT-004", Name = "Walk-in freezer", FunderId = queenCity.Id, FunderReference = "QCCF-2027-009", FundId = freezer.Id, Amount = 15_000m,
            StartDate = new DateTime(2027, 2, 1), EndDate = new DateTime(2028, 1, 31), Stage = GrantStage.Awarded,
            Purpose = "Part of the cost of a walk-in freezer and its installation at the Broad Street warehouse.",
            Contact = "Marcel Gauthier, Grants Manager, grants@qccfoundation.ca",
            Budget = [new GrantBudgetLine { CategoryId = equipment.Id, Amount = 15_000m, Note = "Freezer, compressor and installation" }],
            Installments = [new GrantInstallment { DueDate = new DateTime(2027, 2, 1), Amount = 15_000m }],
            Reports = [new GrantReport { Kind = GrantReportKind.Final, PeriodStart = new DateTime(2027, 2, 1), PeriodEnd = new DateTime(2028, 1, 31),
                DueDate = new DateTime(2028, 3, 31) }]
        };
        var hamperGrant = new Grant
        {
            Id = "GRT-005", Name = "Summer Hamper Program 2027", FunderId = prairieLights.Id, Amount = 10_000m,
            StartDate = new DateTime(2027, 5, 1), EndDate = new DateTime(2027, 8, 31), Stage = GrantStage.Applied, DecisionExpected = new DateTime(2027, 3, 15),
            Purpose = "Weekly hampers for families while school snack programs are closed for the summer.",
            Budget =
            [
                new GrantBudgetLine { CategoryId = food.Id, Amount = 8_000m },
                new GrantBudgetLine { CategoryId = vehicle.Id, Amount = 1_200m },
                new GrantBudgetLine { CategoryId = supplies.Id, Amount = 800m }
            ]
        };
        books.Grants.AddRange([lastYearBox, snackGrant, boxGrant, freezerGrant, hamperGrant]);

        // Grant payments and endowment income, which need no receipt.
        var boxPaid = book.Revenue(new DateTime(2026, 1, 20), grantsIn, 25_000m, "Good Food Box 2026 grant", harwood, goodFood, boxGrant);
        boxGrant.Installments = [new GrantInstallment { DueDate = new DateTime(2026, 1, 15), Amount = 25_000m, RevenueId = boxPaid.Id }];
        var snackFirst = book.Revenue(new DateTime(2026, 4, 15), grantsIn, 24_000m, "Children's Snack Program grant, first installment", prairieLights, snack, snackGrant);
        var snackSecond = book.Revenue(new DateTime(2026, 10, 15), grantsIn, 12_000m, "Children's Snack Program grant, second installment", prairieLights, snack, snackGrant);
        snackGrant.Installments =
        [
            new GrantInstallment { DueDate = new DateTime(2026, 4, 15), Amount = 24_000m, RevenueId = snackFirst.Id },
            new GrantInstallment { DueDate = new DateTime(2026, 10, 15), Amount = 12_000m, Condition = "After the first interim report", RevenueId = snackSecond.Id },
            new GrantInstallment { DueDate = new DateTime(2027, 5, 31), Amount = 12_000m, Condition = "After the final report is accepted" }
        ];
        foreach (var (quarter, day) in new[] { ("first", new DateTime(2026, 3, 31)), ("second", new DateTime(2026, 6, 30)), ("third", new DateTime(2026, 9, 30)), ("fourth", new DateTime(2026, 12, 31)) })
            book.Revenue(day, investment, 1_215m, $"Harvest endowment income, {quarter} quarter", wheatland);

        Customer Person(string? name = null, bool street = true)
        {
            name ??= people.Name();
            var inRegina = people.Next(10) < 9;
            var postal = inRegina
                ? $"S4{"NPRSTVWXYZ"[people.Next(10)]} {people.Next(10)}{"ABCEGHJKLMNPRSTVWXYZ"[people.Next(20)]}{people.Next(10)}"
                : "S0G " + people.Next(10) + "A" + people.Next(10);
            var city = inRegina ? "Regina" : people.Pick(["White City", "Pilot Butte", "Lumsden", "Balgonie"]);
            var email = people.Next(10) < 8 ? people.Email(name, people.Pick(Domains)) : string.Empty;
            return book.Customer(name, street ? $"{100 + people.Next(5800)} {people.Pick(Streets)}" : string.Empty, city, "SK", postal, "Canada", email,
                $"(306) 555-{people.Next(10_000):0000}");
        }
        DonationGift Gift() => new();

        // Thirty monthly donors give $1,950 a month by pre-authorized debit: $23,400 over the year.
        AnnualDonor = Person("Lorraine T. Kowalchuk");
        var monthly = new List<(Customer Donor, decimal Amount)> { (AnnualDonor, 50m) };
        foreach (var amount in Enumerable.Repeat(25m, 10).Concat(Enumerable.Repeat(50m, 11)).Concat(Enumerable.Repeat(100m, 6)).Concat(Enumerable.Repeat(250m, 2)))
            monthly.Add((Person(), amount));
        foreach (var (donor, amount) in monthly)
        {
            for (var month = 1; month <= 12; month++)
                book.Revenue(new DateTime(2026, month, 1), individual, amount, "Monthly gift", donor, gift: Gift());
        }

        // The rest of the general fund's individual giving: $186,680.00 in cash and a $2,400.00 refrigerator.
        var donors = monthly.Select(m => m.Donor).ToList();
        var others = 186_680m;
        book.Revenue(new DateTime(2026, 12, 10), individual, 500m, "Christmas gift", AnnualDonor, gift: Gift());
        others -= 500m;
        decimal[] sizes = [25, 30, 40, 50, 50, 75, 100, 100, 100, 150, 200, 250, 250, 300, 500, 500, 1000, 2500];
        var index = 0;
        while (others > 15_000m)
        {
            // Six donors gave by e-transfer with only an email, so their receipts wait for a home address.
            var donor = Person(street: index % 41 != 7 || index > 250);
            donors.Add(donor);
            var gifts = people.Next(100) switch { < 50 => 1, < 85 => 2, _ => 3 };
            for (var i = 0; i < gifts; i++)
            {
                var amount = people.Pick(sizes);
                book.Revenue(people.GivingDay(2026), individual, amount, "Donation", donor, gift: Gift(),
                    method: people.Pick([PaymentMethod.CreditCard, PaymentMethod.CreditCard, PaymentMethod.BankTransfer, PaymentMethod.Check]));
                others -= amount;
            }
            index++;
        }
        var major = Person("Margaret A. Lindqvist");
        book.Revenue(new DateTime(2026, 12, 18), individual, others, "Year-end gift", major, gift: Gift(), method: PaymentMethod.Check);

        var gordon = Person("Gordon M. Lipinski");
        Refrigerator = book.Revenue(new DateTime(2026, 3, 14), individual, 2_400m, "Donated refrigerator for the warehouse", gordon,
            method: PaymentMethod.Other, gift: new DonationGift
            {
                IsNonCash = true,
                PropertyDescription = "True T-49 two-door reach-in refrigerator, used, in working order",
                AppraiserName = "Queen City Restaurant Equipment Ltd.",
                AppraiserAddress = "1520 Park Street, Regina SK S4N 2G2"
            });

        // Twenty-four businesses and community groups: $81,500.00.
        (string Name, decimal Amount, string Street, string Postal)[] businesses =
        [
            ("Prairie Sky Credit Union", 12_500m, "2055 Albert Street", "S4P 2T8"),
            ("Wascana Dental Group", 7_500m, "3110 Hillsdale Street", "S4S 5Z6"),
            ("Northgate Hardware Ltd.", 9_000m, "489 Albert Street North", "S4R 3C3"),
            ("Westfield Engineering Ltd.", 5_000m, "1900 Dewdney Avenue", "S4R 1G9"),
            ("Prairie Agri-Supply Inc.", 5_000m, "600 Park Street", "S4N 5N1"),
            ("Harbour Landing Rotary Club", 5_000m, "4800 Gordon Road", "S4W 0B7"),
            ("Dewdney Avenue Motors", 4_000m, "1255 Dewdney Avenue", "S4R 1G2"),
            ("Sunrise Bakery Ltd.", 3_500m, "2310 Victoria Avenue", "S4P 0S6"),
            ("Queen City Kinsmen Club", 3_000m, "1440 Scarth Street", "S4R 2E9"),
            ("Albert Street Pharmacy", 3_000m, "3806 Albert Street", "S4S 3R2"),
            ("Emerald Park Builders Ltd.", 3_000m, "8 Great Plains Road", "S4L 1B6"),
            ("Hillsdale Lions Club", 2_500m, "2100 Hillsdale Street", "S4S 6E1"),
            ("Cathedral Village Merchants Association", 2_500m, "2900 13th Avenue", "S4T 1N8"),
            ("K and L Plumbing and Heating", 2_500m, "1621 Ross Avenue", "S4N 4Y2"),
            ("Tower Road Veterinary Clinic", 2_000m, "2500 Tower Road", "S4V 3B2"),
            ("Royal Ridge Realty", 2_000m, "4561 Parliament Avenue", "S4W 0G3"),
            ("Canora Insurance Brokers", 2_000m, "1801 Hamilton Street", "S4P 4B4"),
            ("Lakeview Community Association", 1_500m, "3200 Regina Avenue", "S4S 0M5"),
            ("Buffalo Lake Investments Ltd.", 1_500m, "2220 12th Avenue", "S4P 0M8"),
            ("Lakeview School Community Council", 1_000m, "3200 McCallum Avenue", "S4S 0R8"),
            ("Regina Grain Handlers Local 41", 1_000m, "1275 Broad Street", "S4R 1Y1"),
            ("Whitmore Park Home Bakers", 1_000m, "3915 Montague Street", "S4S 3J8"),
            ("Victoria Square Optometry", 750m, "2223 Victoria Avenue East", "S4N 6E4"),
            ("Pasqua Street Yoga", 750m, "4420 Albert Street", "S4S 6B4")
        ];
        foreach (var (name, amount, street, postal) in businesses)
        {
            var business = book.Customer(name, street, "Regina", "SK", postal, "Canada", $"office@{new string(name.ToLowerInvariant().Where(char.IsLetter).Take(16).ToArray())}.ca");
            book.Revenue(new DateTime(2026, people.Pick([6, 10, 11, 12, 12, 12]), 1 + people.Next(27)), corporate, amount, "Community donation", business,
                gift: Gift(), method: PaymentMethod.Check);
        }

        // The harvest gala: 135 pairs and five single tickets at $150, each with a $60 dinner, receipted in October.
        var galaBuyers = donors.Where(DonationReceiptsHaveAddress).Take(139).ToList();
        var sandhu = Person("Harpreet K. Sandhu");
        galaBuyers.Insert(23, sandhu);
        var number = 1;
        foreach (var (buyer, i) in galaBuyers.Select((b, i) => (b, i)))
        {
            var tickets = i < 5 ? 1 : 2;
            var revenue = book.Revenue(GalaDay, events, 150m * tickets, tickets == 1 ? "Harvest Gala ticket" : "Harvest Gala tickets", buyer,
                gift: new DonationGift { AdvantageAmount = 60m * tickets, AdvantageDescription = tickets == 1 ? "Gala dinner, $60" : "Gala dinner for two, $60 a person" },
                method: PaymentMethod.CreditCard, quantity: tickets);
            if (buyer == sandhu)
                GalaTickets = revenue;
            books.Receipts.Add(new DonationReceipt
            {
                Number = $"2026-{number++:0000}", DonorId = buyer.Id, Kind = DonationReceiptKind.Single, GiftYear = 2026, GiftDate = GalaDay,
                IssuedOn = new DateTime(2026, 10, 16), SentOn = new DateTime(2026, 10, 16), GiftAmount = revenue.Total,
                AdvantageAmount = revenue.Gift!.AdvantageAmount, AdvantageDescription = revenue.Gift.AdvantageDescription,
                EligibleAmount = revenue.Total - revenue.Gift.AdvantageAmount, RevenueIds = [revenue.Id],
                Delivery = string.IsNullOrEmpty(buyer.Email) ? ReceiptDelivery.Mail : ReceiptDelivery.Email
            });
        }
        var fehr = Person("Curtis J. Fehr");
        book.Revenue(GalaDay, events, 180m, "Silent auction: spa weekend", fehr, method: PaymentMethod.CreditCard,
            gift: new DonationGift { AdvantageAmount = 170m, AdvantageDescription = "Weekend for two at a Manitou Beach spa, valued at $170" });

        // The freezer appeal this fall and gifts for the Good Food Box.
        book.Revenue(new DateTime(2026, 11, 20), individual, 250m, "Warehouse freezer appeal", AnnualDonor, freezer, gift: Gift());
        Appeal(book, people, donors, individual, freezer, 18_645m - 250m, "Warehouse freezer appeal", [50, 100, 100, 150, 200, 250, 500, 1000],
            new DateTime(2026, 9, 15), 107);
        Appeal(book, people, donors, individual, goodFood, 6_240m, "Good Food Box", [25, 40, 50, 100, 120, 240], new DateTime(2026, 1, 10), 350);

        // A bequest to the endowment, receipted to the estate in December.
        var estate = book.Customer("Estate of Margaret E. Sorensen", "c/o Lindgren Moen LLP, 1900 Albert Street", "Regina", "SK", "S4P 4K8", "Canada");
        var bequest = book.Revenue(new DateTime(2026, 11, 30), bequests, 5_000m, "Bequest", estate, endowment, gift: Gift(), method: PaymentMethod.Check);
        books.Receipts.Add(new DonationReceipt
        {
            Number = "2026-0141", DonorId = estate.Id, Kind = DonationReceiptKind.Single, GiftYear = 2026, GiftDate = bequest.Date,
            IssuedOn = new DateTime(2026, 12, 18), SentOn = new DateTime(2026, 12, 18), GiftAmount = 5_000m, EligibleAmount = 5_000m,
            RevenueIds = [bequest.Id], Delivery = ReceiptDelivery.Mail
        });

        // General fund spending: $339,682.45.
        var wholesale = book.Supplier("Prairie Wholesale Foods", "Regina", "SK", "Canada", "orders@prairiewholesale.ca");
        var produce = book.Supplier("Lakeview Farms Produce", "Regina", "SK", "Canada");
        var landlord = book.Supplier("Broad Street Properties Ltd.", "Regina", "SK", "Canada");
        var power = book.Supplier("SaskPower", "Regina", "SK", "Canada");
        var gas = book.Supplier("SaskEnergy", "Regina", "SK", "Canada");
        var fuel = book.Supplier("Regina Fleet Fuel Ltd.", "Regina", "SK", "Canada");
        var repair = book.Supplier("Ring Road Truck Repair", "Regina", "SK", "Canada");
        var packaging = book.Supplier("Northgate Packaging Supply", "Regina", "SK", "Canada");
        var officeSupply = book.Supplier("Victoria Avenue Office Supply", "Regina", "SK", "Canada");
        var insurer = book.Supplier("Harvest Mutual Insurance", "Saskatoon", "SK", "Canada");
        var venue = book.Supplier("Wascana Banquet Centre", "Regina", "SK", "Canada");
        var printer = book.Supplier("Cathedral Print Shop", "Regina", "SK", "Canada");

        string Month(DateTime d) => d.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
        var yearEnd = new DateTime(2026, 12, 31);
        book.Expenses(70_150m, 24, new DateTime(2026, 1, 6), new DateTime(2026, 12, 21), food, d => $"Food for hampers, {Month(d)}", wholesale, seed: 11);
        book.Expenses(26_250m, 12, new DateTime(2026, 1, 14), new DateTime(2026, 12, 9), food, d => $"Fresh produce, {Month(d)}", produce, seed: 12);
        book.Expenses(148_200m, 24, new DateTime(2026, 1, 15), new DateTime(2026, 12, 31), salaries, d => $"Staff payroll, {Month(d)}", seed: 13);
        for (var month = 1; month <= 12; month++)
            book.Expense(new DateTime(2026, month, 1), rent, 3_000m, $"Warehouse rent, {Month(new DateTime(2026, month, 1))}", landlord);
        book.Expenses(7_412.60m, 12, new DateTime(2026, 1, 20), new DateTime(2026, 12, 18), utilities, d => $"Electricity, {Month(d)}", power, seed: 14);
        book.Expenses(4_433.60m, 12, new DateTime(2026, 1, 22), new DateTime(2026, 12, 21), utilities, d => $"Natural gas, {Month(d)}", gas, seed: 15);
        book.Expenses(10_880.35m, 24, new DateTime(2026, 1, 8), new DateTime(2026, 12, 28), vehicle, d => $"Van fuel, {Month(d)}", fuel, seed: 16);
        book.Expenses(3_380.40m, 4, new DateTime(2026, 2, 17), new DateTime(2026, 11, 24), vehicle, _ => "Van service and repairs", repair, seed: 17);
        book.Expenses(6_114.90m, 10, new DateTime(2026, 1, 27), new DateTime(2026, 12, 1), supplies, _ => "Hamper boxes, bags and labels", packaging, seed: 18);
        book.Expenses(7_980.60m, 12, new DateTime(2026, 1, 12), new DateTime(2026, 12, 14), office, d => $"Office supplies and software, {Month(d)}", officeSupply, seed: 19);
        book.Expenses(1_440m, 12, new DateTime(2026, 1, 31), yearEnd, office, _ => "Bank service charges", seed: 20);
        book.Expense(new DateTime(2026, 1, 15), insurance, 4_980m, "Property and liability insurance, 2026", insurer);
        book.Expense(GalaDay, fundraising, 9_800m, "Harvest Gala venue and dinner", venue);
        book.Expense(new DateTime(2026, 9, 2), fundraising, 1_840m, "Gala tickets and fall appeal printing", printer);
        book.Expense(new DateTime(2026, 11, 3), fundraising, 820m, "Postage, fall appeal");

        // The Children's snack program, on the Prairie Lights grant: $35,836.35 from April to December.
        var april = new DateTime(2026, 4, 1);
        var september = new DateTime(2026, 9, 30);
        book.Expenses(14_220.15m, 12, new DateTime(2026, 4, 8), new DateTime(2026, 9, 23), food, _ => "Snack food for schools", wholesale, snack, snackGrant, 21);
        book.Expenses(6_341.65m, 5, new DateTime(2026, 10, 7), new DateTime(2026, 12, 9), food, _ => "Snack food for schools", wholesale, snack, snackGrant, 22);
        SnackPurchase = book.Expense(new DateTime(2026, 11, 12), food, 1_284.60m, "Snack food: apples, cheese strings and granola bars", wholesale, snack, snackGrant);
        SnackPurchase.ReferenceNumber = "PWF-118204";
        for (var month = 4; month <= 12; month++)
            book.Expense(new DateTime(2026, month, 28), salaries, 1_000m, $"Snack program coordinator, {Month(new DateTime(2026, month, 1))}", fund: snack, grant: snackGrant);
        book.Expenses(1_610.90m, 6, new DateTime(2026, 4, 29), new DateTime(2026, 9, 29), vehicle, _ => "School deliveries, fuel", fuel, snack, snackGrant, 23);
        book.Expenses(807.70m, 3, new DateTime(2026, 10, 30), new DateTime(2026, 12, 18), vehicle, _ => "School deliveries, fuel", fuel, snack, snackGrant, 24);
        book.Expenses(1_598.75m, 4, april.AddDays(3), september.AddDays(-10), supplies, _ => "Snack bags and bins", packaging, snack, snackGrant, 25);
        book.Expenses(972.60m, 2, new DateTime(2026, 10, 5), new DateTime(2026, 10, 26), supplies, _ => "Snack bags for the school year", packaging, snack, snackGrant, 26);

        // The Good Food Box, on the Harwood grant and the fund's own gifts.
        book.Expenses(19_214.80m, 24, new DateTime(2026, 1, 12), new DateTime(2026, 12, 14), food, _ => "Good Food Box produce", produce, goodFood, boxGrant, 27);
        book.Expenses(2_866.15m, 6, new DateTime(2026, 1, 19), new DateTime(2026, 11, 16), supplies, _ => "Good Food Box boxes and liners", packaging, goodFood, boxGrant, 28);
        book.Expenses(2_310.40m, 12, new DateTime(2026, 1, 26), new DateTime(2026, 12, 21), vehicle, _ => "Good Food Box deliveries, fuel", fuel, goodFood, boxGrant, 29);
        book.Expenses(4_100m, 4, new DateTime(2026, 3, 16), new DateTime(2026, 12, 7), food, _ => "Good Food Box produce", produce, goodFood, seed: 30);

        company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "84512 3907 RR0001",
            NameOnFile = "Lakeview Harvest Food Bank Inc.",
            AddressOnFile = "1842 Broad Street\nRegina SK  S4P 1Y2",
            ReceiptLocality = "Regina, Saskatchewan",
            SignatoryName = Signatory,
            SignatoryTitle = "Treasurer",
            SignatureFileName = Sample.SignatureFile,
            ReceiptPrefix = "2026-",
            NextReceiptNumber = 142,
            MinimumToReceipt = 20m,
            EmailSubject = "Your 2026 donation receipt from Lakeview Harvest Food Bank",
            EmailMessage = "Thank you for standing with Lakeview Harvest in 2026. Your official receipt for income tax purposes is attached.",
            Functions =
            [
                new ExpenseFunctionSplit { CategoryId = food.Id },
                new ExpenseFunctionSplit { CategoryId = salaries.Id, ProgramPercent = 75, ManagementPercent = 20, FundraisingPercent = 5 },
                new ExpenseFunctionSplit { CategoryId = rent.Id, ProgramPercent = 85, ManagementPercent = 15 },
                new ExpenseFunctionSplit { CategoryId = utilities.Id, ProgramPercent = 85, ManagementPercent = 15 },
                new ExpenseFunctionSplit { CategoryId = vehicle.Id },
                new ExpenseFunctionSplit { CategoryId = supplies.Id },
                new ExpenseFunctionSplit { CategoryId = office.Id, ProgramPercent = 0, ManagementPercent = 100 },
                new ExpenseFunctionSplit { CategoryId = insurance.Id, ProgramPercent = 80, ManagementPercent = 20 },
                new ExpenseFunctionSplit { CategoryId = fundraising.Id, ProgramPercent = 0, FundraisingPercent = 100 },
                new ExpenseFunctionSplit { CategoryId = equipment.Id }
            ]
        };
        book.Renumber();
    }

    private static bool DonationReceiptsHaveAddress(Customer donor) => !string.IsNullOrEmpty(donor.Address.Street);

    /// <summary>Gifts to a restricted fund from donors who already give, in everyday amounts that add up to the appeal's total.</summary>
    private static void Appeal(SampleBook book, SamplePeople people, List<Customer> donors, Category category, Fund fund, decimal total,
        string description, decimal[] sizes, DateTime from, int days)
    {
        while (total > 0)
        {
            var amount = total <= sizes.Max() * 2 ? total : people.Pick(sizes);
            book.Revenue(from.AddDays(people.Next(days)), category, amount, description, people.Pick(donors), fund, gift: new DonationGift(),
                method: PaymentMethod.CreditCard);
            total -= amount;
        }
    }
}
