using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Codes;

/// <summary>A code from a tax authority's own list, with the label the authority gives it in its language.</summary>
public sealed record EInvoiceCode(string Code, string Label);

/// <summary>The official code lists a tax code's e-invoice codes are picked from, each saved under docs/sources/einvoicing.</summary>
public static class EInvoiceCodeLists
{
    /// <summary>The UNCL 5305 categories the eight countries use, in the order the tax code window offers them.</summary>
    public static IReadOnlyList<string> Categories { get; } =
    [
        EInvoiceVatCategories.Standard, EInvoiceVatCategories.Zero, EInvoiceVatCategories.Exempt, EInvoiceVatCategories.ReverseCharge,
        EInvoiceVatCategories.IntraCommunity, EInvoiceVatCategories.Export, EInvoiceVatCategories.OutOfScope
    ];

    /// <summary>Every UNCL 5305 code EN 16931 accepts (BR-CL-17), including the Spanish and Italian ones the eight countries never use.</summary>
    public static IReadOnlySet<string> AllCategories { get; } = new HashSet<string>(["AE", "L", "M", "E", "S", "Z", "G", "O", "K", "B"]);

    /// <summary>The English name of a category, which the window translates.</summary>
    public static string CategoryName(string category) => category switch
    {
        "S" => "Standard or reduced rate",
        "Z" => "Zero rate",
        "E" => "Exempt",
        "AE" => "Reverse charge",
        "K" => "Goods to an EU business",
        "G" => "Export outside the EU",
        "O" => "Not subject to VAT",
        _ => category
    };

    /// <summary>True for the categories whose breakdown carries an exemption reason; EN 16931 forbids one on S, Z, L and M.</summary>
    public static bool TakesReason(string? category) => category is "E" or "AE" or "K" or "G" or "O";

    /// <summary>The EU VATEX codes (BR-CL-22), in list order.</summary>
    public static IReadOnlyList<string> Vatex { get; } =
    [
        "VATEX-EU-79-C", "VATEX-EU-132", "VATEX-EU-132-1A", "VATEX-EU-132-1B", "VATEX-EU-132-1C", "VATEX-EU-132-1D", "VATEX-EU-132-1E",
        "VATEX-EU-132-1F", "VATEX-EU-132-1G", "VATEX-EU-132-1H", "VATEX-EU-132-1I", "VATEX-EU-132-1J", "VATEX-EU-132-1K", "VATEX-EU-132-1L",
        "VATEX-EU-132-1M", "VATEX-EU-132-1N", "VATEX-EU-132-1O", "VATEX-EU-132-1P", "VATEX-EU-132-1Q", "VATEX-EU-135-1", "VATEX-EU-143",
        "VATEX-EU-143-1A", "VATEX-EU-143-1B", "VATEX-EU-143-1C", "VATEX-EU-143-1D", "VATEX-EU-143-1E", "VATEX-EU-143-1F", "VATEX-EU-143-1FA",
        "VATEX-EU-143-1G", "VATEX-EU-143-1H", "VATEX-EU-143-1I", "VATEX-EU-143-1J", "VATEX-EU-143-1K", "VATEX-EU-143-1L", "VATEX-EU-144",
        "VATEX-EU-146-1E", "VATEX-EU-159", "VATEX-EU-309", "VATEX-EU-148", "VATEX-EU-148-A", "VATEX-EU-148-B", "VATEX-EU-148-C",
        "VATEX-EU-148-D", "VATEX-EU-148-E", "VATEX-EU-148-F", "VATEX-EU-148-G", "VATEX-EU-151", "VATEX-EU-151-1A", "VATEX-EU-151-1AA",
        "VATEX-EU-151-1B", "VATEX-EU-151-1C", "VATEX-EU-151-1D", "VATEX-EU-151-1E", "VATEX-EU-153", "VATEX-EU-G", "VATEX-EU-O",
        "VATEX-EU-IC", "VATEX-EU-AE", "VATEX-EU-D", "VATEX-EU-F", "VATEX-EU-I", "VATEX-EU-J"
    ];

    private static readonly HashSet<string> VatexSet = new(Vatex, StringComparer.OrdinalIgnoreCase);

    public static bool IsVatex(string? code) => code != null && VatexSet.Contains(code);

