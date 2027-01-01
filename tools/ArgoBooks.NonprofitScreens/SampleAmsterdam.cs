using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.NonprofitScreens;

/// <summary>
/// Stichting Buurtkeuken De Pijp, a small ANBI in Amsterdam on the fallback rules, whose 2026 income of €91,432.50
/// against €91,176 of expenses leaves €256.50, with a winter meals fund, a kitchen equipment fund and a legacy fund.
/// </summary>
internal static class SampleAmsterdam
{
    public const string Name = "Stichting Buurtkeuken De Pijp";
    public const string Signatory = "Femke van Leeuwen";

    public static readonly Sample Organization = new(Name, Fill, Signatory);

    private static readonly string[] FirstNames =
    [
        "Jeroen", "Sanne", "Bram", "Femke", "Daan", "Lotte", "Thijs", "Maaike", "Ruben", "Eva", "Joost", "Ingrid", "Pieter", "Noor", "Sem",
        "Fleur", "Willem", "Iris", "Kees", "Yasmina", "Mohamed", "Fatma", "Emre", "Priya", "Tomasz", "Agnieszka", "Lucas", "Julia", "Hanneke",
        "Marloes", "Wouter", "Sophie", "Stijn", "Anouk", "Gijs", "Esther", "Rachid", "Nadia", "Koen", "Merel"
    ];

    private static readonly string[] LastNames =
    [
        "Jansen", "de Jong", "Bakker", "Visser", "Smit", "Meijer", "Mulder", "de Boer", "Bos", "Vos", "Peters", "Hendriks", "Dekker",
        "Brouwer", "de Wit", "Dijkstra", "Smits", "de Graaf", "van der Meer", "Kok", "Jacobs", "Vermeulen", "van den Berg", "Yilmaz",
        "El Amrani", "Bouzid", "Kowalski", "Verhoeven", "Koster", "Prins", "Huisman", "Kuipers", "Veenstra", "Postma", "Schouten"
    ];

    private static readonly string[] Streets =
    [
        "Albert Cuypstraat", "Ferdinand Bolstraat", "Gerard Doustraat", "Eerste van der Helststraat", "Govert Flinckstraat", "Van Woustraat",
        "Ceintuurbaan", "Tweede Jan Steenstraat", "Frans Halsstraat", "Saenredamstraat", "Quellijnstraat", "Daniël Stalpertstraat",
        "Sarphatipark", "Lutmastraat", "Tweede Van der Helststraat", "Cornelis Troostplein"
    ];

    /// <summary>A donor who gives every month and once at Christmas, whose receipt the screens print.</summary>
    public static Customer MonthlyDonor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.Charity;
        company.Country = "Netherlands";
        company.ProvinceState = string.Empty;
        company.City = "Amsterdam";
        company.Address = "Tweede Jan Steenstraat 38";
        company.PostalCode = "1073 VN";
        company.Email = "info@buurtkeukendepijp.nl";
        company.Phone = "020 555 0134";
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        var book = new SampleBook(data, "EUR");
        var people = new SamplePeople(1073, FirstNames, LastNames);
        foreach (var named in new[] { "Annelies M. de Vries", "Femke van Leeuwen" })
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
        NewFund("General fund", FundKind.Unrestricted, 21_340m, "Weekday meals, rent and the kitchen coordinator.");
        var winter = NewFund("Winter meals", FundKind.Restricted, 1_150m, "Extra evening meals from November to February.");
        var kitchen = NewFund("Kitchen equipment", FundKind.Restricted, 4_800m, "A new range, dishwasher and cold store.");
        var legacy = NewFund("Legacy fund", FundKind.Endowment, 25_000m, "A bequest kept for good. Its interest stays in the fund.");

        var donations = book.Category(CategoryType.Revenue, "Donations", "💝");
        var subsidy = book.Category(CategoryType.Revenue, "Municipal subsidy", "🏛️");
        var grants = book.Category(CategoryType.Revenue, "Grants from funds", "📜");
        var contributions = book.Category(CategoryType.Revenue, "Meal contributions", "🍲");
        var interest = book.Category(CategoryType.Revenue, "Interest", "📈");

