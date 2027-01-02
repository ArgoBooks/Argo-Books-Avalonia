using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models;

/// <summary>DATEV's two standard charts of accounts a German business books in.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DatevChart
{
    Skr03,
    Skr04
}

/// <summary>How the accountant keeps the books in POHODA, which decides where the file puts the symbol that pairs a payment with its document.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PohodaBooks
{
    TaxRecords,
    DoubleEntry
}

/// <summary>The choices the owner made for the files their accountant's software imports. Only the accounts the owner changed are kept; the rest follow the defaults.</summary>
public sealed class AccountantExportSettings
{
    /// <summary>The GIFI code the owner picked for an account, keyed by the account's key.</summary>
    [JsonPropertyName("gifiCodes")]
    public Dictionary<string, string> GifiCodes { get; set; } = [];

    [JsonPropertyName("datevChart")]
    public DatevChart DatevChart { get; set; } = DatevChart.Skr03;

    /// <summary>The tax adviser's DATEV number (Beraternummer), which the adviser gives the owner.</summary>
    [JsonPropertyName("datevAdviserNumber")]
    public string DatevAdviserNumber { get; set; } = string.Empty;

    /// <summary>The business's client number at the adviser (Mandantennummer).</summary>
    [JsonPropertyName("datevClientNumber")]
    public string DatevClientNumber { get; set; } = string.Empty;

    /// <summary>The SKR 03 account the owner picked for an account, keyed by the account's key.</summary>
    [JsonPropertyName("skr03Accounts")]
    public Dictionary<string, string> Skr03Accounts { get; set; } = [];

    /// <summary>The SKR 04 account the owner picked for an account, keyed by the account's key.</summary>
    [JsonPropertyName("skr04Accounts")]
    public Dictionary<string, string> Skr04Accounts { get; set; } = [];

    [JsonPropertyName("pohodaBooks")]
    public PohodaBooks PohodaBooks { get; set; } = PohodaBooks.TaxRecords;

    /// <summary>The Domínio codes the contador gives the owner, which only the contador's own Domínio knows, or null until the Domínio window first opens.</summary>
    [JsonPropertyName("dominio")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DominioCodes? Dominio { get; set; }

    public Dictionary<string, string> AccountsFor(DatevChart chart) => chart == DatevChart.Skr04 ? Skr04Accounts : Skr03Accounts;
}

/// <summary>The codes a Domínio file refers to, which belong to the contador's Domínio: the espécie and acumuladores of the notes, the CFPS and the accounts' códigos reduzidos.</summary>
public sealed class DominioCodes
{
    /// <summary>The espécie the notes are entered under; Domínio's NFS-e espécie is 39.</summary>
    [JsonPropertyName("species")]
    public string Species { get; set; } = "39";

    /// <summary>The acumulador for a note whose ISS the business pays itself (Domínio tax 3, ISS).</summary>
    [JsonPropertyName("accumulator")]
    public string Accumulator { get; set; } = string.Empty;

    /// <summary>The acumulador for a note whose ISS the customer withheld (Domínio tax 18, ISS Retido).</summary>
    [JsonPropertyName("accumulatorWithheld")]
    public string AccumulatorWithheld { get; set; } = string.Empty;

    /// <summary>The service's fiscal code (CFPS) when the customer is in the business's city, in another city of its state, or in another state.</summary>
    [JsonPropertyName("cfpsSameCity")]
    public string CfpsSameCity { get; set; } = "9101";

    [JsonPropertyName("cfpsOtherCity")]
    public string CfpsOtherCity { get; set; } = "9102";

    [JsonPropertyName("cfpsOtherState")]
    public string CfpsOtherState { get; set; } = "9103";

    [JsonPropertyName("notes")]
    public bool Notes { get; set; } = true;

    [JsonPropertyName("entries")]
    public bool Entries { get; set; } = true;

    /// <summary>The contador's código reduzido for an account, keyed by the account's key.</summary>
    [JsonPropertyName("accounts")]
    public Dictionary<string, string> Accounts { get; set; } = [];
}
