using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>What every version of a state's Professional Tax or Labour Welfare Fund file holds, whatever the levy.</summary>
public abstract class IndiaStateRates
{
    /// <summary>The state's code as the employee's work state holds it, such as MH.</summary>
    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    /// <summary>The first wage period these figures apply to, by the period's last day; null for the first version, which applies from the start of the edition.</summary>
    [JsonPropertyName("effectiveFrom")]
    public DateTime? EffectiveFrom { get; set; }

    /// <summary>True for figures passed into law but waiting for a start date, such as Punjab's doubled welfare fund; ignored until a date replaces the flag.</summary>
    [JsonPropertyName("pending")]
    public bool Pending { get; set; }

    /// <summary>False records that the state has no such levy, as Odisha has had no Professional Tax since April 2026.</summary>
    [JsonPropertyName("levied")]
    public bool Levied { get; set; } = true;

    /// <summary>What payslips and the pay run call the amount, such as "Professional Tax" or Punjab's "State Development Tax".</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Who the amount is paid to, such as "Maharashtra Professional Tax"; blank gives the state's name before <see cref="Name"/>.</summary>
    [JsonPropertyName("agencyName")]
    public string AgencyName { get; set; } = string.Empty;

    /// <summary>True only when the amounts were read on an official page; when false the employee window and the pay run ask the owner to confirm them before paying.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    /// <summary>Where the figures come from, official pages first.</summary>
    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>A line for whoever edits the file, such as why a state has no levy; never shown in the app.</summary>
    [JsonPropertyName("note")]
    public string? Note { get; set; }

    /// <summary>When the employer pays the amounts and files the returns.</summary>
    [JsonPropertyName("dues")]
    public List<IndiaLevyDue> Dues { get; set; } = [];

    /// <summary>The employer's registration number for the levy, such as Maharashtra's PTRC, which payroll setup asks for.</summary>
    [JsonPropertyName("employerRegistration")]
    public IndiaIdFormat? EmployerRegistration { get; set; }

    /// <summary>A number the state's portal needs for each employee, such as Madhya Pradesh's Samagra ID, which the employee window asks for.</summary>
    [JsonPropertyName("employeeId")]
    public IndiaIdFormat? EmployeeId { get; set; }

    /// <summary>The name of the body the amount is paid to, from <see cref="AgencyName"/> or else the state's name and the levy's.</summary>
    public string AgencyNameOrDefault() =>
        string.IsNullOrWhiteSpace(AgencyName) ? $"{RegionCodes.NameOf("India", State)} {Name}" : AgencyName;
}

/// <summary>A number a state issues, such as an employer's PTRC or an employee's Samagra ID, with the shape it takes.</summary>
public class IndiaIdFormat
{
    /// <summary>What the state calls it, such as "PTRC".</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>A regular expression the whole number matches.</summary>
    [JsonPropertyName("pattern")]
    public string Pattern { get; set; } = string.Empty;

    /// <summary>A made-up number of the right shape, for the field's hint and error.</summary>
    [JsonPropertyName("example")]
    public string Example { get; set; } = string.Empty;

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];
}

/// <summary>A published page or document a state figure came from.</summary>
public class IndiaStateSource
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

/// <summary>What falls due on a levy's due date.</summary>
public enum IndiaDueTask
{
    Pay,
    File,
    PayAndFile,
}

/// <summary>
/// When a payment or return is due: each period ends in one of <see cref="PeriodEndMonths"/>, and it is due on <see cref="Day"/>
/// of the month <see cref="MonthsAfter"/> months after the period's last month.
/// </summary>
public class IndiaLevyDue
{
    [JsonPropertyName("task")]
    public IndiaDueTask Task { get; set; }

    /// <summary>The return's form, such as "Form III"; null for a payment alone.</summary>
    [JsonPropertyName("form")]
    public string? Form { get; set; }

    /// <summary>The months a period ends in, such as 6 and 12 for half-years ending in June and December; empty when every month is its own period.</summary>
    [JsonPropertyName("periodEndMonths")]
    public List<int> PeriodEndMonths { get; set; } = [];

    /// <summary>How many months after the period's last month the due date falls; 0 is the period's last month itself.</summary>
    [JsonPropertyName("monthsAfter")]
    public int MonthsAfter { get; set; }

    /// <summary>The day of the due month; a day past the month's end means its last day, so 31 is always the last day.</summary>
    [JsonPropertyName("day")]
    public int Day { get; set; }

    /// <summary>When set, this due applies only to an employer whose tax for the previous year was under this amount.</summary>
    [JsonPropertyName("lastYearTaxUnder")]
    public decimal? LastYearTaxUnder { get; set; }

    /// <summary>When set, this due applies only to an employer whose tax for the previous year was at least this amount.</summary>
    [JsonPropertyName("lastYearTaxAtLeast")]
    public decimal? LastYearTaxAtLeast { get; set; }

    /// <summary>True only when the date was read on an official page.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>True when this due applies to an employer whose tax for the previous year was this much.</summary>
    public bool AppliesTo(decimal lastYearTax) =>
        (LastYearTaxUnder is not { } under || lastYearTax < under)
        && (LastYearTaxAtLeast is not { } atLeast || lastYearTax >= atLeast);

    /// <summary>The last day of the period holding the date.</summary>
    public DateTime PeriodEnd(DateTime date)
    {
        var month = new DateTime(date.Year, date.Month, 1);
        if (PeriodEndMonths.Count > 0)
        {
            while (!PeriodEndMonths.Contains(month.Month))
            {
                month = month.AddMonths(1);
            }
        }

        return month.AddMonths(1).AddDays(-1);
    }

    /// <summary>The first day of the period holding the date.</summary>
    public DateTime PeriodStart(DateTime date)
    {
        DateTime end = PeriodEnd(date);
        int length = 1;
        if (PeriodEndMonths.Count > 0)
        {
            // The period runs back to the month after the previous end month, which for a single end month is a whole year.
            length = 12;
            for (int back = 1; back < 12; back++)
            {
                if (PeriodEndMonths.Contains(new DateTime(end.Year, end.Month, 1).AddMonths(-back).Month))
                {
                    length = back;
                    break;
                }
            }
        }

        return new DateTime(end.Year, end.Month, 1).AddMonths(1 - length);
    }

    /// <summary>The due date for the period holding the date.</summary>
    public DateTime DueDate(DateTime date)
    {
        DateTime month = new DateTime(PeriodEnd(date).Year, PeriodEnd(date).Month, 1).AddMonths(MonthsAfter);
        return month.AddDays(Math.Min(Day, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
    }
}