    /// <summary>The VATEX codes that fit a category: the exemption articles for E, and the one code each other category has.</summary>
    public static IReadOnlyList<string> VatexFor(string? category) => category switch
    {
        "E" => Vatex.Where(code => code is not ("VATEX-EU-G" or "VATEX-EU-O" or "VATEX-EU-IC" or "VATEX-EU-AE")).ToList(),
        "AE" => ["VATEX-EU-AE"],
        "K" => ["VATEX-EU-IC"],
        "G" => ["VATEX-EU-G"],
        "O" => ["VATEX-EU-O"],
        _ => []
    };

    /// <summary>The Directive 2006/112/EC article a VATEX code cites, written as 132(1)(b), or null for a code named after a kind of supply.</summary>
    public static string? VatexArticle(string code)
    {
        const string prefix = "VATEX-EU-";
        if (!code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || code.Length <= prefix.Length || !char.IsDigit(code[prefix.Length]))
            return null;

        string[] pieces = code[prefix.Length..].Split('-');
        string article = pieces[0];
        if (pieces.Length == 1)
            return article;

        string rest = pieces[1];
        int digits = rest.TakeWhile(char.IsDigit).Count();
        string paragraph = digits > 0 ? $"({rest[..digits]})" : string.Empty;
        string point = rest.Length > digits ? $"({rest[digits..].ToLowerInvariant()})" : string.Empty;
        return article + paragraph + point;
    }

    /// <summary>The English name of a VATEX code that names a kind of supply rather than an article, which the window translates.</summary>
    public static string VatexName(string code) => code.ToUpperInvariant() switch
    {
        "VATEX-EU-AE" => "Reverse charge",
        "VATEX-EU-IC" => "Supply of goods to a business in another EU country",
        "VATEX-EU-G" => "Export outside the EU",
        "VATEX-EU-O" => "Not subject to VAT",
        "VATEX-EU-D" => "Second-hand means of transport from another EU country",
        "VATEX-EU-F" => "Second-hand goods from another EU country",
        "VATEX-EU-I" => "Works of art from another EU country",
        "VATEX-EU-J" => "Collectors' items and antiques from another EU country",
        _ => code
    };

    /// <summary>The VATEX code a category always takes, or null when the business picks one (E) or there is none (S, Z).</summary>
    public static string? VatexOf(string? category) => category is "AE" or "K" or "G" or "O" ? VatexFor(category)[0] : null;

    /// <summary>KSeF FA(3) P_12 (type TStawkaPodatku), with the Ministry of Finance's labels.</summary>
    public static IReadOnlyList<EInvoiceCode> KsefRates { get; } =
    [
        new("23", "23%"), new("22", "22%"), new("8", "8%"), new("7", "7%"), new("5", "5%"), new("4", "4%"), new("3", "3%"),
        new("0 KR", "Stawka 0% w kraju (z wyłączeniem WDT i eksportu)"),
        new("0 WDT", "Stawka 0% przy wewnątrzwspólnotowej dostawie towarów"),
        new("0 EX", "Stawka 0% przy eksporcie towarów"),
        new("zw", "Zwolnione od podatku"),
        new("oo", "Odwrotne obciążenie"),
        new("np I", "Niepodlegające opodatkowaniu: dostawy towarów i usługi poza terytorium kraju"),
        new("np II", "Niepodlegające opodatkowaniu: usługi z art. 100 ust. 1 pkt 4 ustawy")
    ];

    /// <summary>NAV Online Számla 3.0 vatRate choices, with the case after a colon, and NAV's labels.</summary>
    public static IReadOnlyList<EInvoiceCode> NavCases { get; } =
    [
        new("percentage", "Áfakulcs (vatPercentage)"),
        new("vatExemption:AAM", "Alanyi adómentes"),
        new("vatExemption:TAM", "Tárgyi adómentes (közérdekű vagy speciális jellegű tevékenység)"),
        new("vatExemption:KBAET", "Adómentes Közösségen belüli termékértékesítés, új közlekedési eszköz nélkül"),
        new("vatExemption:KBAUK", "Adómentes Közösségen belüli új közlekedési eszköz értékesítés"),
        new("vatExemption:EAM", "Adómentes termékexport harmadik országba"),
        new("vatExemption:NAM", "Egyéb nemzetközi ügyletekhez kapcsolódó adómentesség"),
        new("vatOutOfScope:ATK", "Áfa tárgyi hatályán kívül"),
        new("vatOutOfScope:EUFAD37", "Áfa tv. 37. §-a alapján másik tagállamban teljesített, fordítottan adózó ügylet"),
        new("vatOutOfScope:EUFADE", "Másik tagállamban teljesített, nem az Áfa tv. 37. §-a alá tartozó, fordítottan adózó ügylet"),
        new("vatOutOfScope:EUE", "Másik tagállamban teljesített, nem fordítottan adózó ügylet"),
        new("vatOutOfScope:HO", "Harmadik országban teljesített ügylet"),
        new("vatDomesticReverseCharge", "Belföldi fordított adózás (Áfa tv. 142. §)"),
        new("noVatCharge", "Nincs felszámított áfa a 17. § alapján")
    ];