        var food = book.Category(CategoryType.Expense, "Food and groceries", "🥕");
        var rent = book.Category(CategoryType.Expense, "Rent", "🏠");
        var utilities = book.Category(CategoryType.Expense, "Gas, water and electricity", "💡");
        var staff = book.Category(CategoryType.Expense, "Kitchen coordinator", "👩‍🍳");
        var equipment = book.Category(CategoryType.Expense, "Kitchen equipment", "🍳");
        var volunteers = book.Category(CategoryType.Expense, "Volunteer expenses", "🤝");
        var admin = book.Category(CategoryType.Expense, "Administration and bank costs", "🖇️");

        Customer Person(string? name = null)
        {
            name ??= people.Name();
            var street = $"{people.Pick(Streets)} {1 + people.Next(180)}";
            var zip = $"{people.Pick(new[] { "1072", "1073", "1074" })} {(char)('A' + people.Next(20))}{(char)('A' + people.Next(20))}";
            var email = people.Next(10) < 8 ? people.Email(name, people.Pick(new[] { "amstelpost.nl", "pijpmail.nl", "grachtnet.nl" })) : string.Empty;
            return book.Customer(name, street, "Amsterdam", string.Empty, zip, "Netherlands", email);
        }

        // Donations to the general fund: €38,450.
        MonthlyDonor = Person("Annelies M. de Vries");
        for (var month = 1; month <= 12; month++)
            book.Revenue(new DateTime(2026, month, 5), donations, 15m, "Monthly gift", MonthlyDonor, gift: new DonationGift());
        book.Revenue(new DateTime(2026, 12, 19), donations, 50m, "Christmas gift", MonthlyDonor, gift: new DonationGift());
        var donors = new List<Customer> { MonthlyDonor };
        var left = 38_450m - 230m;
        decimal[] sizes = [10, 20, 25, 25, 35, 50, 50, 75, 100, 150, 250];
        while (left > 2_000m)
        {
            var donor = Person();
            donors.Add(donor);
            for (var i = people.Next(100) < 65 ? 1 : 2; i > 0; i--)
            {
                var amount = people.Pick(sizes);
                book.Revenue(people.GivingDay(2026), donations, amount, "Donation", donor, gift: new DonationGift());
                left -= amount;
            }
        }
        book.Revenue(new DateTime(2026, 12, 22), donations, left, "Year-end gift", Person(), gift: new DonationGift());

        // Gifts for the winter meals: €6,200.
        var forWinter = 6_200m;
        while (forWinter > 0)
        {
            var amount = forWinter <= 150m ? forWinter : people.Pick(new[] { 20m, 25m, 50m, 50m, 100m, 150m });
            book.Revenue(new DateTime(2026, 11, 1).AddDays(people.Next(55)), donations, amount, "Winter meals appeal", people.Pick(donors[1..]), winter,
                gift: new DonationGift());
            forWinter -= amount;
        }

        var city = book.Customer("Gemeente Amsterdam, stadsdeel Zuid", "President Kennedylaan 923", "Amsterdam", string.Empty, "1079 MZ", "Netherlands");
        var fund = book.Customer("Stichting Amstelhart Fonds", "Keizersgracht 212", "Amsterdam", string.Empty, "1016 DZ", "Netherlands");
        var bank = book.Customer("Amstel Spaarbank", "Rokin 75", "Amsterdam", string.Empty, "1012 KL", "Netherlands");
        foreach (var quarter in new[] { 1, 4, 7, 10 })
            book.Revenue(new DateTime(2026, quarter, 15), subsidy, 6_000m, "Neighbourhood subsidy, quarterly payment", city);
        book.Revenue(new DateTime(2026, 3, 2), grants, 12_500m, "Grant for the kitchen renovation", fund, kitchen);
        foreach (var (amount, month) in SampleBook.Split(9_870m, 12, 71).Select((amount, i) => (amount, i + 1)))
            book.Revenue(new DateTime(2026, month, DateTime.DaysInMonth(2026, month)), contributions, amount, "Guests' meal contributions, €3.50 a meal (batch)",
                method: PaymentMethod.Cash);
        book.Revenue(new DateTime(2026, 12, 31), interest, 412.50m, "Interest on the legacy fund savings account", bank, legacy);

