namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>The accredited service providers Argo connects to. Each is used on the business's own account.</summary>
public enum UaeProvider
{
    ACube
}

public enum UaeEntityStatus
{
    NotAdded,
    /// <summary>The provider holds the TIN, waiting for the business to pick it in EmaraTax.</summary>
    Reserved,
    /// <summary>The business picked the provider in EmaraTax and the FTA is confirming it.</summary>
    Pending,
    Active
}

/// <summary>The document behind a legal registration number, as PINT AE codes it (BTAE-15 and BTAE-16).</summary>
public enum UaeRegistrationType
{
    TradeLicence,
    EmiratesId,
    Passport,
    CabinetDecision
}

public enum UaeBusinessSize
{
    Under50Million,
    From50Million
}

/// <summary>A provider Argo connects to and where its pieces are.</summary>
public sealed record UaeProviderInfo(UaeProvider Id, string Name, string LegalName, string SignUpUrl, string DocsUrl, string SandboxApi, string ProductionApi);

/// <summary>One of the eight yes or no facts every UAE invoice carries in BTAE-02, in the order they are written.</summary>
public sealed record UaeTransactionFlag(int Position, string Name, string Help);

/// <summary>A reason PINT AE accepts for a credit note (BTAE-03).</summary>
public sealed record UaeCreditReason(string Code, string Name, bool QuotesInvoice = true);

/// <summary>The fixed facts of UAE e-invoicing that Argo works with.</summary>
public static class UaeFacts
{
    /// <summary>The Peppol scheme of a UAE participant, whose ID is the 10-digit TIN.</summary>
    public const string Scheme = "0235";

    /// <summary>Where an invoice goes when the buyer isn't on the system: reported to the FTA only, with a regular tax invoice for the buyer.</summary>
    public const string NotOnSystem = Scheme + ":" + NotOnSystemId;

    public const string NotOnSystemId = "9900000098";

    /// <summary>Where an export to a buyer who isn't on Peppol goes: reported to the FTA only.</summary>
    public const string ExportNotOnPeppol = "0235:9900000099";

    public const string DeemedSupply = "0235:9900000097";

    public const string CustomizationId = "urn:peppol:pint:billing-1@ae-1";

    /// <summary>The currency every UAE e-invoice reports its VAT in (IBT-006).</summary>
    public const string Currency = "AED";

    public const string MofUrl = "https://mof.gov.ae/en/about-us/initiatives/einvoicing/";
    public const string ProvidersUrl = "https://mof.gov.ae/en/about-us/initiatives/einvoicing/einvoicing-accredited-service-providers-asps/";
    public const string EmaraTaxUrl = "https://eservices.tax.gov.ae/";

    public static IReadOnlyList<UaeProviderInfo> Providers { get; } =
    [
        new(UaeProvider.ACube, "A-Cube", "Platform ACube Technologies LLC", "https://ae.acubeapi.com/", "https://docs.acubeapi.com/documentation/uae/",
            "https://ae-sandbox.api.acubeapi.com", "https://ae.api.acubeapi.com")
    ];

    public static UaeProviderInfo Provider(UaeProvider id) => Providers.First(p => p.Id == id);

    /// <summary>The Peppol ID a TRN's business receives on: scheme 0235 and the TIN, the TRN's first ten digits.</summary>
    public static string? ParticipantId(string? trn) => Tin(trn) is { } tin ? $"{Scheme}:{tin}" : null;

    public static string? Tin(string? trn)
    {
        var digits = new string((trn ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.Length >= 10 ? digits[..10] : null;
    }

    /// <summary>The last day to appoint a provider and the day e-invoicing starts, for the business's size.</summary>
    public static (DateTime AppointBy, DateTime StartsOn) Dates(UaeBusinessSize size) => size == UaeBusinessSize.From50Million
        ? (new DateTime(2026, 10, 30), new DateTime(2027, 1, 1))
        : (new DateTime(2027, 3, 31), new DateTime(2027, 7, 1));

    public static IReadOnlyList<UaeTransactionFlag> Flags { get; } =
    [
        new(1, "Free trade zone", "The supply is within or between designated zones."),
        new(2, "Deemed supply", "Goods or services used for non-business purposes or given away."),
        new(3, "Margin scheme", "Second-hand goods where VAT is due on the margin only."),
        new(4, "Summary invoice", "One invoice for several supplies to the same buyer in a period."),
        new(5, "Continuous supply", "Supplies under one contract billed periodically."),
        new(6, "Disclosed agent billing", "You invoice in your own name on behalf of a named principal."),
        new(7, "Sold through e-commerce", "Needs a delivery address."),
        new(8, "Export", "Needs a delivery address.")
    ];

    /// <summary>The eight flags written as PINT AE's string of 1s and 0s.</summary>
    public static string FlagText(IReadOnlyCollection<int> positions) =>
        new(Enumerable.Range(1, 8).Select(p => positions.Contains(p) ? '1' : '0').ToArray());

    public static IReadOnlyList<UaeCreditReason> CreditReasons { get; } =
    [
        new("DL8.61.1.A", "The supply was cancelled"),
        new("DL8.61.1.B", "The tax treatment changed"),
        new("DL8.61.1.C", "The price was changed"),
        new("DL8.61.1.D", "Goods or services were returned"),
        new("DL8.61.1.E", "The invoice had an error"),
        new("VD", "Volume discount", QuotesInvoice: false)
    ];

    /// <summary>Why a supply is exempt, as PINT AE codes it for category E (Aligned-TaxExemptionCodes).</summary>
    public static IReadOnlyList<UaeCreditReason> ExemptionReasons { get; } =
    [
        new("DL8.46.1", "Financial services"),
        new("DL8.46.2", "Residential buildings"),
        new("DL8.46.3", "Bare land"),
        new("DL8.46.4", "Local passenger transport")
    ];

    /// <summary>The emirates as PINT AE codes them, with their names.</summary>
    public static IReadOnlyList<(string Code, string Name)> Emirates { get; } =
    [
        ("AUH", "Abu Dhabi"), ("DXB", "Dubai"), ("SHJ", "Sharjah"), ("AJM", "Ajman"),
        ("UAQ", "Umm Al Quwain"), ("RAK", "Ras Al Khaimah"), ("FUJ", "Fujairah")
    ];

    public static string EmirateName(string? code) => Emirates.FirstOrDefault(e => e.Code == code).Name ?? code ?? string.Empty;

    public static string RegistrationCode(UaeRegistrationType type) => type switch
    {
        UaeRegistrationType.EmiratesId => "EID",
        UaeRegistrationType.Passport => "PAS",
        UaeRegistrationType.CabinetDecision => "CD",
        _ => "TL"
    };
}
