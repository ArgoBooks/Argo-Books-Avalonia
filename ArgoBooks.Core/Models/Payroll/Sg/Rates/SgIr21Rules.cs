namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>When a foreign employee's leaving needs IR21 tax clearance, and its deadlines.</summary>
public sealed class SgIr21Rules
{
    /// <summary>An employee who worked here this many days or fewer in the year may not need an IR21.</summary>
    [JsonPropertyName("shortStayDays")]
    public int ShortStayDays { get; set; }

    /// <summary>An employee earning this much a year or less may not need an IR21.</summary>
    [JsonPropertyName("lowIncome")]
    public decimal LowIncome { get; set; }

    /// <summary>The months before the last day that the IR21 is due.</summary>
    [JsonPropertyName("noticeMonths")]
    public int NoticeMonths { get; set; }

    /// <summary>Days after IRAS's directive that the tax it names must be paid within.</summary>
    [JsonPropertyName("directivePayDays")]
    public int DirectivePayDays { get; set; }
}