        var market = book.Supplier("Groothandel De Kroon", "Amsterdam", string.Empty, "Netherlands");
        var landlord = book.Supplier("Woningstichting Amstelkwartier", "Amsterdam", string.Empty, "Netherlands");
        var energy = book.Supplier("Stadsenergie Amsterdam", "Amsterdam", string.Empty, "Netherlands");
        var kitchens = book.Supplier("Horeca Keukens Noord", "Zaandam", string.Empty, "Netherlands");
        string Month(DateTime d) => d.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
        book.Expenses(28_900m, 24, new DateTime(2026, 1, 6), new DateTime(2026, 12, 21), food, d => $"Groceries, {Month(d)}", market, seed: 72);
        book.Expenses(2_140m, 4, new DateTime(2026, 1, 8), new DateTime(2026, 2, 26), food, _ => "Winter meals, groceries", market, winter, seed: 73);
        book.Expenses(14_400m, 12, new DateTime(2026, 1, 1), new DateTime(2026, 12, 1), rent, d => $"Rent, {Month(d)}", landlord, seed: 74);
        book.Expenses(4_236m, 12, new DateTime(2026, 1, 20), new DateTime(2026, 12, 20), utilities, d => $"Energy and water, {Month(d)}", energy, seed: 75);
        book.Expenses(22_000m, 12, new DateTime(2026, 1, 25), new DateTime(2026, 12, 23), staff, d => $"Kitchen coordinator, {Month(d)}", seed: 76);
        book.Expenses(11_980m, 3, new DateTime(2026, 4, 14), new DateTime(2026, 6, 30), equipment, _ => "Range, dishwasher and cold store", kitchens, kitchen, seed: 77);
        book.Expenses(2_150m, 6, new DateTime(2026, 2, 27), new DateTime(2026, 12, 18), volunteers, _ => "Volunteer travel and thank-you evening", seed: 78);
        book.Expenses(1_870m, 12, new DateTime(2026, 1, 31), new DateTime(2026, 12, 31), admin, d => $"Bank costs and bookkeeping, {Month(d)}", seed: 79);
        book.Expenses(3_500m, 5, new DateTime(2026, 11, 13), new DateTime(2026, 12, 30), food, _ => "Winter meals, groceries", market, winter, seed: 80);

        company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "852417305",
            NameOnFile = Name,
            AddressOnFile = "Tweede Jan Steenstraat 38\n1073 VN Amsterdam",
            SignatoryName = Signatory,
            SignatoryTitle = "Treasurer",
            SignatureFileName = Sample.SignatureFile,
            ReceiptPrefix = "2026-",
            NextReceiptNumber = 1,
            Functions =
            [
                new ExpenseFunctionSplit { CategoryId = food.Id },
                new ExpenseFunctionSplit { CategoryId = rent.Id, ProgramPercent = 90, ManagementPercent = 10 },
                new ExpenseFunctionSplit { CategoryId = utilities.Id, ProgramPercent = 90, ManagementPercent = 10 },
                new ExpenseFunctionSplit { CategoryId = staff.Id, ProgramPercent = 80, ManagementPercent = 15, FundraisingPercent = 5 },
                new ExpenseFunctionSplit { CategoryId = equipment.Id },
                new ExpenseFunctionSplit { CategoryId = volunteers.Id },
                new ExpenseFunctionSplit { CategoryId = admin.Id, ProgramPercent = 0, ManagementPercent = 100 }
            ]
        };
        book.Renumber();
    }
}
