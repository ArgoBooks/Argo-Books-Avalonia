using ArgoBooks.Core.EInvoicing.Emirati;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>
/// A UAE company's connection to its accredited service provider, which checks each invoice against PINT AE,
/// delivers it over Peppol and reports it to the FTA. Every call is made on the business's own provider account.
/// </summary>
public class UaeEInvoiceSettings : EInvoiceCountrySettings
{
    [JsonPropertyName("provider")]
    public UaeProvider Provider { get; set; } = UaeProvider.ACube;

    /// <summary>The email of the business's own sub-account with the provider; its password is kept with the credentials.</summary>
    [JsonPropertyName("accountEmail")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccountEmail { get; set; }

    /// <summary>How the provider holds the business: reserved, waiting for EmaraTax, or active.</summary>
    [JsonPropertyName("entityStatus")]
    public UaeEntityStatus EntityStatus { get; set; } = UaeEntityStatus.NotAdded;

    /// <summary>The provider's own ID for the business.</summary>
    [JsonPropertyName("entityId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EntityId { get; set; }

    /// <summary>The legal name in English and Arabic as the FTA holds it, which the provider reads back once the business is active.</summary>
    [JsonPropertyName("legalNameEnglish")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalNameEnglish { get; set; }

    [JsonPropertyName("legalNameArabic")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalNameArabic { get; set; }

    /// <summary>The kind of document the business's legal registration is, printed with its number.</summary>
    [JsonPropertyName("registrationType")]
    public UaeRegistrationType RegistrationType { get; set; } = UaeRegistrationType.TradeLicence;

    /// <summary>Who issued the trade licence, such as the Dubai Department of Economy and Tourism.</summary>
    [JsonPropertyName("issuingAuthority")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IssuingAuthority { get; set; }

    /// <summary>The emirate of the business's address, as PINT AE codes it, such as DXB.</summary>
    [JsonPropertyName("emirate")]
    public string Emirate { get; set; } = "DXB";

    /// <summary>Whether revenue is AED 50 million or more, which sets the day the business must start.</summary>
    [JsonPropertyName("size")]
    public UaeBusinessSize Size { get; set; } = UaeBusinessSize.Under50Million;
}
