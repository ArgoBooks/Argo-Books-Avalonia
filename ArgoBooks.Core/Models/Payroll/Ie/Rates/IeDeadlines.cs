namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>Revenue's monthly statement, return and payment days, late payment interest, Enhanced Reporting and the pension providers' deadline.</summary>
public sealed class IeDeadlines
{
    /// <summary>The day of the month after the pay month by which Revenue makes the monthly statement available.</summary>
    [JsonPropertyName("statementDay")]
    public int StatementDay { get; set; }

    /// <summary>The day of the month after the pay month on which the statement becomes the return unless accepted or corrected first.</summary>
    [JsonPropertyName("returnDay")]
    public int ReturnDay { get; set; }

    /// <summary>The day of the month after the pay month, or after the quarter, by which payment is due when not filed and paid on ROS.</summary>
    [JsonPropertyName("paymentDay")]
    public int PaymentDay { get; set; }

    /// <summary>The later payment day for an employer who files and pays on ROS.</summary>
    [JsonPropertyName("rosPaymentDay")]
    public int RosPaymentDay { get; set; }

    /// <summary>Variable Direct Debit collects on this working day counted back from the end of the month after the pay month, 3 being the third last.</summary>
    [JsonPropertyName("directDebitWorkingDayFromEnd")]
    public int DirectDebitWorkingDayFromEnd { get; set; }

    /// <summary>The most PAYE, PRSI, USC and LPT a year an employer can owe and still be allowed to pay quarterly.</summary>
    [JsonPropertyName("quarterlyLimit")]
    public decimal QuarterlyLimit { get; set; }

    /// <summary>Interest on late PAYE and PRSI for each day or part of a day, 0.0274 meaning 0.0274%.</summary>
    [JsonPropertyName("lateInterestDailyPercent")]
    public decimal LateInterestDailyPercent { get; set; }

    /// <summary>The day of the month after the pay month from which late interest runs, even when the ROS payment day is later.</summary>
    [JsonPropertyName("lateInterestFromDay")]
    public int LateInterestFromDay { get; set; }

    /// <summary>The day of the month after the items' month by which Enhanced Reporting is due on the monthly option.</summary>
    [JsonPropertyName("enhancedReportingDay")]
    public int EnhancedReportingDay { get; set; }

    /// <summary>The day of the month after the deduction month by which pension contributions must reach the provider.</summary>
    [JsonPropertyName("pensionDay")]
    public int PensionDay { get; set; }

    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];
}