    /// <summary>FatturaPA Natura (NaturaType), without the bare N2, N3 and N6, which SdI refuses (error 00445).</summary>
    public static IReadOnlyList<EInvoiceCode> ItalyNatura { get; } =
    [
        new("N1", "Escluse ex art. 29 del D.Lgs. 10/2026"),
        new("N2.1", "Non soggette ad IVA (art. 2, 15, 17-20 e 22 del D.Lgs. 10/2026)"),
        new("N2.2", "Non soggette, altri casi"),
        new("N3.1", "Non imponibili, esportazioni"),
        new("N3.2", "Non imponibili, cessioni intraunionali"),
        new("N3.3", "Non imponibili, cessioni verso San Marino"),
        new("N3.4", "Non imponibili, operazioni assimilate alle cessioni all'esportazione"),
        new("N3.5", "Non imponibili, a seguito di dichiarazioni d'intento"),
        new("N3.6", "Non imponibili, altre operazioni che non concorrono alla formazione del plafond"),
        new("N4", "Esenti"),
        new("N5", "Regime del margine, IVA non esposta in fattura"),
        new("N6.1", "Inversione contabile, cessione di rottami e altri materiali di recupero"),
        new("N6.2", "Inversione contabile, cessione di oro e argento"),
        new("N6.3", "Inversione contabile, subappalto nel settore edile"),
        new("N6.4", "Inversione contabile, cessione di fabbricati"),
        new("N6.5", "Inversione contabile, cessione di telefoni cellulari"),
        new("N6.6", "Inversione contabile, cessione di prodotti elettronici"),
        new("N6.7", "Inversione contabile, prestazioni comparto edile e settori connessi"),
        new("N6.8", "Inversione contabile, operazioni settore energetico"),
        new("N6.9", "Inversione contabile, altri casi"),
        new("N7", "IVA assolta in altro Stato UE (OSS e IOSS)")
    ];

    /// <summary>myDATA vatCategory (VatType 1 to 10), with AADE's labels.</summary>
    public static IReadOnlyList<EInvoiceCode> MyDataVatCategories { get; } =
    [
        new("1", "ΦΠΑ συντελεστής 24%"), new("2", "ΦΠΑ συντελεστής 13%"), new("3", "ΦΠΑ συντελεστής 6%"), new("4", "ΦΠΑ συντελεστής 17%"),
        new("5", "ΦΠΑ συντελεστής 9%"), new("6", "ΦΠΑ συντελεστής 4%"), new("7", "Άνευ Φ.Π.Α. 0%"),
        new("8", "Εγγραφές χωρίς ΦΠΑ (πχ Μισθοδοσία, Αποσβέσεις)"),
        new("9", "ΦΠΑ συντελεστής 3% (αρ.31 ν.5057/2023)"), new("10", "ΦΠΑ συντελεστής 4% (αρ.31 ν.5057/2023)")
    ];

    /// <summary>The rate each myDATA rate category stands for; 7 and 8 carry no rate.</summary>
    public static decimal? MyDataRate(int category) => category switch
    {
        1 => 24m, 2 => 13m, 3 => 6m, 4 => 17m, 5 => 9m, 6 => 4m, 9 => 3m, 10 => 4m,
        _ => null
    };

