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

    public Dictionary<string, string> AccountsFor(DatevChart chart) => chart == DatevChart.Skr04 ? Skr04Accounts : Skr03Accounts;
}
