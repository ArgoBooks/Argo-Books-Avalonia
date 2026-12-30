namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>The employer's South African payroll setup, kept on the company information.</summary>
public class ZaPayrollSetup
{
    /// <summary>The PAYE reference number starting with 7, which the EMP201 and EMP501 carry.</summary>
    [JsonPropertyName("payeReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PayeReference { get; set; }

    /// <summary>The Skills Development Levy reference number starting with L.</summary>
    [JsonPropertyName("sdlReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SdlReference { get; set; }

    /// <summary>The UIF reference number starting with U.</summary>
    [JsonPropertyName("uifReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UifReference { get; set; }

    /// <summary>The name SARS and the Department of Labour know the business by on the returns; null uses the company name.</summary>
    [JsonPropertyName("tradingName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TradingName { get; set; }

    /// <summary>The CIPC registration number, such as 2018/123456/07, which the UI-19 and the Return of Earnings ask for.</summary>
    [JsonPropertyName("companyRegistration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyRegistration { get; set; }

    /// <summary>The Department of Employment and Labour's UIF reference as it is printed, such as 264875/7, which the UIF declaration carries.</summary>
    [JsonPropertyName("labourUifReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LabourUifReference { get; set; }

    /// <summary>The Compensation Fund registration number for the Return of Earnings.</summary>
    [JsonPropertyName("coidaNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CoidaNumber { get; set; }

    /// <summary>The five-digit industry code; businesses in some industries can't claim the Employment Tax Incentive.</summary>
    [JsonPropertyName("sic7Code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sic7Code { get; set; }

    /// <summary>The person SARS and the Department of Labour contact about the returns.</summary>
    [JsonPropertyName("contactName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContactName { get; set; }

    [JsonPropertyName("contactPosition")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContactPosition { get; set; }

    [JsonPropertyName("contactPhone")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContactPhone { get; set; }

    [JsonPropertyName("contactEmail")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContactEmail { get; set; }

    /// <summary>The day of the month monthly staff are paid, 1 to 31, or 0 for the last working day.</summary>
    [JsonPropertyName("monthlyPayDay")]
    public int MonthlyPayDay { get; set; } = 25;

    [JsonPropertyName("weeklyPayDay")]
    [JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))]
    public DayOfWeek WeeklyPayDay { get; set; } = DayOfWeek.Friday;

    /// <summary>One pay date fortnightly pay counts from in steps of 14 days; null until there are fortnightly staff.</summary>
    [JsonPropertyName("fortnightFirstPayDay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FortnightFirstPayDay { get; set; }

    /// <summary>Which way a pay day on a weekend or public holiday moves.</summary>
    [JsonPropertyName("payDayMoves")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaPayDayMove PayDayMoves { get; set; }

    /// <summary>Off for a business whose pay bill is under R500,000 a year and that hasn't registered for the levy.</summary>
    [JsonPropertyName("sdlRegistered")]
    public bool SdlRegistered { get; set; } = true;

    [JsonPropertyName("claimEti")]
    public bool ClaimEti { get; set; } = true;

    /// <summary>The retirement funds, medical schemes, unions and councils the business pays through payroll.</summary>
    [JsonPropertyName("funds")]
    public List<ZaFund> Funds { get; set; } = [];

    /// <summary>The fund with the id, or null when the setup no longer has it.</summary>
    public ZaFund? Fund(string id) => Funds.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));
}