    /// <summary>myDATA vatExemptionCategory (VatExemptionType 1 to 31), with AADE's labels.</summary>
    public static IReadOnlyList<EInvoiceCode> MyDataExemptions { get; } =
    [
        new("1", "Χωρίς ΦΠΑ - άρθρο 2 και 3 του Κώδικα ΦΠΑ"), new("2", "Χωρίς ΦΠΑ - άρθρο 5 του Κώδικα ΦΠΑ"),
        new("3", "Χωρίς ΦΠΑ - άρθρο 17 του Κώδικα ΦΠΑ"), new("4", "Χωρίς ΦΠΑ - άρθρο 18 του Κώδικα ΦΠΑ"),
        new("5", "Χωρίς ΦΠΑ - άρθρο 21 του Κώδικα ΦΠΑ"), new("6", "Χωρίς ΦΠΑ - άρθρο 24 του Κώδικα ΦΠΑ"),
        new("7", "Χωρίς ΦΠΑ - άρθρο 27 του Κώδικα ΦΠΑ"), new("8", "Χωρίς ΦΠΑ - άρθρο 29 του Κώδικα ΦΠΑ"),
        new("9", "Χωρίς ΦΠΑ - άρθρο 30 του Κώδικα ΦΠΑ"), new("10", "Χωρίς ΦΠΑ - άρθρο 31 του Κώδικα ΦΠΑ"),
        new("11", "Χωρίς ΦΠΑ - άρθρο 32 του Κώδικα ΦΠΑ"),
        new("12", "Χωρίς ΦΠΑ - άρθρο 32 του Κώδικα ΦΠΑ - Πλοία Ανοικτής Θαλάσσης"),
        new("13", "Χωρίς ΦΠΑ - άρθρο 32.1.γ. του Κώδικα ΦΠΑ - Πλοία Ανοικτής Θαλάσσης"),
        new("14", "Χωρίς ΦΠΑ - άρθρο 33 του Κώδικα ΦΠΑ"), new("15", "Χωρίς ΦΠΑ - άρθρο 44 του Κώδικα ΦΠΑ"),
        new("16", "Χωρίς ΦΠΑ - άρθρο 45 του Κώδικα ΦΠΑ"), new("17", "Χωρίς ΦΠΑ - άρθρο 47 του Κώδικα ΦΠΑ"),
        new("18", "Χωρίς ΦΠΑ - άρθρο 48 του Κώδικα ΦΠΑ"), new("19", "Χωρίς ΦΠΑ - άρθρο 54 του Κώδικα ΦΠΑ"),
        new("20", "ΦΠΑ εμπεριεχόμενος - άρθρο 50 του Κώδικα ΦΠΑ"), new("21", "ΦΠΑ εμπεριεχόμενος - άρθρο 51 του Κώδικα ΦΠΑ"),
        new("22", "ΦΠΑ εμπεριεχόμενος - άρθρο 52 του Κώδικα ΦΠΑ"), new("23", "ΦΠΑ εμπεριεχόμενος - άρθρο 53 του Κώδικα ΦΠΑ"),
        new("24", "Χωρίς ΦΠΑ - άρθρο 8 του Κώδικα ΦΠΑ"), new("25", "Χωρίς ΦΠΑ - ΠΟΛ.1029/1995"), new("26", "Χωρίς ΦΠΑ - ΠΟΛ.1167/2015"),
        new("27", "Λοιπές Εξαιρέσεις ΦΠΑ"),
        new("28", "Χωρίς ΦΠΑ - άρθρο 29 περ. β' παρ.1 του Κώδικα ΦΠΑ (Tax Free)"),
        new("29", "Χωρίς ΦΠΑ - άρθρο 56 του Κώδικα ΦΠΑ (OSS μη ενωσιακό καθεστώς)"),
        new("30", "Χωρίς ΦΠΑ - άρθρο 57 του Κώδικα ΦΠΑ (OSS ενωσιακό καθεστώς)"),
        new("31", "Χωρίς ΦΠΑ - άρθρο 58 του Κώδικα ΦΠΑ (IOSS)")
    ];

    /// <summary>HR-CIUS tax category names (HR-BT-12, table HR-TB-2), with the Tax Administration's labels.</summary>
    public static IReadOnlyList<EInvoiceCode> CroatianCategories { get; } =
    [
        new("HR:PDV25", "Standardna stopa PDV-a 25 %"), new("HR:PDV13", "Reducirana stopa PDV-a 13 %"),
        new("HR:PDV5", "Reducirana stopa PDV-a 5 %"), new("HR:Z", "Nulta stopa PDV-a"), new("HR:K", "Isporuka unutar EU"),
        new("HR:G", "Izvoz"), new("HR:AE", "Prijenos porezne obveze"), new("HR:E", "Oslobođen PDV-a"),
        new("HR:POVNAK", "Povratna naknada"), new("HR:PP", "Posebni porez na potrošnju u ugostiteljstvu"),
        new("HR:PPMV", "Posebni porez na motorna vozila"), new("HR:O", "Nije predmet oporezivanja PDV-om"),
        new("HR:N", "Nije predmet oporezivanja PDV-om (na računu s oporezivim stavkama)")
    ];

