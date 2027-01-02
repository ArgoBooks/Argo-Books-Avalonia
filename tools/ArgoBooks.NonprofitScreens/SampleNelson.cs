using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Maitai Valley Food Rescue Trust, a registered charity and donee organisation in Nelson with a 31 March balance date, whose 2026 figures are the research's.</summary>
internal static class SampleNelson
{
    public const string Name = "Maitai Valley Food Rescue Trust";
    public const string Signatory = "Ngaire Thompson";

    public static readonly Sample Organization = new(Name, Fill, Signatory);

    public static readonly DateTime DinnerDay = new(2026, 2, 21);

    private static readonly string[] FirstNames =
    [
        "Mere", "Tama", "Olivia", "Liam", "Aroha", "Nikau", "Charlotte", "Finn", "Ana", "Rawiri", "Isla", "Hamish", "Kiri", "Sione", "Priya",
        "Jack", "Emma", "Wiremu", "Sophie", "Lucas", "Ruby", "Manaia", "Harriet", "George", "Moana", "Ben", "Lily", "Tane"
    ];

    private static readonly string[] LastNames =
    [
        "Te Whare", "Ngata", "Smith", "Wilson", "Brown", "Parata", "Taylor", "McKenzie", "Fifita", "Patel", "Harris", "Kereama", "O'Sullivan",
        "Hohaia", "Campbell", "Robinson", "Chen", "Tamihana", "Walker", "Clarke", "Morgan", "Rangi", "Stewart", "Jones"
    ];

    private static readonly (string Suburb, string Postcode)[] Suburbs =
    [
        ("Nelson", "7010"), ("Nelson South", "7010"), ("The Wood", "7010"), ("Tahunanui", "7011"), ("Stoke", "7011"), ("Atawhai", "7010"),
        ("Enner Glynn", "7011"), ("Richmond", "7020")
    ];

    private static readonly string[] Streets =
    [
        "Trafalgar Street", "Hardy Street", "Collingwood Street", "Bridge Street", "Tasman Street", "Nile Street", "Milton Street", "Brook Street",
        "Rutherford Street", "Waimea Road", "Main Road", "Brougham Street"
    ];

    /// <summary>$40 a month by automatic payment, on one receipt for the year ended 31 March 2026.</summary>
    public static Customer YearlyDonor { get; private set; } = null!;

    /// <summary>$2 a week under the Trust's instalment arrangement, receipted as the year's $104 total.</summary>
    public static Customer InstalmentDonor { get; private set; } = null!;

    /// <summary>A dinner ticket and an optional donation paid together, with only the donation receipted.</summary>
    public static Customer DinnerDonor { get; private set; } = null!;

    public static Revenue DinnerPayment { get; private set; } = null!;

    /// <summary>A grower who gave apples, acknowledged with no amount.</summary>
    public static Customer GoodsDonor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.Charity;
        company.Country = "New Zealand";
        company.ProvinceState = string.Empty;
        company.City = "Nelson";
        company.Address = "52 Vanguard Street";
        company.PostalCode = "7010";
        company.Email = "treasurer@maitaifoodrescue.org.nz";
        company.Phone = "03 548 0192";
        company.FinancialYearStartMonth = null;
        company.FinancialYearStartDay = null;
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "NZD";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        var book = new SampleBook(data, "NZD");
        var books = book.Books;
        var people = new SamplePeople(7010, FirstNames, LastNames);
        foreach (var named in new[] { "Aroha Walker", "Grace Liu", "Hemi Tane", "Sarah Bennett", Signatory })
            people.Reserve(named);

        var yearStart = new DateTime(2025, 4, 1);
        var balanceDate = new DateTime(2026, 3, 31);
        data.Settings.OpeningBalance = new OpeningBalance { Amount = 24_310.55m, Currency = "NZD", Date = yearStart };
        var general = new Fund
        {
            Id = "FND-001", Name = "General fund", Kind = FundKind.Unrestricted, OpeningBalance = 24_310.55m, OpeningDate = yearStart,
            Purpose = "Collecting surplus food from growers and shops and taking it to pantries, schools and marae."
        };
        var chiller = new Fund
        {
            Id = "FND-002", Name = "Chiller expansion", Kind = FundKind.Restricted, OpeningDate = yearStart,
            Purpose = "a walk-in chiller extension, funded by the Nelson Bays Community Fund"
        };
        books.Funds.Add(general);
        books.Funds.Add(chiller);

