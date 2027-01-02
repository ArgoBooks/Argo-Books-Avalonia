using ArgoBooks.Core.EInvoicing.French;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>
/// A French company's connection to its registered platform (plateforme agréée), which carries its invoices, their statuses,
/// its e-reporting and its address in the national directory. Every call is made on the business's own platform account.
/// </summary>
public class FranceEInvoiceSettings : EInvoiceCountrySettings
{
    [JsonPropertyName("platform")]
    public FrenchPlatform Platform { get; set; } = FrenchPlatform.SuperPdp;

    /// <summary>The client ID of the API application the business made in its platform account; its secret is kept with the credentials.</summary>
    [JsonPropertyName("clientId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClientId { get; set; }

    /// <summary>The company as the platform holds it, which Test connection reads back.</summary>
    [JsonPropertyName("platformCompanyName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlatformCompanyName { get; set; }

    /// <summary>Whether the platform has finished checking the business's identity, which it does before it sends anything.</summary>
    [JsonPropertyName("verification")]
    public FrenchVerification Verification { get; set; }

    /// <summary>The address other businesses' platforms send invoices to, as the national directory holds it, such as 0225:912345675.</summary>
    [JsonPropertyName("receivingAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceivingAddress { get; set; }

    /// <summary>The day the directory started sending the business's invoices to this platform.</summary>
    [JsonPropertyName("receivingSince")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ReceivingSince { get; set; }

    /// <summary>The business's size category, fixed from its last year closed before 2025, which sets the day it must start sending.</summary>
    [JsonPropertyName("size")]
    public FrenchCompanySize Size { get; set; } = FrenchCompanySize.Micro;

    /// <summary>The VAT regime, which sets how often e-reporting goes out.</summary>
    [JsonPropertyName("vatRegime")]
    public FrenchVatRegime VatRegime { get; set; } = FrenchVatRegime.MonthlyReal;

    /// <summary>True when the business opted to pay VAT on its services when invoiced rather than when paid, which prints a mention and ends the paid statuses' tax role.</summary>
    [JsonPropertyName("vatOnDebits")]
    public bool VatOnDebits { get; set; }

    /// <summary>The franchise en base mention printed on every invoice, editable until the tax code's new article is published.</summary>
    [JsonPropertyName("franchiseMention")]
    public string FranchiseMention { get; set; } = FrenchMentions.Franchise;

    /// <summary>The legal form, share capital and RCS or RM registration the commercial code asks every invoice to print, such as "SARL au capital de 8 000 €, RCS Lyon 912 345 675".</summary>
    [JsonPropertyName("legalLine")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalLine { get; set; }

    /// <summary>Whether Argo sends each e-reporting period by itself once it ends, rather than waiting for the business to press Send.</summary>
    [JsonPropertyName("sendReportsAutomatically")]
    public bool SendReportsAutomatically { get; set; } = true;

    /// <summary>Every e-reporting period handed to the platform, with what became of it.</summary>
    [JsonPropertyName("reports")]
    public List<FrenchReportSubmission> Reports { get; set; } = [];

    /// <summary>The last status event read from the platform, where the next poll carries on.</summary>
    [JsonPropertyName("lastEventId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastEventId { get; set; }

    /// <summary>When the status events were last read, which happens every hour while the company is open.</summary>
    [JsonPropertyName("eventsReadAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EventsReadAt { get; set; }

    /// <summary>The platform company and system the two cursors belong to, so a switch to another account starts them over.</summary>
    [JsonPropertyName("cursorsFor")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CursorsFor { get; set; }

    /// <summary>The last supplier invoice fetched from the platform, where the next fetch carries on.</summary>
    [JsonPropertyName("lastIncomingId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastIncomingId { get; set; }

    /// <summary>The VAT regime and débits option the platform was last told, so a change in settings is passed on once.</summary>
    [JsonPropertyName("platformVatRegime")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlatformVatRegime { get; set; }

    /// <summary>True once the platform's own address refused this computer and calls go through its EU proxy.</summary>
    [JsonPropertyName("viaEuProxy")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ViaEuProxy { get; set; }

    /// <summary>The e-reporting periods the owner was already reminded of, by kind and due date, since sales and payments can fall due the same day.</summary>
    [JsonPropertyName("remindedPeriods")]
    public List<string> RemindedPeriods { get; set; } = [];

    /// <summary>When the background work may call the platform again after a failed call; kept only while the company is open.</summary>
    [JsonIgnore]
    public DateTime? RetryAt { get; set; }

    /// <summary>Statuses the platform refused this session, so the background work doesn't send them again and again.</summary>
    [JsonIgnore]
    public HashSet<string> RefusedStatuses { get; set; } = [];
}
