namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>A Colombian company's DIAN settings: who it is to DIAN, its numbering resolutions and the proveedor tecnológico account that validates its documents.</summary>
public class ColombiaEInvoiceSettings : EInvoiceCountrySettings
{
    // Supplier invoices reach the business by email from each supplier's provider, so nothing is fetched.
    public ColombiaEInvoiceSettings() => FetchIncoming = false;

    /// <summary>The company's name exactly as its RUT gives it, which DIAN checks the NIT against.</summary>
    [JsonPropertyName("legalName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The NIT without its check digit, which the app works out.</summary>
    [JsonPropertyName("nit")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Nit { get; set; }

    /// <summary>The fiscal responsibilities from box 53 of the RUT that invoices carry, such as O-48 or R-99-PN.</summary>
    [JsonPropertyName("responsibilities")]
    public List<string> Responsibilities { get; set; } = [];

    /// <summary>The company's municipality by its DANE code, such as 05001 for Medellín.</summary>
    [JsonPropertyName("municipality")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Municipality { get; set; }

    /// <summary>The proveedor tecnológico the company validates through.</summary>
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "Dataico";

    /// <summary>The account id Dataico gives the company, sent beside its token.</summary>
    [JsonPropertyName("accountId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccountId { get; set; }

    /// <summary>The numbering resolutions DIAN authorised, one per prefix.</summary>
    [JsonPropertyName("resolutions")]
    public List<DianResolution> Resolutions { get; set; } = [];

    /// <summary>The nómina electrónica goes through the same account.</summary>
    [JsonPropertyName("sendsPayroll")]
    public bool SendsPayroll { get; set; } = true;
}

/// <summary>A DIAN numbering resolution (Formato 1876): the prefix and range of numbers the company may use and until when.</summary>
public sealed record DianResolution
{
    [JsonPropertyName("document")]
    public DianResolutionKind Document { get; set; }

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("prefix")]
    public string Prefix { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public long From { get; set; } = 1;

    [JsonPropertyName("to")]
    public long To { get; set; }

    [JsonPropertyName("validFrom")]
    public DateTime ValidFrom { get; set; }

    [JsonPropertyName("validTo")]
    public DateTime ValidTo { get; set; }

    /// <summary>The clave técnica DIAN gives with an invoice range, which the CUFE is worked out with.</summary>
    [JsonPropertyName("technicalKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TechnicalKey { get; set; }

    /// <summary>The number the next document takes, or null until the business says where the range has got to.</summary>
    [JsonPropertyName("next")]
    public long? Next { get; set; }

    /// <summary>Whether the business has checked the resolution in its window, which one read from Dataico needs before its first document goes.</summary>
    [JsonPropertyName("confirmed")]
    public bool Confirmed { get; set; } = true;

    [JsonIgnore]
    public long Left => Math.Max(0, To - (Next ?? From) + 1);

    /// <summary>Whether a document numbered <paramref name="consecutive"/> falls in the range.</summary>
    public bool Holds(long consecutive) => consecutive >= From && consecutive <= To;

    /// <summary>Whether the resolution is in force on a day.</summary>
    public bool ValidOn(DateTime day) => day.Date >= ValidFrom.Date && day.Date <= ValidTo.Date;
}

public enum DianResolutionKind { Invoice, SupportDocument }