    /// <summary>The SAT's c_ObjetoImp up to 04, with its labels; 05 to 08 need IEPS or the PODEBI credit, which Argo's tax codes don't carry.</summary>
    public static IReadOnlyList<EInvoiceCode> MexicoObjetoImp { get; } =
    [
        new("01", "No objeto de impuesto"), new("02", "Sí objeto de impuesto"),
        new("03", "Sí objeto del impuesto y no obligado al desglose"), new("04", "Sí objeto del impuesto y no causa impuesto")
    ];

    /// <summary>The electronic address schemes (CEF EAS, BR-CL-25) a business in the eight countries most often uses.</summary>
    public static IReadOnlyList<string> AddressSchemes =>
        EInvoicingRelease.Singapore ? SchemesWithSingapore : SchemesWithoutSingapore;

    private static readonly string[] SchemesWithSingapore =
        ["EM", "0088", "0195", "0204", "0201", "0211", "0245", "9910", "9930", "9933", "9934", "9945", "9947", "9950"];

    private static readonly string[] SchemesWithoutSingapore = SchemesWithSingapore.Where(s => s != "0195").ToArray();

    /// <summary>What an electronic address scheme is, in English for the translator.</summary>
    public static string AddressSchemeName(string scheme) => scheme switch
    {
        "EM" => "Email address",
        "0088" => "Global Location Number (GLN)",
        "0195" => "Singapore UEN",
        "0204" => "Leitweg-ID (German public sector)",
        "0201" => "Italian public administration office code (IPA)",
        "0211" => "Italian VAT number (partita IVA)",
        "0245" => "Slovak tax number (DIČ)",
        "9910" => "Hungarian VAT number",
        "9930" => "German VAT number",
        "9933" => "Greek VAT number",
        "9934" => "Croatian VAT number",
        "9945" => "Polish VAT number",
        "9947" => "Romanian VAT number",
        "9950" => "Slovak VAT number",
        _ => scheme
    };

    /// <summary>Romania's counties as ISO 3166-2:RO codes, which CIUS-RO rule BR-RO-110 asks for, with their Romanian names.</summary>
    public static IReadOnlyList<EInvoiceCode> RomanianCounties { get; } =
    [
        new("RO-AB", "Alba"), new("RO-AR", "Arad"), new("RO-AG", "Argeș"), new("RO-BC", "Bacău"), new("RO-BH", "Bihor"),
        new("RO-BN", "Bistrița-Năsăud"), new("RO-BT", "Botoșani"), new("RO-BR", "Brăila"), new("RO-BV", "Brașov"), new("RO-B", "București"),
        new("RO-BZ", "Buzău"), new("RO-CL", "Călărași"), new("RO-CS", "Caraș-Severin"), new("RO-CJ", "Cluj"), new("RO-CT", "Constanța"),
        new("RO-CV", "Covasna"), new("RO-DB", "Dâmbovița"), new("RO-DJ", "Dolj"), new("RO-GL", "Galați"), new("RO-GR", "Giurgiu"),
        new("RO-GJ", "Gorj"), new("RO-HR", "Harghita"), new("RO-HD", "Hunedoara"), new("RO-IL", "Ialomița"), new("RO-IS", "Iași"),
        new("RO-IF", "Ilfov"), new("RO-MM", "Maramureș"), new("RO-MH", "Mehedinți"), new("RO-MS", "Mureș"), new("RO-NT", "Neamț"),
        new("RO-OT", "Olt"), new("RO-PH", "Prahova"), new("RO-SJ", "Sălaj"), new("RO-SM", "Satu Mare"), new("RO-SB", "Sibiu"),
        new("RO-SV", "Suceava"), new("RO-TR", "Teleorman"), new("RO-TM", "Timiș"), new("RO-TL", "Tulcea"), new("RO-VL", "Vâlcea"),
        new("RO-VS", "Vaslui"), new("RO-VN", "Vrancea")
    ];

    /// <summary>The one country code list a country's tax codes carry, or null for the countries that go by the EN 16931 codes alone.</summary>
    public static IReadOnlyList<EInvoiceCode>? CountryCodes(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => KsefRates,
        EInvoiceCountry.Hungary => NavCases,
        EInvoiceCountry.Italy => ItalyNatura,
        EInvoiceCountry.Greece => MyDataVatCategories,
        EInvoiceCountry.Croatia => CroatianCategories,
        EInvoiceCountry.Mexico => MexicoObjetoImp,
        _ => null
    };

    /// <summary>True when the code is on the list.</summary>
    public static bool Contains(IReadOnlyList<EInvoiceCode> list, string? code) => code != null && list.Any(c => c.Code == code);
}
