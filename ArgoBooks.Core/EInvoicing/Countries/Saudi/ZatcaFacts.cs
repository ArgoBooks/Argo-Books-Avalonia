namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>Which kinds of invoice a unit issues, as its certificate request declares them.</summary>
public enum ZatcaInvoiceTypes
{
    /// <summary>Tax invoices to businesses and simplified invoices to consumers.</summary>
    Both,
    StandardOnly,
    SimplifiedOnly
}

/// <summary>Whether ZATCA clears a document before the buyer gets it, or the business reports it afterwards.</summary>
public enum ZatcaFlow
{
    /// <summary>A tax invoice to a business, cleared by ZATCA before it is shared.</summary>
    Clearance,
    /// <summary>A simplified invoice to a consumer, given straight away and reported within 24 hours.</summary>
    Reporting
}

/// <summary>One of the sample documents ZATCA checks before it issues a production certificate.</summary>
public enum ZatcaCheckDocument
{
    StandardInvoice,
    StandardCreditNote,
    StandardDebitNote,
    SimplifiedInvoice,
    SimplifiedCreditNote,
    SimplifiedDebitNote
}

/// <summary>The answer to one compliance check.</summary>
public class ZatcaComplianceCheck
{
    [JsonPropertyName("document")]
    public ZatcaCheckDocument Document { get; set; }

    [JsonPropertyName("passed")]
    public bool Passed { get; set; }

    [JsonPropertyName("warnings")]
    public int Warnings { get; set; }

    [JsonPropertyName("at")]
    public DateTime At { get; set; }
}

/// <summary>A reason ZATCA accepts for a credit or debit note, printed in Arabic and English.</summary>
public sealed record ZatcaReason(string Key, string English, string Arabic);

/// <summary>One wave of taxpayers ZATCA brings into Phase 2, by revenue subject to VAT.</summary>
public sealed record ZatcaWave(int Number, decimal RevenueOver, DateTime ConnectBy);

/// <summary>The fixed facts of ZATCA's Fatoora Phase 2 that Argo works with.</summary>
public static class ZatcaFacts
{
    public const string PortalUrl = "https://fatoora.zatca.gov.sa/";
    public const string GuideUrl = "https://zatca.gov.sa/en/E-Invoicing/Introduction/Guidelines/Pages/default.aspx";

    /// <summary>ZATCA's form for telling it that invoices couldn't be cleared or reported while its systems or the business's were down.</summary>
    public const string FailureNoticeUrl = "https://zatca.gov.sa/en/E-Invoicing/FailureNotifications/Pages/VerifyTaxpayer.aspx";
    public const string ProductionApi = "https://gw-fatoora.zatca.gov.sa/e-invoicing/core";
    public const string SimulationApi = "https://gw-fatoora.zatca.gov.sa/e-invoicing/simulation";

    /// <summary>The previous hash of a unit's first document: the base64 of the SHA-256 of "0", as the XML implementation standard gives it.</summary>
    public const string FirstPreviousHash = "NWZlY2ViNjZmZmM4NmYzOGQ5NTI3ODZjNmQ2OTZjNzljMmRiYzIzOWRkNGU5MWI0NjcyOWQ3M2EyN2ZiNTdlOQ==";

    public const string TaxInvoiceSubtype = "0100000";
    public const string SimplifiedSubtype = "0200000";

    /// <summary>How long after issue a simplified invoice may be reported.</summary>
    public static readonly TimeSpan ReportWithin = TimeSpan.FromHours(24);

    /// <summary>How long the one-time code from the Fatoora portal lasts.</summary>
    public static readonly TimeSpan CodeLasts = TimeSpan.FromHours(1);

    /// <summary>The unit serial ZATCA asks for: the solution, its version and this installation's own number.</summary>
    public static string UnitSerial(string version, Guid install) => $"1-Argo Books|2-{version}|3-{install:D}";

    /// <summary>The four-digit invoice type the certificate request declares: standard, simplified, and two reserved places.</summary>
    public static string TypeCode(ZatcaInvoiceTypes types) => types switch
    {
        ZatcaInvoiceTypes.StandardOnly => "1000",
        ZatcaInvoiceTypes.SimplifiedOnly => "0100",
        _ => "1100"
    };

    /// <summary>The sample documents ZATCA checks for the kinds of invoice a unit declares.</summary>
    public static IReadOnlyList<ZatcaCheckDocument> ChecksFor(ZatcaInvoiceTypes types) => types switch
    {
        ZatcaInvoiceTypes.StandardOnly => [ZatcaCheckDocument.StandardInvoice, ZatcaCheckDocument.StandardCreditNote, ZatcaCheckDocument.StandardDebitNote],
        ZatcaInvoiceTypes.SimplifiedOnly => [ZatcaCheckDocument.SimplifiedInvoice, ZatcaCheckDocument.SimplifiedCreditNote, ZatcaCheckDocument.SimplifiedDebitNote],
        _ => Enum.GetValues<ZatcaCheckDocument>()
    };

    /// <summary>The five reasons the e-invoicing regulation accepts for a credit or debit note.</summary>
    public static IReadOnlyList<ZatcaReason> Reasons { get; } =
    [
        new("cancelled", "Cancellation or suspension of the supply after it occurred, in whole or in part",
            "تم إلغاء أو وقف التوريد بعد حدوثه أو اعتباره كلياً أو جزئياً"),
        new("changed", "An essential change in the supply that changes the VAT due",
            "وجود تغيير أو تعديل جوهري في طبيعة التوريد بحيث يؤدي الى تغيير الضريبة المستحقة"),
        new("amended", "Amendment of the supply value agreed in advance",
            "تم الاتفاق على تعديل قيمة التوريد مسبقاً"),
        new("returned", "Goods or services returned",
            "عند ترجيع السلع أو الخدمات"),
        new("details", "Change in the seller's or buyer's details",
            "عند التعديل على بيانات المورد أو المشتري")
    ];

    public static ZatcaReason? Reason(string? key) => Reasons.FirstOrDefault(r => r.Key == key);

    /// <summary>The waves announced so far, by revenue subject to VAT in any year from 2022.</summary>
    public static IReadOnlyList<ZatcaWave> Waves { get; } =
    [
        new(20, 1_500_000m, new DateTime(2025, 10, 31)),
        new(21, 1_250_000m, new DateTime(2025, 11, 30)),
        new(22, 1_000_000m, new DateTime(2025, 12, 31)),
        new(23, 750_000m, new DateTime(2026, 3, 31)),
        new(24, 375_000m, new DateTime(2026, 6, 30)),
        new(25, 187_500m, new DateTime(2027, 2, 1))
    ];
}
