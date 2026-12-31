using System.Text.RegularExpressions;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>A G/L account of a DATEV standard chart, with its official German name.</summary>
public sealed record DatevAccount(string Number, string Name);

/// <summary>The keys of the DATEV accounts the bookings use besides the owner's categories.</summary>
public static class DatevAccountKeys
{
    public const string Bank = "bank";
    public const string StockPurchases = "stock-purchases";
    public const string AssetPurchases = "asset-purchases";
    public const string AssetSales = "asset-sales";
    public const string SalesTaxPayments = "sales-tax-payments";
    public const string Refunds = BookAccountKeys.Refunds;
    public const string BadDebts = BookAccountKeys.BadDebts;
    public const string OwnerContributions = BookAccountKeys.OwnerContributions;
    public const string OwnerDraws = BookAccountKeys.OwnerDraws;
    public const string Loans = BookAccountKeys.Loans;
}

/// <summary>The SKR 03 and SKR 04 accounts the export offers, from DATEV's 2026 charts (Art.-Nr. 11174 and 11175), and the one each account starts on.</summary>
public static class DatevCharts
{
    /// <summary>Accounts with no automatic tax function, so the tax key on each booking alone decides the VAT.</summary>
    private static readonly (string Skr03, string Skr04, string Name)[] Accounts =
    [
        ("1200", "1800", "Bank"),
        ("1000", "1600", "Kasse"),
        ("1360", "1460", "Geldtransit"),
        ("0420", "0650", "Büroeinrichtung"),
        ("0480", "0670", "Geringwertige Wirtschaftsgüter"),
        ("0490", "0690", "Sonstige Betriebs- und Geschäftsausstattung"),
        ("0630", "3150", "Verbindlichkeiten gegenüber Kreditinstituten"),
        ("1700", "3500", "Sonstige Verbindlichkeiten"),
        ("1780", "3820", "Umsatzsteuer-Vorauszahlungen"),
        ("1800", "2100", "Privatentnahmen allgemein"),
        ("1890", "2180", "Privateinlagen"),
        ("8200", "4200", "Erlöse"),
        ("8700", "4700", "Erlösschmälerungen"),
        ("8829", "4849", "Erlöse aus Verkäufen Sachanlagevermögen (bei Buchgewinn)"),
        ("2650", "7100", "Sonstige Zinsen und ähnliche Erträge"),
        ("3200", "5200", "Wareneingang"),
        ("4100", "6000", "Löhne und Gehälter"),
        ("4120", "6020", "Gehälter"),
        ("4130", "6110", "Gesetzliche soziale Aufwendungen"),
        ("4210", "6310", "Miete (unbewegliche Wirtschaftsgüter)"),
        ("4240", "6325", "Gas, Strom, Wasser"),
        ("4250", "6330", "Reinigung"),
        ("4260", "6335", "Instandhaltung betrieblicher Räume"),
        ("4280", "6345", "Sonstige Raumkosten"),
        ("4360", "6400", "Versicherungen"),
        ("4380", "6420", "Beiträge"),
        ("4390", "6430", "Sonstige Abgaben"),
        ("4500", "6500", "Fahrzeugkosten"),
        ("4530", "6530", "Laufende Fahrzeug-Betriebskosten"),
        ("4600", "6600", "Werbekosten"),
        ("4630", "6610", "Geschenke abzugsfähig ohne § 37b EStG"),
        ("4650", "6640", "Bewirtungskosten"),
        ("4660", "6650", "Reisekosten Arbeitnehmer"),
        ("4670", "6670", "Reisekosten Unternehmer"),
        ("4805", "6470", "Reparaturen und Instandhaltungen von Betriebs- und Geschäftsausstattung"),
        ("4806", "6495", "Wartungskosten für Hard- und Software"),
        ("4910", "6800", "Porto"),
        ("4920", "6805", "Telefon"),
        ("4925", "6810", "Internetkosten"),
        ("4930", "6815", "Bürobedarf"),
        ("4940", "6820", "Zeitschriften, Bücher, digitale Medien (Fachliteratur)"),
        ("4945", "6821", "Fortbildungskosten"),
        ("4950", "6825", "Rechts- und Beratungskosten"),
        ("4955", "6830", "Buchführungskosten"),
        ("4970", "6855", "Nebenkosten des Geldverkehrs"),
        ("4980", "6850", "Sonstiger Betriebsbedarf"),
        ("4985", "6845", "Werkzeuge und Kleingeräte"),
        ("4900", "6300", "Sonstige betriebliche Aufwendungen"),
        ("2100", "7300", "Zinsen und ähnliche Aufwendungen"),
        ("2400", "6930", "Forderungsverluste (übliche Höhe)")
    ];

    private static readonly Dictionary<string, string> FixedDefaults = new()
    {
        [DatevAccountKeys.Bank] = "Bank",
        [DatevAccountKeys.StockPurchases] = "Wareneingang",
        [DatevAccountKeys.AssetPurchases] = "Sonstige Betriebs- und Geschäftsausstattung",
        [DatevAccountKeys.AssetSales] = "Erlöse aus Verkäufen Sachanlagevermögen (bei Buchgewinn)",
        [DatevAccountKeys.SalesTaxPayments] = "Umsatzsteuer-Vorauszahlungen",
        [DatevAccountKeys.Refunds] = "Erlösschmälerungen",
        [DatevAccountKeys.BadDebts] = "Forderungsverluste (übliche Höhe)",
        [DatevAccountKeys.OwnerContributions] = "Privateinlagen",
        [DatevAccountKeys.OwnerDraws] = "Privatentnahmen allgemein",
        [DatevAccountKeys.Loans] = "Verbindlichkeiten gegenüber Kreditinstituten"
    };

