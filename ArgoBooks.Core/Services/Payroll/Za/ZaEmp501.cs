using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>One month of a reconciliation: its EMP201's liabilities and ETI utilised, and what was paid to SARS for it.</summary>
/// <param name="Month">The first day of the month.</param>
/// <param name="Uif">The employees' and the employer's UIF together.</param>
public sealed record ZaEmp501Month(DateTime Month, decimal Paye, decimal Sdl, decimal Uif, decimal Eti, decimal Paid);

/// <summary>An EMP501 reconciliation: the months' EMP201s and payments against the certificates' totals, with each difference in a sentence.</summary>
/// <param name="Period">"08" for the interim reconciliation (March to August), "02" for the annual one.</param>
public sealed record ZaEmp501Summary(
    int TaxYear, string Period, IReadOnlyList<ZaEmp501Month> Months, decimal CertificatePaye, decimal CertificateSdl, decimal CertificateUif,
    IReadOnlyList<string> Differences);

/// <summary>Checks a reconciliation period's EMP201s against the payments to SARS and the tax certificates before the EMP501 goes in.</summary>
public static class ZaEmp501
{
    public const string PayeMore = "PAYE on certificates is R{0} more than on the EMP201s for {1}.";
    public const string PayeLess = "PAYE on certificates is R{0} less than on the EMP201s for {1}.";
    public const string SdlMore = "SDL on certificates is R{0} more than on the EMP201s for {1}.";
    public const string SdlLess = "SDL on certificates is R{0} less than on the EMP201s for {1}.";
    public const string UifMore = "UIF on certificates is R{0} more than on the EMP201s for {1}.";
    public const string UifLess = "UIF on certificates is R{0} less than on the EMP201s for {1}.";
    public const string PaidMore = "Paid to SARS for {1} is R{0} more than the EMP201.";
    public const string PaidLess = "Paid to SARS for {1} is R{0} less than the EMP201.";

    public const string Interim = "08";
    public const string Annual = "02";

    /// <param name="certificates">The period's certificates as built for e@syFile; null works their PAYE, SDL and UIF out from the same pay lines and each employee's figures from before Argo Books.</param>
    /// <param name="t">Translates the difference sentences; null keeps them in English.</param>
    /// <param name="culture">Names the months and writes the amounts; null uses the invariant culture.</param>
    public static ZaEmp501Summary Summary(CompanyData data, int taxYear, string period, Func<DateTime, ZaPayrollRateTable?> editionFor,
        IReadOnlyList<ZaCertificate>? certificates = null, ITranslationProvider? t = null, CultureInfo? culture = null)
    {
        int count = period switch
        {
            Interim => 6,
            Annual => 12,
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, "The period is 08 for the interim reconciliation or 02 for the annual one."),
        };
        culture ??= CultureInfo.InvariantCulture;
        t ??= DefaultTranslationProvider.Instance;

        DateTime start = ZaTaxYear.Start(taxYear);
        List<ZaEmp501Month> months = Enumerable.Range(0, count)
            .Select(i => start.AddMonths(i))
            .Select(month =>
            {
                ZaEmp201Figures emp201 = ZaEmp201.For(data, month, editionFor);
                return new ZaEmp501Month(month, emp201.Paye, emp201.Sdl, emp201.Uif, emp201.Eti.Utilised, PaidToSars(data, month));
            })
            .ToList();

        // SARS reconciles severance tax (4115) with the PAYE on the EMP201s, as the pay lines carry it.
        (decimal paye, decimal sdl, decimal uif) = certificates == null
            ? FromLines(data, taxYear, start, start.AddMonths(count))
            : (certificates.Sum(c => c.Paye + c.Severance), certificates.Sum(c => c.Sdl), certificates.Sum(c => c.Uif));

