namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>An Irish company's payroll setup. Null on the company means every default.</summary>
public class IePayrollSetup
{
    /// <summary>The PAYE employer registration number: 7 digits and 1 or 2 letters.</summary>
    [JsonPropertyName("employerRegistrationNumber")]
    public string EmployerRegistrationNumber { get; set; } = string.Empty;

    /// <summary>The accountant's Tax Agent Identification Number, sent when they submit with their own certificate.</summary>
    [JsonPropertyName("agentTain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AgentTain { get; set; }

    /// <summary>The pay days for each frequency the company pays on.</summary>
    [JsonPropertyName("payDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IePayDays> PayDays { get; set; } = [];

    [JsonPropertyName("sendPayroll")]
    public IeSendPayroll SendPayroll { get; set; }

    [JsonPropertyName("payRevenue")]
    public IePayRevenue PayRevenue { get; set; }

    [JsonPropertyName("mffSending")]
    public IeMffSending MffSending { get; set; }

    [JsonPropertyName("payNaersa")]
    public IePayNaersa PayNaersa { get; set; }

    /// <summary>When Enhanced Reporting goes to Revenue: monthly by the 14th or on each payment date.</summary>
    [JsonPropertyName("errTiming")]
    public IeErrTiming ErrTiming { get; set; }

    /// <summary>The company runs an occupational pension scheme, which decides the relief on a retirement annuity.</summary>
    [JsonPropertyName("hasOccupationalScheme")]
    public bool HasOccupationalScheme { get; set; }

    /// <summary>The next Employment ID to give; null means one above the highest in use.</summary>
    [JsonPropertyName("nextEmploymentId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NextEmploymentId { get; set; }

    [JsonPropertyName("rosCertificatePath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RosCertificatePath { get; set; }

    /// <summary>The pay days for the frequency, or null when none are set.</summary>
    public IePayDays? PayDaysFor(PayFrequency frequency) => PayDays.FirstOrDefault(p => p.Frequency == frequency);

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IePayrollSetup Copy()
    {
        var copy = (IePayrollSetup)MemberwiseClone();
        copy.PayDays = [.. PayDays.Select(p => p.Copy())];
        return copy;
    }
}

/// <summary>Whether the company pays on a frequency, and on which day.</summary>
public class IePayDays
{
    [JsonPropertyName("frequency")]
    public PayFrequency Frequency { get; set; }

    [JsonPropertyName("on")]
    public bool On { get; set; }

    /// <summary>The weekday weekly, fortnightly and four-weekly pay falls on.</summary>
    [JsonPropertyName("weekday")]
    public DayOfWeek Weekday { get; set; } = DayOfWeek.Friday;

    /// <summary>The first pay date of a fortnightly or four-weekly cycle, which the later ones count from.</summary>
    [JsonPropertyName("firstPayDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FirstPayDate { get; set; }

    [JsonPropertyName("monthlyRule")]
    public IeMonthlyPayDay MonthlyRule { get; set; }

    /// <summary>The day of the month monthly pay falls on when the rule is a day of the month.</summary>
    [JsonPropertyName("dayOfMonth")]
    public int DayOfMonth { get; set; } = 25;

    public IePayDays Copy() => (IePayDays)MemberwiseClone();
}