        var donations = book.Category(CategoryType.Revenue, "Donations", "💝");
        var tickets = book.Category(CategoryType.Revenue, "Dinner tickets", "🎟️");
        var bequests = book.Category(CategoryType.Revenue, "Bequests", "🕊️");
        var grants = book.Category(CategoryType.Revenue, "Grants received", "📜");
        var interest = book.Category(CategoryType.Revenue, "Interest received", "🏦");

        var dinnerCosts = book.Category(CategoryType.Expense, "Fundraising dinner costs", "🍽️");
        var volunteers = book.Category(CategoryType.Expense, "Volunteer costs", "🤝");
        var van = book.Category(CategoryType.Expense, "Van and fuel", "🚐");
        var rent = book.Category(CategoryType.Expense, "Rent and power", "🏠");
        var packaging = book.Category(CategoryType.Expense, "Packaging and supplies", "📦");
        var coordinator = book.Category(CategoryType.Expense, "Coordinator contract", "🗂️");
        var pantryGrants = book.Category(CategoryType.Expense, "Grants to community pantries", "🥫");
        var panels = book.Category(CategoryType.Expense, "Chiller panels", "🧊");
        panels.PurchaseKind = "capital";

        Customer Person(string? name = null)
        {
            name ??= people.Name();
            var (suburb, postcode) = people.Pick(Suburbs);
            var email = people.Email(name.Replace("'", string.Empty), people.Pick(new[] { "xtra.example.nz", "nelsonmail.co.nz", "tasmannet.nz" }));
            return book.Customer(name, $"{1 + people.Next(120)} {people.Pick(Streets)}", suburb, string.Empty, postcode, "New Zealand", email);
        }

        Revenue Give(DateTime day, decimal amount, string description, Customer from, PaymentMethod method = PaymentMethod.BankTransfer) =>
            book.Revenue(day, donations, amount, description, from, gift: new DonationGift(), method: method);

        YearlyDonor = book.Customer("Aroha Walker", "17 Tasman Street", "Nelson", string.Empty, "7010", "New Zealand", "aroha.walker@nelsonmail.co.nz");
        var arohaYear = new List<Revenue>();
        for (var day = new DateTime(2025, 4, 1); day <= new DateTime(2026, 12, 1); day = day.AddMonths(1))
        {
            var gift = Give(day, 40m, "Automatic payment", YearlyDonor);
            if (day <= balanceDate)
                arohaYear.Add(gift);
        }

        InstalmentDonor = book.Customer("Grace Liu", "9 Brougham Street", "Nelson", string.Empty, "7010", "New Zealand", "grace.liu@tasmannet.nz");
        InstalmentDonor.Tags.Add(NewZealandNonprofitRules.InstalmentTag);
        var graceYear = new List<Revenue>();
        for (var day = new DateTime(2025, 4, 6); day <= new DateTime(2026, 12, 27); day = day.AddDays(7))
        {
            var gift = Give(day, 2m, "Weekly gift", InstalmentDonor, PaymentMethod.CreditCard);
            if (day <= balanceDate)
                graceYear.Add(gift);
        }

        DinnerDonor = book.Customer("Hemi Tane", "4 Collingwood Street", "Nelson", string.Empty, "7010", "New Zealand", "hemi.tane@xtra.example.nz");
        DinnerPayment = book.Revenue(new DateTime(2026, 1, 30), donations, 200m, "Harvest Long Table Dinner ticket and donation", DinnerDonor,
            method: PaymentMethod.CreditCard, gift: new DonationGift { AdvantageAmount = 120m, AdvantageDescription = "Harvest Long Table Dinner ticket" });
        var sarah = book.Customer("Sarah Bennett", "23 Alton Street", "Nelson", string.Empty, "7010", "New Zealand", "sarah.bennett@nelsonmail.co.nz");
        book.Revenue(new DateTime(2026, 2, 2), donations, 150m, "Harvest Long Table Dinner supporter ticket", sarah, method: PaymentMethod.CreditCard,
            gift: new DonationGift { AdvantageAmount = 150m, AdvantageDescription = "Supporter ticket, dinner included in the price" });