        // Pay from before Argo Books is on the certificates but on no EMP201 Argo Books made, so it is left out of the comparison only.
        List<ZaBeforeArgo> before = BeforeArgo(data, taxYear, certificates);
        decimal beforePaye = before.Sum(b => b.Paye), beforeSdl = before.Sum(b => b.Sdl), beforeUif = before.Sum(b => 2m * b.UifEmployee);

        // A certificate covers the whole period, so a difference is named for its last month, the EMP201 the period's figures end on.
        string last = MonthText(months[^1].Month, t, culture);
        var differences = new List<string>();
        Compare(differences, paye - beforePaye - months.Sum(m => m.Paye), PayeMore, PayeLess, last, t, culture);
        Compare(differences, sdl - beforeSdl - months.Sum(m => m.Sdl), SdlMore, SdlLess, last, t, culture);
        Compare(differences, uif - beforeUif - months.Sum(m => m.Uif), UifMore, UifLess, last, t, culture);
        foreach (ZaEmp501Month month in months)
        {
            Compare(differences, month.Paid - (month.Paye + month.Sdl + month.Uif - month.Eti), PaidMore, PaidLess,
                MonthText(month.Month, t, culture), t, culture);
        }

        return new ZaEmp501Summary(taxYear, period, months, paye, sdl, uif, differences);
    }

    private static string MonthText(DateTime month, ITranslationProvider t, CultureInfo culture) =>
        $"{t.Translate(month.ToString("MMMM", culture))} {month.Year.ToString(culture)}";

    private static void Compare(List<string> differences, decimal difference, string more, string less, string month, ITranslationProvider t, CultureInfo culture)
    {
        if (difference != 0m)
        {
            differences.Add(string.Format(culture, t.Translate(difference > 0m ? more : less), Math.Abs(difference).ToString("#,##0.00", culture), month));
        }
    }

    /// <summary>What the month's SARS payments came to, while each payment's expense is still in the books.</summary>
    private static decimal PaidToSars(CompanyData data, DateTime month) =>
        (data.ZaPayrollFilings?.Payments ?? [])
        .Where(p => p.AgencyId == ZaStatutoryCodes.SarsAgency && p.PeriodStart.Year == month.Year && p.PeriodStart.Month == month.Month
                    && data.Expenses.Any(e => e.Id == p.ExpenseId))
        .Sum(p => p.Amount);

    /// <summary>The certificates' PAYE (4102), SDL (4142) and UIF (4141) as the certificates are built: the period's pay lines plus the figures from before Argo Books.</summary>
    private static (decimal Paye, decimal Sdl, decimal Uif) FromLines(CompanyData data, int taxYear, DateTime from, DateTime until)
    {
        List<PayrollStatutoryLine> statutory = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= from && r.PayDate.Date < until)
            .SelectMany(r => r.Lines)
            .SelectMany(l => l.Za?.Statutory ?? [])
            .ToList();
        List<ZaBeforeArgo> before = BeforeArgo(data, taxYear, null);

        decimal Sum(string code) => statutory.Where(s => s.Code == code).Sum(s => s.Employee + s.Employer);
        return (Sum(ZaStatutoryCodes.Paye) + before.Sum(b => b.Paye),
                Sum(ZaStatutoryCodes.Sdl) + before.Sum(b => b.Sdl),
                Sum(ZaStatutoryCodes.Uif) + before.Sum(b => 2m * b.UifEmployee));
    }

    /// <summary>The tax year's figures from before Argo Books, of the employees the certificates are for when they are given, else of everyone.</summary>
    private static List<ZaBeforeArgo> BeforeArgo(CompanyData data, int taxYear, IReadOnlyList<ZaCertificate>? certificates) =>
        data.Employees
            .Where(e => certificates == null || certificates.Any(c => c.EmployeeId == e.Id))
            .Select(e => e.Za?.BeforeArgo)
            .OfType<ZaBeforeArgo>()
            .Where(b => b.TaxYear == taxYear)
            .ToList();
}
