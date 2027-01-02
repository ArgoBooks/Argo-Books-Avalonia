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

    /// <summary>A longer time to file that a business may ask the agency for, such as Germany's Dauerfristverlängerung; null when there is none.</summary>
    [JsonPropertyName("dueExtension")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DueExtensionRule? DueExtension { get; set; }

    /// <summary>A payment on account during the year that the return for the tax year's last period takes off, such as Italy's acconto IVA; null when there is none.</summary>
    [JsonPropertyName("advance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AdvanceRule? Advance { get; set; }

    /// <summary>Interest the agency adds to what a return owes at some frequencies, such as 1% on Italy's quarterly payments.</summary>
    [JsonPropertyName("interest")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<InterestRule>? Interest { get; set; }

    /// <summary>Due dates the agency has moved for one year, such as for a public holiday, which take the place of the date the rules give.</summary>
    [JsonPropertyName("dueDateMoves")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DueDateMove>? DueDateMoves { get; set; }

    /// <summary>Taxes charged on the sales tax a period owes, such as China's city construction tax, added to what the return pays.</summary>
    [JsonPropertyName("surcharges")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SurchargeRule>? Surcharges { get; set; }

    /// <summary>Yes-or-no facts about the business that the registration window asks for and some rules depend on, such as China's small low-profit enterprises.</summary>
    [JsonPropertyName("registrationOptions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<RegistrationOptionRule>? RegistrationOptions { get; set; }

    /// <summary>The heading the law gives the invoice of a business registered with this agency, such as "Tax Invoice".</summary>
    [JsonPropertyName("invoiceTitle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceTitle { get; set; }

    /// <summary>The heading for an invoice to a customer with no tax number, when the law names it differently, such as Saudi Arabia's simplified tax invoice.</summary>
    [JsonPropertyName("consumerInvoiceTitle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConsumerInvoiceTitle { get; set; }

    /// <summary>Set when an invoice in another currency must also show the tax in the agency's currency.</summary>
    [JsonPropertyName("homeCurrencyTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HomeCurrencyTaxRule? HomeCurrencyTax { get; set; }

    /// <summary>Headings the law gives other documents, by kind, such as billOfSupply or creditNote; a sales code's documentKind picks one for an invoice.</summary>
    [JsonPropertyName("documentTitles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? DocumentTitles { get; set; }

    /// <summary>Every return, payment and statement the agency asks for with its own due date, such as India's GSTR-1, GSTR-3B and PMT-06; null when the due rules above cover them.</summary>
    [JsonPropertyName("returns")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ReturnRule>? Returns { get; set; }

    /// <summary>The most turnover a business may have to file at some frequencies.</summary>
    [JsonPropertyName("frequencyLimits")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FrequencyLimitRule>? FrequencyLimits { get; set; }

    /// <summary>The undertaking a business makes each year to export without paying tax, or null when the agency has none.</summary>
    [JsonPropertyName("exportUndertaking")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExportUndertakingRule? ExportUndertaking { get; set; }

    /// <summary>The heading for a kind of document, or null when the law names none.</summary>
    public string? DocumentTitle(string kind) => DocumentTitles?.GetValueOrDefault(kind);

    /// <summary>Set when the agency takes back the tax claimed on bought goods later lost, stolen or written off, such as India's; null when the claim is kept.</summary>
    [JsonPropertyName("lossReversal")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LossReversalRule? LossReversal { get; set; }
}

/// <summary>When a loss of bought goods takes back the purchase tax claimed on them: from a date, for the reasons the law names.</summary>
public class LossReversalRule
{
    /// <summary>The first day a loss is discovered on that the rule applies to.</summary>
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    /// <summary>The reasons a loss is marked with that take the tax back; any other reason keeps the claim, as China keeps it for goods lost to a natural disaster.</summary>
    [JsonPropertyName("reasons")]
    public List<LostDamagedReason> Reasons { get; set; } = [];

    /// <summary>Whether a loss for <paramref name="reason"/> discovered on <paramref name="discovered"/> takes the claim back.</summary>
    public bool Applies(LostDamagedReason reason, DateTime discovered) => discovered.Date >= From.Date && Reasons.Contains(reason);
}

/// <summary>Which day's exchange rate converts an invoice's tax into the agency's currency.</summary>
public class HomeCurrencyTaxRule
{
    public const string TaxPoint = "taxPoint";
    public const string DayBefore = "dayBefore";
    public const string LastWorkingDayBefore = "lastWorkingDayBefore";

    /// <summary>One of taxPoint (the day the tax is due on the sale), dayBefore or lastWorkingDayBefore.</summary>
    [JsonPropertyName("rateDay")]
    public string RateDay { get; set; } = TaxPoint;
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

/// <summary>A longer time to file, which the business asks the agency for and then has for every period of the listed frequencies.</summary>
public class DueExtensionRule
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>How many months later each return is due.</summary>
    [JsonPropertyName("months")]
    public int Months { get; set; }

    [JsonPropertyName("frequencies")]
    public List<SalesTaxFrequency> Frequencies { get; set; } = [];
}

/// <summary>A payment on account whose amount the business enters for each tax year.</summary>
public class AdvanceRule
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>How the agency sets the amount and when it is paid, shown where the amount is entered.</summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("frequencies")]
    public List<SalesTaxFrequency> Frequencies { get; set; } = [];

    /// <summary>True when only a business with the agency's due extension pays it.</summary>
    [JsonPropertyName("requiresExtension")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresExtension { get; set; }
}

/// <summary>A percentage the agency adds to the tax a return owes for periods of one frequency.</summary>
public class InterestRule
{
    [JsonPropertyName("frequency")]
    public SalesTaxFrequency Frequency { get; set; }

    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}

/// <summary>A due date an agency moved: a return the rules date <see cref="From"/> is due on <see cref="To"/> instead.</summary>
public class DueDateMove
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }
}

/// <summary>A tax charged as a percentage of the sales tax a period owes.</summary>
public class SurchargeRule
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The rates by start date; a rate with an option applies only to a registration that chose it, such as where the business is located.</summary>
    [JsonPropertyName("rates")]
    public List<SurchargeRate> Rates { get; set; } = [];

    /// <summary>Times the surcharge is cut for some businesses, such as China's halving for small businesses to the end of 2027.</summary>
    [JsonPropertyName("reliefs")]
    public List<SurchargeRelief> Reliefs { get; set; } = [];
}

/// <summary>A surcharge's rate from a start date, for one option or for every registration.</summary>
public class SurchargeRate
{
    [JsonPropertyName("option")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Option { get; set; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    /// <summary>A percentage of the sales tax owed: 7 means 7%.</summary>
    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}

/// <summary>A share of a surcharge a business pays between two dates when it files under one of the filing methods or is one of the business types.</summary>
public class SurchargeRelief
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    /// <summary>The share still paid, from 0 to 1: 0.5 halves the surcharge.</summary>
    [JsonPropertyName("share")]
    public decimal Share { get; set; }

    [JsonPropertyName("filingMethods")]
    public List<string> FilingMethods { get; set; } = [];

    [JsonPropertyName("businessTypes")]
    public List<string> BusinessTypes { get; set; } = [];

    /// <summary>The agency's registration options that get the relief when ticked.</summary>
    [JsonPropertyName("options")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Options { get; set; }
}

/// <summary>A yes-or-no fact the registration window asks the business, with the box's wording and a line explaining it.</summary>
public class RegistrationOptionRule
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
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

    /// <summary>Where this frequency's due date on a Saturday or Sunday moves when it differs from the agency's weekend rule, as only Belgium's monthly returns move.</summary>
    [JsonPropertyName("weekend")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Weekend { get; set; }

    /// <summary>When the tax of each month of a longer period is paid ahead of the return, as under India's quarterly returns with monthly payments.</summary>
    [JsonPropertyName("monthlyPayments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MonthlyPaymentRule? MonthlyPayments { get; set; }
}

/// <summary>Each month's tax is paid by a day of the following month; with <see cref="LastMonthWithReturn"/> the period's last month is paid with the return instead.</summary>
public class MonthlyPaymentRule
{
    [JsonPropertyName("day")]
    public int Day { get; set; }

    [JsonPropertyName("lastMonthWithReturn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LastMonthWithReturn { get; set; }

    /// <summary>The filing method ids that pay monthly; null means every method.</summary>
    [JsonPropertyName("filingMethods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? FilingMethods { get; set; }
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

    /// <summary>The province or state codes the exception is for, the business's own region; null means every region.</summary>
    [JsonPropertyName("regions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Regions { get; set; }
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

    /// <summary>The amount before the first of <see cref="Steps"/>, or always when there are none.</summary>
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>Later amounts by start date, oldest first, such as Belgium's franchise rising each January to 2031; null when the amount never changes.</summary>
    [JsonPropertyName("steps")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ThresholdStep>? Steps { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    /// <summary>The amount in force on the day.</summary>
    public decimal AmountOn(DateTime day) =>
        Steps?.LastOrDefault(s => s.From.Date <= day.Date) is { } step ? step.Amount : Amount;

    /// <summary>One of calendarYear or previous12Months.</summary>
    [JsonPropertyName("basis")]
    public string Basis { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

/// <summary>A threshold amount from a start date.</summary>
public class ThresholdStep
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}
