using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>A government body a business files sales tax returns with.</summary>
public class TaxAgencyRule
{
    public const string WeekendBefore = "before";
    public const string WeekendAfter = "after";

    /// <summary>Lowercase with the country first, such as ca-cra.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The province or state the agency serves, or null for a national agency.</summary>
    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    /// <summary>Other currencies the agency takes tax in from a business that trades in them, such as US dollars in Zimbabwe.</summary>
    [JsonPropertyName("paidInCurrencies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? PaidInCurrencies { get; set; }

    [JsonPropertyName("frequencies")]
    public List<SalesTaxFrequency> Frequencies { get; set; } = [];

    [JsonPropertyName("defaultFrequency")]
    public SalesTaxFrequency DefaultFrequency { get; set; }

    [JsonPropertyName("defaultYearStartMonth")]
    public int DefaultYearStartMonth { get; set; } = 1;

    [JsonPropertyName("due")]
    public List<DueRule> Due { get; set; } = [];

    /// <summary>The ids of the filing methods a business registered with this agency may use.</summary>
    [JsonPropertyName("filingMethods")]
    public List<string> FilingMethods { get; set; } = [];

    /// <summary>True when a business may register with the agency but is never required to.</summary>
    [JsonPropertyName("optional")]
    public bool Optional { get; set; }

    /// <summary>A regular expression a well-formed registration number matches once spaces are removed and letters capitalised, used only to warn about a likely typing mistake.</summary>
    [JsonPropertyName("numberPattern")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NumberPattern { get; set; }

    /// <summary>How documents print the business's number with the agency, the first whose business types match; with none, the agency's name comes before the number.</summary>
    [JsonPropertyName("numberFormats")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<NumberFormatRule>? NumberFormats { get; set; }

    /// <summary>Where a due date on a Saturday or Sunday moves: before to the Friday, after to the Monday, or null to stay put.</summary>
    [JsonPropertyName("weekend")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Weekend { get; set; }
}

/// <summary>The words local law or custom prints around a registration number, such as "Org.nr. {number} MVA" in Norway.</summary>
public class NumberFormatRule
{
    public const string Placeholder = "{number}";

    /// <summary>The printed text, with {number} where the number goes.</summary>
    [JsonPropertyName("format")]
    public string Format { get; set; } = string.Empty;

    /// <summary>The company business types the format is for, such as CompanyInfo.Corporation; null means every business.</summary>
    [JsonPropertyName("businessTypes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? BusinessTypes { get; set; }
}

/// <summary>When a return for a period of one frequency is due.</summary>
public class DueRule
{
    public const string EndOfMonth = "endOfMonth";
    public const string DayOfMonth = "dayOfMonth";
    public const string DaysAfterEnd = "daysAfterEnd";

    [JsonPropertyName("frequency")]
    public SalesTaxFrequency Frequency { get; set; }

    /// <summary>One of endOfMonth, dayOfMonth or daysAfterEnd.</summary>
    [JsonPropertyName("rule")]
    public string Rule { get; set; } = string.Empty;

    /// <summary>How many months after the period's last month the due month is.</summary>
    [JsonPropertyName("months")]
    public int Months { get; set; }

    [JsonPropertyName("day")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Day { get; set; }

    [JsonPropertyName("days")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Days { get; set; }

    [JsonPropertyName("exceptions")]
    public List<DueException> Exceptions { get; set; } = [];
}

/// <summary>A different due month and day for periods ending in one month of the year.</summary>
public class DueException
{
    [JsonPropertyName("periodEndMonth")]
    public int PeriodEndMonth { get; set; }

    [JsonPropertyName("months")]
    public int Months { get; set; }

    [JsonPropertyName("day")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Day { get; set; }

    /// <summary>The company business types the exception is for, such as CompanyInfo.SoleProprietorship; null means every business.</summary>
    [JsonPropertyName("businessTypes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? BusinessTypes { get; set; }

    /// <summary>The filing method ids the exception is for, such as a composition return due earlier; null means every method.</summary>
    [JsonPropertyName("filingMethods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? FilingMethods { get; set; }
}

/// <summary>The sales above which a business must register.</summary>
public class ThresholdRule
{
    public const string CalendarYear = "calendarYear";
    public const string Previous12Months = "previous12Months";

    [JsonPropertyName("agencyId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AgencyId { get; set; }

    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    /// <summary>One of calendarYear or previous12Months.</summary>
    [JsonPropertyName("basis")]
    public string Basis { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}
