using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>South Africa's tax year, 1 March to the end of February, named by the year it ends as SARS names it (2027 is 2026/27).</summary>
public static class ZaTaxYear
{
    public static int For(DateTime date) => date.Month >= 3 ? date.Year + 1 : date.Year;

    public static DateTime Start(int taxYear) => new(taxYear - 1, 3, 1);

    public static DateTime End(int taxYear) => new DateTime(taxYear, 3, 1).AddDays(-1);

    /// <summary>The age on the tax year's last day, which decides the rebates and medical credits, or -1 when the birth date is unknown.</summary>
    public static int AgeAtYearEnd(DateTime? born, int taxYear)
    {
        if (born is not { } birth)
        {
            return -1;
        }

        DateTime end = End(taxYear);
        int age = end.Year - birth.Year;
        return birth.Date > end.AddYears(-age) ? age - 1 : age;
    }

    /// <summary>The pays in a tax year that SARS's tables divide by.</summary>
    public static int PeriodsInYear(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Monthly => 12,
        PayFrequency.Biweekly => 26,
        PayFrequency.Weekly => 52,
        _ => throw new ZaPayrollNotSupportedException(NoTwiceMonthlyTables),
    };

    /// <summary>The year as SARS writes it, such as 2026/27.</summary>
    public static string Label(int taxYear) => $"{taxYear - 1:D4}/{taxYear % 100:D2}";

    internal const string NoTwiceMonthlyTables = "SARS has no tax tables for pay twice a month, so South African staff are paid weekly, fortnightly or monthly.";
}