        GoodsDonor = book.Customer("Stoke Fresh Produce Limited", "310 Main Road", "Stoke, Nelson", string.Empty, "7011", "New Zealand", "office@stokefresh.co.nz",
            companyName: "Stoke Fresh Produce Limited");
        var apples = book.Revenue(new DateTime(2026, 2, 18), donations, 0m, "Apples", GoodsDonor, method: PaymentMethod.Other,
            gift: new DonationGift { IsNonCash = true, PropertyDescription = "400 kg of apples" });

        // A bank transfer with the reference DONATION and no name, which waits until someone matches it to a donor.
        Give(new DateTime(2026, 1, 20), 150m, "Bank transfer, reference DONATION", book.Customer("Unknown payer", string.Empty, string.Empty, string.Empty, string.Empty, "New Zealand"));
        Give(new DateTime(2026, 3, 14), 3m, "Cash left at the depot", book.Customer("Walk-in visitor", string.Empty, string.Empty, string.Empty, string.Empty, "New Zealand"),
            PaymentMethod.Cash);

        decimal[] amounts = [20, 25, 50, 50, 100, 100, 150, 200, 250];
        var everyday = new List<Customer>();
        for (var i = 0; i < 40; i++)
            everyday.Add(Person());
        foreach (var donor in everyday)
            for (var gift = 2 + people.Next(4); gift > 0; gift--)
                Give(yearStart.AddDays(people.Next(365)), people.Pick(amounts), "Donation", donor);
        foreach (var donor in everyday.Take(28))
            Give(new DateTime(2026, 4, 1).AddDays(people.Next(270)), people.Pick(amounts), "Donation", donor);

        book.Revenue(DinnerDay.AddDays(-5), tickets, 4_680m, "Harvest Long Table Dinner tickets (batch)", quantity: 39, method: PaymentMethod.CreditCard);
        // A bequest can't earn a donation tax credit, so it has no receipt; it brings the year's donations and fundraising to $38,420.
        var raised = data.Revenues.Where(r => r.Date >= yearStart && r.Date <= balanceDate && r.GrantId == null).Sum(r => r.Total);
        book.Revenue(new DateTime(2025, 11, 12), bequests, 38_420m - raised, "Bequest, estate of the late Margaret R. Aldridge",
            book.Customer("Estate of the late Margaret R. Aldridge", "c/- Tasman Law, 88 Hardy Street", "Nelson", string.Empty, "7010", "New Zealand"));

        var fund = book.Customer("Nelson Bays Community Fund", "PO Box 1234", "Nelson", string.Empty, "7040", "New Zealand", "grants@nbcf.example.nz");
        var grant = new Grant
        {
            Id = "GRT-001", Name = "Chiller expansion", FunderId = fund.Id, FunderReference = "NBCF-2025-117", FundId = chiller.Id, Amount = 25_000m,
            StartDate = new DateTime(2025, 7, 1), EndDate = new DateTime(2026, 6, 30), Stage = GrantStage.Awarded,
            Purpose = "A walk-in chiller extension, so the Trust can take chilled food from supermarkets.",
            Installments = [new GrantInstallment { DueDate = new DateTime(2025, 7, 15), Amount = 25_000m }]
        };
        books.Grants.Add(grant);
        var payment = book.Revenue(new DateTime(2025, 7, 15), grants, 25_000m, "Chiller expansion grant", fund, chiller, grant);
        grant.Installments[0].RevenueId = payment.Id;

        foreach (var (day, amount) in new[]
                 {
                     (new DateTime(2025, 6, 30), 150.10m), (new DateTime(2025, 9, 30), 152.30m), (new DateTime(2025, 12, 31), 153.80m),
                     (new DateTime(2026, 3, 31), 156.20m), (new DateTime(2026, 6, 30), 158.90m), (new DateTime(2026, 9, 30), 160.40m)
                 })
            book.Revenue(day, interest, amount, "Term deposit interest");

