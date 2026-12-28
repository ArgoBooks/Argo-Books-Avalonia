namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>India's tax year, 1 April to 31 March, which payroll editions, year-to-date figures and the yearly statements follow.</summary>
public static class IndiaTaxYear
{
    public static DateTime Start(DateTime date) => new(date.Month >= 4 ? date.Year : date.Year - 1, 4, 1);

    public static DateTime End(DateTime date) => Start(date).AddYears(1).AddDays(-1);

    /// <summary>The year as Indian forms write it, such as 2026-27.</summary>
    public static string Label(DateTime date)
    {
        int start = Start(date).Year;
        return $"{start:D4}-{(start + 1) % 100:D2}";
    }
}
