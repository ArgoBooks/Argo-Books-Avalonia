namespace ArgoBooks.Core.Services.DueDates;

/// <summary>The part of the books a due date comes from, which the Due dates window filters on.</summary>
public enum DueDateKind
{
    Gst,
    Payroll,
    Tds,
    IncomeTax
}

/// <summary>What the business does by a due date: pay money over, or file a return.</summary>
public enum DueDateTask
{
    Pay,
    File
}

/// <summary>Where a due date stands on a given day.</summary>
public enum DueDateStatus
{
    /// <summary>More than a week away, and not ready to do yet.</summary>
    Open,

    /// <summary>More than a week away, and Argo Books has what it needs for it to be done now.</summary>
    Ready,

    /// <summary>Within the next week.</summary>
    Due,

    DueToday,

    Overdue,

    /// <summary>Paid or filed.</summary>
    Done
}

/// <summary>Words about a due date in English, with the values that go into them, for the screen that shows them to translate.</summary>
/// <param name="English">The English text, with {0}-style places for the values.</param>
/// <param name="Args">Names and numbers as strings, dates as <see cref="DateTime"/>, and more <see cref="DueText"/> to translate in turn.</param>
public sealed record DueText(string English, params object[] Args)
{
    private static readonly string[] MonthNames =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static readonly string[] QuarterNames = ["Jan–Mar", "Apr–Jun", "Jul–Sep", "Oct–Dec"];

    /// <summary>A name or a number, such as a person's name or 2026-27, shown as it is in every language.</summary>
    public static DueText Name(string name) => new("{0}", name);

    /// <summary>The month holding the date, such as December.</summary>
    public static DueText Month(DateTime date) => new(MonthNames[date.Month - 1]);

    /// <summary>The calendar quarter holding the date, such as Oct–Dec.</summary>
    public static DueText Quarter(DateTime date) => new(QuarterNames[(date.Month - 1) / 3]);

    /// <summary>India's financial year holding the date, April to March, such as 2026-27.</summary>
    public static DueText FinancialYear(DateTime date) => Name(IndiaFinancialYear.NameOf(date));
}

/// <summary>India's financial year, which runs from 1 April to 31 March.</summary>
public static class IndiaFinancialYear
{
    /// <summary>The first day of the financial year holding the date.</summary>
    public static DateTime StartOf(DateTime date) => new(date.Month >= 4 ? date.Year : date.Year - 1, 4, 1);

    /// <summary>The last day of the financial year holding the date.</summary>
    public static DateTime EndOf(DateTime date) => StartOf(date).AddYears(1).AddDays(-1);

    /// <summary>The year as Indians write it: 2026-27.</summary>
    public static string NameOf(DateTime date)
    {
        int start = StartOf(date).Year;
        return $"{start}-{(start + 1) % 100:D2}";
    }
}

/// <summary>A return to file or a payment to make by a date, as one provider of due dates sees it.</summary>
public sealed record DueDateItem
{
    /// <summary>Names the date the same way each time it is asked for, such as gst:gstr3b:in-1:2026-12.</summary>
    public required string Id { get; init; }

    public required DateTime Date { get; init; }

    /// <summary>The date the rules gave before a government extension moved it, or null when nothing moved it.</summary>
    public DateTime? ExtendedFrom { get; init; }

    public required DueDateKind Kind { get; init; }

    public required DueText What { get; init; }

    /// <summary>The period or person it is for, such as December, Oct–Dec or Left 15 Jan.</summary>
    public required DueText For { get; init; }

    /// <summary>What is to be paid, in the company's currency, or null when there is nothing to pay or it isn't known yet.</summary>
    public decimal? Amount { get; init; }

    public DueDateTask Task { get; init; } = DueDateTask.Pay;

    /// <summary>True when the period is over and Argo Books has what it needs, so the return or payment can be made now.</summary>
    public bool IsReady { get; init; }

    /// <summary>The day it was paid or filed, or null while it is still to do.</summary>
    public DateTime? DoneOn { get; init; }

    /// <summary>The screen that prepares or pays it, as a name the app looks up; null opens the page for its kind.</summary>
    public string? Opens { get; init; }

    /// <summary>Set when it is paid together with items from other providers and shown as one row with them, as salary and supplier TDS are deposited together each month.</summary>
    public SharedDueRow? SharedRow { get; init; }
}

/// <summary>One row that items from several providers share: they give the same key and date, and the row is named <paramref name="What"/>.</summary>
public sealed record SharedDueRow(string Key, DueText What);
