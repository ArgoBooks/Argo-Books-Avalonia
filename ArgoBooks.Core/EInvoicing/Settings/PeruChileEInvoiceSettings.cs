using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;

namespace ArgoBooks.Core.EInvoicing.Settings;

public class PeruEInvoiceSettings : EInvoiceCountrySettings
{
    // Nubefact collects no supplier comprobantes; those come from SUNAT's own portal.
    public PeruEInvoiceSettings() => FetchIncoming = false;

    /// <summary>The account's own address at Nubefact, which every call is posted to, such as https://api.nubefact.com/api/v1/{id}.</summary>
    [JsonPropertyName("ruta")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ruta { get; set; }

    /// <summary>The local (place of business) the ruta and token belong to, since Nubefact gives each its own.</summary>
    [JsonPropertyName("localName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalName { get; set; }

    /// <summary>The company's name as SUNAT's RUC register holds it (razón social).</summary>
    [JsonPropertyName("legalName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The income tax regime: RG, RMT, RER or NRUS.</summary>
    [JsonPropertyName("regime")]
    public string Regime { get; set; } = "RMT";

    /// <summary>True for a micro or small business living mainly from restaurants, hotels or lodging, which charges the reduced IGV of Ley 31556 as Ley 32219 extends it, so new sales start with that rate.</summary>
    [JsonPropertyName("hospitalityRate")]
    public bool HospitalityRate { get; set; }

    [JsonPropertyName("series")]
    public List<PeruSeries> Series { get; set; } = [];

    /// <summary>Whether Nubefact emails the comprobante to the customer as soon as SUNAT has it.</summary>
    [JsonPropertyName("emailCustomer")]
    public bool EmailCustomer { get; set; } = true;

    /// <summary>Boletas print as an 80 mm ticket for the till; facturas always print on A4.</summary>
    [JsonPropertyName("boletaTicket")]
    public bool BoletaTicket { get; set; } = true;

    /// <summary>True once the business has named Nubefact as its OSE in SUNAT Operaciones en Línea, which SUNAT needs before it takes a comprobante.</summary>
    [JsonPropertyName("oseRegistered")]
    public bool OseRegistered { get; set; }
}

public class ChileEInvoiceSettings : EInvoiceCountrySettings
{
    // Supplier DTEs come from the SII's registro de compras, which the build reads through SimpleAPI.
    public ChileEInvoiceSettings() => FetchIncoming = false;

    [JsonPropertyName("legalName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The line of business every DTE names the issuer by, up to 80 characters and not abbreviated.</summary>
    [JsonPropertyName("giro")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Giro { get; set; }

    /// <summary>Up to four six-digit activity codes registered with the SII, such as 620200.</summary>
    [JsonPropertyName("actecos")]
    public List<string> Actecos { get; set; } = [];

    [JsonPropertyName("comuna")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Comuna { get; set; }

    /// <summary>The SII office the business belongs to, printed under the red box as "S.I.I. - {unit}".</summary>
    [JsonPropertyName("siiUnit")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SiiUnit { get; set; }

    /// <summary>The number of the resolution that authorises the business as an electronic issuer, 0 while certifying.</summary>
    [JsonPropertyName("resolutionNumber")]
    public int ResolutionNumber { get; set; }

    [JsonPropertyName("resolutionDate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ResolutionDate { get; set; }

    /// <summary>The RUT of the person whose certificado digital signs the DTEs, which every envío names.</summary>
    [JsonPropertyName("signerRut")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SignerRut { get; set; }

    [JsonPropertyName("certificateName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateName { get; set; }

    [JsonPropertyName("certificateValidTo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CertificateValidTo { get; set; }

    /// <summary>The SimpleAPI plan the key is on, as Test connection reads it.</summary>
    [JsonPropertyName("planName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlanName { get; set; }

    [JsonPropertyName("cafs")]
    public List<ChileCaf> Cafs { get; set; } = [];

    /// <summary>Folios left at which Argo warns that a type is running out.</summary>
    [JsonPropertyName("lowFolios")]
    public int LowFolios { get; set; } = 20;
}
