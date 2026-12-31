using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>Which of the offered dividing dates a choice is.</summary>
public enum DividingDateKind
{
    EndOfLastFinancialYear,
    EndOfLastQuarter,
    EndOfLastMonth
}

/// <summary>A dividing date the send window offers.</summary>
public sealed record DividingDateChoice(DividingDateKind Kind, DateTime Date);

/// <summary>The dividing dates the send window offers (design section 4), in the order it lists them, with the default first.</summary>
public static class DividingDates
{
    /// <summary>For six months after a financial year ends its last day is the default; after that the end of the last quarter is.</summary>
    public static IReadOnlyList<DividingDateChoice> Offered(CompanyData? data, DateTime today)
    {
        today = today.Date;
        var yearStart = FinancialYear.For(data).StartOn(today);
        var yearEnd = yearStart.AddDays(-1);
        var monthEnd = new DateTime(today.Year, today.Month, 1).AddDays(-1);

        // Quarters run from the start of the financial year, so a year starting in April has quarters ending in June, September, December and March.
        var quarterEnd = yearEnd;
        for (var k = 1; yearStart.AddMonths(3 * k).AddDays(-1) < today; k++)
            quarterEnd = yearStart.AddMonths(3 * k).AddDays(-1);

        var year = new DividingDateChoice(DividingDateKind.EndOfLastFinancialYear, yearEnd);
        var quarter = new DividingDateChoice(DividingDateKind.EndOfLastQuarter, quarterEnd);
        var month = new DividingDateChoice(DividingDateKind.EndOfLastMonth, monthEnd);
        return today <= yearEnd.AddMonths(6) ? [year, quarter, month] : [quarter, year, month];
    }
}
