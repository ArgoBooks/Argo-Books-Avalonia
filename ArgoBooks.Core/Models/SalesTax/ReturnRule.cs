using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>One return, payment or statement an agency asks for, with its own period and due date, such as India's GSTR-1, PMT-06 or GSTR-9.</summary>
public class ReturnRule
{
    public const string KindReturn = "return";
    public const string KindPayment = "payment";
    public const string KindStatement = "statement";

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The agency's own name for it, such as GSTR-3B, which stays the same in every language.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>One of return, payment, or statement for one the agency prepares for the business to read, such as GSTR-2B.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = KindReturn;

    /// <summary>The filing method ids whose businesses file it; null means every method.</summary>
    [JsonPropertyName("filingMethods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? FilingMethods { get; set; }

    /// <summary>The registration frequencies whose businesses file it; null means every frequency.</summary>
    [JsonPropertyName("frequencies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SalesTaxFrequency>? Frequencies { get; set; }

    /// <summary>When it is due; the rule's frequency is the length of the period it covers, which can differ from the registration's.</summary>
    [JsonPropertyName("due")]
    public DueRule Due { get; set; } = new();

    /// <summary>The months of the registration's period it covers, counted from 1, such as the first two months of a quarter; null means every period.</summary>
    [JsonPropertyName("monthsOfPeriod")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? MonthsOfPeriod { get; set; }

    /// <summary>True when the business may file it but need not, such as India's IFF.</summary>
    [JsonPropertyName("optional")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Optional { get; set; }

    /// <summary>It is due only when the business's turnover for the year is above this amount; null means at any turnover.</summary>
    [JsonPropertyName("turnoverAbove")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TurnoverAbove { get; set; }

    /// <summary>The first period end the rule applies to, for a due date that changed from one year on.</summary>
    [JsonPropertyName("from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? From { get; set; }

    /// <summary>The last period end the rule applies to.</summary>
    [JsonPropertyName("to")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? To { get; set; }

    /// <summary>The most a period's invoices may add up to on it, such as the IFF's ₹50 lakh a month.</summary>
    [JsonPropertyName("valueLimit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ValueLimit { get; set; }

    /// <summary>For a payment: the share of the tax the last quarter's return paid in cash that a business may pay instead of working the month out, such as India's 35%.</summary>
    [JsonPropertyName("fixedSumPercent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? FixedSumPercent { get; set; }

    /// <summary>The same when the last quarter was filed monthly: the share of the tax its last month paid in cash.</summary>
    [JsonPropertyName("fixedSumPercentAfterMonthly")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? FixedSumPercentAfterMonthly { get; set; }

    /// <summary>Due dates the agency extended for this return, which take the place of the date the rule gives.</summary>
    [JsonPropertyName("dueDateMoves")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DueDateMove>? DueDateMoves { get; set; }

    /// <summary>What filing it late costs for each day past its due date, such as India's ₹50 a day; null when it has no late fee.</summary>
    [JsonPropertyName("lateFee")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LateFeeBand>? LateFee { get; set; }

    /// <summary>The interest a year, in percent, on tax it pays late, such as India's 18%; null when no tax is paid with it.</summary>
    [JsonPropertyName("interestPercent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? InterestPercent { get; set; }

    /// <summary>True once every figure in the entry is confirmed on an official page; otherwise the app asks the business to confirm it.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    /// <summary>The late fee for filing <paramref name="daysLate"/> days after the due date: the first band that fits a nil return and the turnover, times the days, up to its cap.</summary>
    /// <param name="turnover">The turnover the bands are chosen by and a percentage cap is taken of, or null when it isn't known, which picks the lowest band.</param>
    public decimal? LateFeeFor(int daysLate, bool nil, decimal? turnover)
    {
        if (LateFee is not { Count: > 0 } bands || daysLate <= 0)
        {
            return null;
        }

        LateFeeBand? band = bands.FirstOrDefault(b => (!b.Nil || nil) && (b.TurnoverUpTo is not { } upTo || (turnover ?? 0m) <= upTo));
        if (band == null)
        {
            return null;
        }

        decimal fee = band.PerDay * daysLate;
        if (band.Max is { } max)
        {
            fee = Math.Min(fee, max);
        }

        if (band.MaxPercentOfTurnover is { } percent && turnover is { } amount)
        {
            fee = Math.Min(fee, Math.Round(amount * percent / 100m, 0, MidpointRounding.AwayFromZero));
        }

        return fee;
    }
}

/// <summary>A late fee for one kind of business: so much a day, up to a cap. India sets lower amounts for nil returns and for smaller turnovers.</summary>
public class LateFeeBand
{
    /// <summary>True when the band is only for a return with nothing to report or no tax to pay.</summary>
    [JsonPropertyName("nil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Nil { get; set; }

    /// <summary>The highest turnover the band is for; null means any turnover.</summary>
    [JsonPropertyName("turnoverUpTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TurnoverUpTo { get; set; }

    /// <summary>The fee for each day late, across every tax the agency collects it under, such as CGST and SGST together.</summary>
    [JsonPropertyName("perDay")]
    public decimal PerDay { get; set; }

    /// <summary>The most the fee comes to.</summary>
    [JsonPropertyName("max")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Max { get; set; }

    /// <summary>The most the fee comes to as a percentage of the turnover, such as GSTR-9's 0.04%.</summary>
    [JsonPropertyName("maxPercentOfTurnover")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MaxPercentOfTurnover { get; set; }
}

/// <summary>The most turnover a business may have and still file at a frequency, such as India's quarterly returns up to ₹5 crore.</summary>
public class FrequencyLimitRule
{
    [JsonPropertyName("frequency")]
    public SalesTaxFrequency Frequency { get; set; }

    /// <summary>The highest turnover in the previous financial year that allows the frequency.</summary>
    [JsonPropertyName("turnoverUpTo")]
    public decimal TurnoverUpTo { get; set; }
}

/// <summary>The most turnover a business may have and still use a filing method, for some of its options or regions.</summary>
public class TurnoverLimitRule
{
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The scheme rate options the limit is for, such as services; null means every option.</summary>
    [JsonPropertyName("options")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Options { get; set; }

    /// <summary>The business's own region codes the limit is for; null means every region.</summary>
    [JsonPropertyName("regions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Regions { get; set; }
}

/// <summary>A yearly undertaking that lets a business export without paying tax, such as India's Letter of Undertaking.</summary>
public class ExportUndertakingRule
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The form it is made on, such as GST RFD-11.</summary>
    [JsonPropertyName("form")]
    public string Form { get; set; } = string.Empty;

    /// <summary>The sales code that needs it.</summary>
    [JsonPropertyName("codeId")]
    public string CodeId { get; set; } = string.Empty;

    /// <summary>How invoices print its reference, with {number} where the number goes.</summary>
    [JsonPropertyName("numberFormat")]
    public string NumberFormat { get; set; } = string.Empty;
}