        var landlord = book.Supplier("Vanguard Street Properties", "Nelson", string.Empty, "New Zealand");
        var boathouse = book.Supplier("The Boathouse Nelson", "Nelson", string.Empty, "New Zealand");
        var builder = book.Supplier("Tasman Refrigeration", "Richmond", string.Empty, "New Zealand");
        book.Expenses(3_150m, 1, DinnerDay, DinnerDay, dinnerCosts, _ => "Harvest Long Table Dinner venue and catering", boathouse, seed: 91);
        book.Expenses(1_240m, 6, new DateTime(2025, 5, 10), new DateTime(2026, 3, 14), volunteers, _ => "Volunteer lunches and mileage", seed: 92);
        book.Expenses(12_400m, 12, new DateTime(2025, 4, 20), new DateTime(2026, 3, 20), van, _ => "Van fuel, RUC and servicing", seed: 93);
        book.Expenses(15_600m, 12, new DateTime(2025, 4, 1), new DateTime(2026, 3, 1), rent, d => $"Depot rent and power, {d:MMMM yyyy}", landlord, seed: 94);
        book.Expenses(8_970.35m, 10, new DateTime(2025, 4, 15), new DateTime(2026, 3, 25), packaging, _ => "Crates, bags and labels", seed: 95);
        book.Expenses(12_900m, 12, new DateTime(2025, 4, 30), new DateTime(2026, 3, 31), coordinator, d => $"Volunteer coordinator, {d:MMMM yyyy}", seed: 96);
        book.Expenses(1_000m, 1, new DateTime(2026, 2, 2), new DateTime(2026, 2, 2), pantryGrants, _ => "Grant to the Nelson Tasman community pantry", seed: 97);
        book.Expenses(6_480m, 1, new DateTime(2025, 10, 10), new DateTime(2025, 10, 10), panels, _ => "Walk-in chiller panels", builder, chiller, grant, seed: 98);
        book.Expenses(11_700m, 9, new DateTime(2026, 4, 1), new DateTime(2026, 12, 1), rent, d => $"Depot rent and power, {d:MMMM yyyy}", landlord, seed: 99);
        book.Expenses(9_450m, 9, new DateTime(2026, 4, 20), new DateTime(2026, 12, 20), van, _ => "Van fuel, RUC and servicing", seed: 100);

        company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "CC61847",
            NameOnFile = Name,
            AddressOnFile = "52 Vanguard Street\nNelson 7010",
            SignatoryName = Signatory,
            SignatoryTitle = "Treasurer",
            SignatureFileName = Sample.SignatureFile,
            ReceiptPrefix = "2026-",
            NextReceiptNumber = 189
        };
        company.Nonprofit.SetField(NewZealandNonprofitRules.IrdKey, "139-418-623");
        company.Nonprofit.SetField(NewZealandNonprofitRules.DoneeFromKey, "1/07/2021");
        book.Renumber();

        void Issued(string number, Customer donor, DonationReceiptKind kind, DateTime issuedOn, IReadOnlyList<Revenue> gifts, decimal eligible)
        {
            books.Receipts.Add(new DonationReceipt
            {
                Number = number, DonorId = donor.Id, Kind = kind, GiftYear = 2026, GiftDate = gifts[0].Date, IssuedOn = issuedOn, SentOn = issuedOn,
                GiftAmount = gifts.Sum(g => g.Total), AdvantageAmount = gifts.Sum(g => g.Gift!.AdvantageAmount),
                AdvantageDescription = gifts[0].Gift!.AdvantageDescription, EligibleAmount = eligible, PropertyDescription = gifts[0].Gift!.PropertyDescription,
                RevenueIds = [.. gifts.Select(g => g.Id)], Delivery = ReceiptDelivery.Email
            });
        }

        Issued("2026-0064", DinnerDonor, DonationReceiptKind.Single, new DateTime(2026, 1, 30), [DinnerPayment], 80m);
        Issued("2026-0171", GoodsDonor, DonationReceiptKind.NonCash, new DateTime(2026, 2, 20), [apples], 0m);
        Issued("2026-0187", YearlyDonor, DonationReceiptKind.Annual, new DateTime(2026, 4, 7), arohaYear, 480m);
        Issued("2026-0188", InstalmentDonor, DonationReceiptKind.Annual, new DateTime(2026, 4, 7), graceYear, 104m);

        // The other donors' receipts for the year ended 31 March 2026 went out in April.
        var setup = company.Nonprofit;
        foreach (var page in new[] { 2026, 2025 })
        foreach (var row in DonationReceipts.For(data, page).Where(r => r.State == ReceiptState.Ready && r.Gifts.All(g => g.Date <= balanceDate)))
        {
            var receipt = NonprofitDocuments.Draft(row, NonprofitDocuments.NumberFor(setup, setup.NextReceiptNumber++), new DateTime(2026, 4, 7));
            receipt.SentOn = receipt.IssuedOn;
            books.Receipts.Add(receipt);
        }
    }
}