    // The first rule whose words appear in a category's name gives its account, so the narrower rules come first.
    private static readonly (Regex Words, string Account)[] ExpenseRules =
    [
        (Words("rent|lease|leasing|miete|pacht"), "Miete (unbewegliche Wirtschaftsgüter)"),
        (Words("utilities|utility|electricity|energy|water|heating|strom|gas|wasser|energie|heizung"), "Gas, Strom, Wasser"),
        (Words("cleaning|reinigung"), "Reinigung"),
        (Words("insurance|versicherungen|versicherung"), "Versicherungen"),
        (Words("memberships?|dues|beiträge|beitrag|mitgliedschaft"), "Beiträge"),
        (Words("fuel|gasoline|benzin|diesel|tanken|kraftstoff"), "Laufende Fahrzeug-Betriebskosten"),
        (Words("vehicles?|car|auto|kfz|fahrzeug|fahrzeuge|fahrzeugkosten|mileage"), "Fahrzeugkosten"),
        (Words("advertising|ads|marketing|promotion|werbung|werbekosten"), "Werbekosten"),
        (Words("gifts?|geschenke|geschenk"), "Geschenke abzugsfähig ohne § 37b EStG"),
        (Words("meals?|entertainment|restaurant|bewirtung|bewirtungskosten"), "Bewirtungskosten"),
        (Words("travel|reise|reisen|reisekosten"), "Reisekosten Unternehmer"),
        (Words("software|hosting|saas|computer|wartung"), "Wartungskosten für Hard- und Software"),
        (Words("repairs?|maintenance|reparatur|reparaturen|instandhaltung"), "Reparaturen und Instandhaltungen von Betriebs- und Geschäftsausstattung"),
        (Words("postage|shipping|delivery|courier|porto|versand"), "Porto"),
        (Words("internet"), "Internetkosten"),
        (Words("phone|telephone|mobile|telefon|handy"), "Telefon"),
        (Words("office|stationery|büro|bürobedarf|büromaterial"), "Bürobedarf"),
        (Words("books|magazines|subscriptions?|zeitschriften|bücher|fachliteratur"), "Zeitschriften, Bücher, digitale Medien (Fachliteratur)"),
        (Words("training|courses?|seminars?|fortbildung|weiterbildung|seminar"), "Fortbildungskosten"),
        (Words("accounting|bookkeeping|buchführung|buchhaltung"), "Buchführungskosten"),
        (Words("legal|lawyer|consulting|consultant|beratung|rechtsanwalt|steuerberater|steuerberatung"), "Rechts- und Beratungskosten"),
        (Words("bank|merchant|card fees?|processing|kontoführung|gebühren|geldverkehr"), "Nebenkosten des Geldverkehrs"),
        (Words("interest|zinsen"), "Zinsen und ähnliche Aufwendungen"),
        (Words("tools?|werkzeug|werkzeuge"), "Werkzeuge und Kleingeräte"),
        (Words("salary|salaries|wages?|payroll|lohn|löhne|gehalt|gehälter"), "Gehälter"),
        (Words("supplies|betriebsbedarf"), "Sonstiger Betriebsbedarf")
    ];

    private static readonly (Regex Words, string Account)[] RevenueRules =
    [
        (Words("interest|zinsen|zinserträge"), "Sonstige Zinsen und ähnliche Erträge")
    ];

    public static IReadOnlyList<DatevAccount> AccountsOf(DatevChart chart) =>
        Accounts.Select(a => new DatevAccount(chart == DatevChart.Skr04 ? a.Skr04 : a.Skr03, a.Name)).ToList();

    /// <summary>The chart's name for an account number, or null when the export does not offer it.</summary>
    public static string? NameOf(DatevChart chart, string number) =>
        Accounts.FirstOrDefault(a => (chart == DatevChart.Skr04 ? a.Skr04 : a.Skr03) == number).Name;

    /// <summary>The account a key starts on in <paramref name="chart"/>; a category goes by its name.</summary>
    public static string DefaultFor(DatevChart chart, string key, string name)
    {
        var account = FixedDefaults.GetValueOrDefault(key)
                      ?? (key.StartsWith(BookAccountKeys.RevenuePrefix, StringComparison.Ordinal)
                          ? Match(RevenueRules, name) ?? "Erlöse"
                          : Match(ExpenseRules, name) ?? "Sonstige betriebliche Aufwendungen");
        var row = Accounts.First(a => a.Name == account);
        return chart == DatevChart.Skr04 ? row.Skr04 : row.Skr03;
    }

    /// <summary>Whether a number the owner typed can be a G/L account with the four digits the export declares.</summary>
    public static bool IsValidNumber(string? number) =>
        number is { Length: >= 1 and <= 4 } && number.All(char.IsAsciiDigit) && number.Any(c => c != '0');

    private static string? Match((Regex Words, string Account)[] rules, string name) =>
        rules.FirstOrDefault(r => r.Words.IsMatch(name)).Account;

    private static Regex Words(string alternatives) =>
        new($@"\b({alternatives})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
