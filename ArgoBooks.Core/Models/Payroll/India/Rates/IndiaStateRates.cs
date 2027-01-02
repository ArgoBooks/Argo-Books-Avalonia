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
/// of the month <see cref="MonthsAfter"/> months after the period's last month, or <see cref="DaysAfterPayDate"/> days after the pay date.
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

    /// <summary>What the period shown beside the date covers, such as Bihar's September deduction rather than the twelve months to September.</summary>
    [JsonPropertyName("covers")]
    public IndiaDuePeriod Covers { get; set; }

    /// <summary>How many months after the period's last month the due date falls; 0 is the period's last month itself.</summary>
    [JsonPropertyName("monthsAfter")]
    public int MonthsAfter { get; set; }

    /// <summary>The day of the due month; a day past the month's end means its last day, so 31 is always the last day.</summary>
    [JsonPropertyName("day")]
    public int Day { get; set; }

    /// <summary>True when the law says "before" the day rather than "by" it, so the due is the day before; with 31, the day before the month's last day.</summary>
    [JsonPropertyName("before")]
    public bool Before { get; set; }

    /// <summary>When set, the due is this many days after the pay date, or the period's last day without one, as Manipur's "within thirty days of the deduction".</summary>
    [JsonPropertyName("daysAfterPayDate")]
    public int? DaysAfterPayDate { get; set; }

    /// <summary>When set, this due applies only to an employer whose tax for the previous year was under this amount.</summary>
    [JsonPropertyName("lastYearTaxUnder")]
    public decimal? LastYearTaxUnder { get; set; }

    /// <summary>When set, this due applies only to an employer whose tax for the previous year was at least this amount.</summary>
    [JsonPropertyName("lastYearTaxAtLeast")]
    public decimal? LastYearTaxAtLeast { get; set; }

    /// <summary>When set, this due applies only to an employer with at most this many employees, as Gujarat's quarterly payment for 20 or fewer.</summary>
    [JsonPropertyName("staffUpTo")]
    public int? StaffUpTo { get; set; }

    /// <summary>When set, this due applies only to an employer with more than this many employees, as Gujarat's monthly Form 5 above 20.</summary>
    [JsonPropertyName("staffOver")]
    public int? StaffOver { get; set; }

    /// <summary>True only when the date was read on an official page.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>True when this due applies to an employer with this tax for the previous year and this many employees; a figure not known rules nothing out.</summary>
    public bool AppliesTo(decimal? lastYearTax = null, int? staff = null) =>
        (lastYearTax is not { } tax || ((LastYearTaxUnder is not { } under || tax < under) && (LastYearTaxAtLeast is not { } atLeast || tax >= atLeast)))
        && (staff is not { } count || ((StaffUpTo is not { } most || count <= most) && (StaffOver is not { } fewest || count > fewest)));

    /// <summary>The last day of the period holding the date, as <see cref="Covers"/> says.</summary>
    public DateTime PeriodEnd(DateTime date) =>
        Covers == IndiaDuePeriod.TaxYear ? TaxYearStart(LastMonth(date)).AddYears(1).AddDays(-1) : LastMonth(date).AddMonths(1).AddDays(-1);

    /// <summary>The first day of the period holding the date, as <see cref="Covers"/> says.</summary>
    public DateTime PeriodStart(DateTime date)
    {
        DateTime last = LastMonth(date);
        if (Covers == IndiaDuePeriod.TaxYear)
        {
            return TaxYearStart(last);
        }

        int length = 1;
        if (PeriodEndMonths.Count > 0 && Covers == IndiaDuePeriod.Months)
        {
            // The period runs back to the month after the previous end month, which for a single end month is a whole year.
            length = 12;
            for (int back = 1; back < 12; back++)
            {
                if (PeriodEndMonths.Contains(last.AddMonths(-back).Month))
                {
                    length = back;
                    break;
                }
            }
        }

        return last.AddMonths(1 - length);
    }

    /// <summary>The due date for the period holding the date, counted from the pay date where the due runs from the deduction.</summary>
    public DateTime DueDate(DateTime date, DateTime? payDate = null)
    {
        if (DaysAfterPayDate is { } days)
        {
            return (payDate?.Date ?? LastMonth(date).AddMonths(1).AddDays(-1)).AddDays(days);
        }

        DateTime month = LastMonth(date).AddMonths(MonthsAfter);
        DateTime due = month.AddDays(Math.Min(Day, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
        return Before ? due.AddDays(-1) : due;
    }

    // The first day of the month the period holding the date ends in, which the due date counts from whatever the period is shown as.
    private DateTime LastMonth(DateTime date)
    {
        var month = new DateTime(date.Year, date.Month, 1);
        if (PeriodEndMonths.Count > 0)
        {
            while (!PeriodEndMonths.Contains(month.Month))
            {
                month = month.AddMonths(1);
            }
        }

        return month;
    }

    private static DateTime TaxYearStart(DateTime date) => new(date.Month >= 4 ? date.Year : date.Year - 1, 4, 1);
}

/// <summary>What the period beside a due date covers.</summary>
public enum IndiaDuePeriod
{
    /// <summary>The months back to the previous period's end, so a half-year ending in September runs from April.</summary>
    Months,

    /// <summary>Only the month the period ends in, for a due tied to the deduction from that month's pay, as Bihar's Form PT-IV for the September deduction.</summary>
    DeductionMonth,

    /// <summary>The tax year, April to March, holding the period's last month, as a business's own tax due before 30 June for the year from April.</summary>
    TaxYear,
}
