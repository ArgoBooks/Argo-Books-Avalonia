using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Entities;

/// <summary>The business-use shares the user entered for one tax year.</summary>
public class TaxSummaryYear
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("vehiclePercent")]
    public decimal VehiclePercent { get; set; }

    [JsonPropertyName("homePercent")]
    public decimal HomePercent { get; set; }

    [JsonPropertyName("homeSquareFeet")]
    public decimal HomeSquareFeet { get; set; }

    [JsonPropertyName("businessSquareFeet")]
    public decimal BusinessSquareFeet { get; set; }

    /// <summary>Whether the year claims business miles at the tax authority's rate in place of actual vehicle costs.</summary>
    [JsonPropertyName("useStandardMileageRate")]
    public bool UseStandardMileageRate { get; set; }

    /// <summary>For India, whether the owner declares the presumptive share of turnover as profit, or null to use it whenever the business may.</summary>
    [JsonPropertyName("indiaPresumptive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IndiaPresumptive { get; set; }

    /// <summary>For India, whether the tax is worked out under the old regime rather than the new one.</summary>
    [JsonPropertyName("indiaOldRegime")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IndiaOldRegime { get; set; }

    /// <summary>For India, the year's depreciation from the income tax depreciation schedule, which uses the Act's rates rather than the books'.</summary>
    [JsonPropertyName("indiaDepreciation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? IndiaDepreciation { get; set; }

    /// <summary>For India, the cash in hand at the year's end, which the books hold together with the bank balances.</summary>
    [JsonPropertyName("indiaCashInHand")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? IndiaCashInHand { get; set; }

    /// <summary>For India, the TDS and TCS customers took from the business's sales, which count towards its tax.</summary>
    [JsonPropertyName("indiaTaxCredited")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal IndiaTaxCredited { get; set; }

    /// <summary>For India, the advance tax paid for the year.</summary>
    [JsonPropertyName("advanceTaxPayments")]
    public List<AdvanceTaxPayment> AdvanceTaxPayments { get; set; } = [];
}

/// <summary>An advance tax payment, with the challan details the return asks for.</summary>
public class AdvanceTaxPayment
{
    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The 7-character code of the bank branch that received the payment.</summary>
    [JsonPropertyName("bsrCode")]
    public string BsrCode { get; set; } = string.Empty;

    /// <summary>The challan's serial number, up to 5 digits.</summary>
    [JsonPropertyName("challanNumber")]
    public string ChallanNumber { get; set; } = string.Empty;
}
