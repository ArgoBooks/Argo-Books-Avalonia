using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>A month's EMP201 as it stands now, to type into eFiling.</summary>
/// <param name="Month">The first day of the month.</param>
/// <param name="Period">The transaction period as SARS writes it, CCYYMM.</param>
/// <param name="Uif">The employees' and the employer's UIF together.</param>
/// <param name="Eti">The month's ETI worked out from the pay runs and what the month before carried forward.</param>
/// <param name="PayePayable">PAYE less the ETI utilised.</param>
/// <param name="Submitted">The mark that the month's EMP201 was submitted, with its PRN, or null.</param>
/// <param name="ChangedSinceSubmitted">The liabilities or ETI figures differ from those saved when the EMP201 was marked submitted, so it needs revising.</param>
public sealed record ZaEmp201Figures(
    DateTime Month, string Period, decimal Paye, decimal Sdl, decimal Uif, decimal PayrollLiability, ZaEtiBalance Eti, decimal PayePayable,
    decimal TotalPayable, PayrollFiledReturn? Submitted, bool ChangedSinceSubmitted);

/// <summary>The monthly employer declaration: its figures from the month's pay runs, and marking it submitted with the PRN SARS gave.</summary>
public static class ZaEmp201
{
    public const int PrnLength = 19;

    public static ZaEmp201Figures For(CompanyData data, DateTime month, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        DateTime first = FirstOf(month);
        decimal paye = Liability(data, first, ZaStatutoryCodes.Paye);
        decimal sdl = Liability(data, first, ZaStatutoryCodes.Sdl);
        decimal uif = Liability(data, first, ZaStatutoryCodes.Uif);

        IReadOnlyList<ZaEtiEmployeeLine> byEmployee = ZaEti.ForCompanyMonth(data, first, editionFor);
        decimal broughtForward = BroughtForward(data, first, editionFor);
        decimal calculated = byEmployee.Sum(l => l.Result.Amount);
        decimal utilised = ZaEti.UtilisedOnLines(data, first);
        var eti = new ZaEtiBalance(first, broughtForward, calculated, utilised, broughtForward + calculated - utilised, byEmployee);

        PayrollFiledReturn? submitted = Submitted(data, first);
        bool changed = submitted != null && SubmittedEti(data, first) is { } saved
                       && (saved.BroughtForward, saved.Calculated, saved.Utilised, saved.CarriedForward, saved.Paye, saved.Sdl, saved.Uif)
                       != (eti.BroughtForward, eti.Calculated, eti.Utilised, eti.CarriedForward, paye, sdl, uif);

        return new ZaEmp201Figures(first, first.ToString("yyyyMM", CultureInfo.InvariantCulture), paye, sdl, uif, paye + sdl + uif, eti,
            paye - utilised, paye - utilised + sdl + uif, submitted, changed);
    }

    /// <summary>Marks the month's EMP201 submitted on the day with the PRN eFiling showed, in place of an earlier mark, and saves its liabilities and ETI so later months bring forward what it declared.</summary>
    public static PayrollFiledReturn MarkSubmitted(CompanyData data, ZaEmp201Figures figures, string prn, DateTime on)
    {
        string reference = prn.Trim();
        if (reference.Length != PrnLength)
        {
            throw new ArgumentException("A PRN is 19 characters.", nameof(prn));
        }

        ZaPayrollFilingRecords records = data.ZaPayrollFilings ??= new ZaPayrollFilingRecords();
        DateTime first = FirstOf(figures.Month);
        string key = Key(first);
        records.Returns.RemoveAll(r => r.Kind == ZaReturnKinds.Emp201 && r.Key == key);
        records.EtiMonths.RemoveAll(m => FirstOf(m.Month) == first);

        var filed = new PayrollFiledReturn { Kind = ZaReturnKinds.Emp201, Key = key, FiledOn = on.Date, Reference = reference };
        records.Returns.Add(filed);
        records.EtiMonths.Add(new ZaEtiMonth
        {
            Month = first,
            BroughtForward = figures.Eti.BroughtForward,
            Calculated = figures.Eti.Calculated,
            Utilised = figures.Eti.Utilised,
            CarriedForward = figures.Eti.CarriedForward,
            Paye = figures.Paye,
            Sdl = figures.Sdl,
            Uif = figures.Uif,
        });
        return filed;
    }

    /// <summary>Takes away the mark that the month's EMP201 was submitted, with the ETI it saved.</summary>
    public static void Unmark(CompanyData data, DateTime month)
    {
        if (data.ZaPayrollFilings is not { } records)
        {
            return;
        }

        DateTime first = FirstOf(month);
        records.Returns.RemoveAll(r => r.Kind == ZaReturnKinds.Emp201 && r.Key == Key(first));
        records.EtiMonths.RemoveAll(m => FirstOf(m.Month) == first);
        if (records.IsEmpty)
        {
            data.ZaPayrollFilings = null;
        }
    }

    public static PayrollFiledReturn? Submitted(CompanyData data, DateTime month) =>
        data.ZaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == ZaReturnKinds.Emp201 && r.Key == Key(FirstOf(month)));

    /// <summary>The liabilities and ETI the month's EMP201 declared when it was marked submitted, or null.</summary>
    public static ZaEtiMonth? SubmittedEti(CompanyData data, DateTime month) =>
        data.ZaPayrollFilings?.EtiMonths.FirstOrDefault(m => FirstOf(m.Month) == FirstOf(month));

    /// <summary>How a submitted mark names the month, such as "2026-12".</summary>
    public static string Key(DateTime month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>The month's employee and employer amounts for one statutory code over every recorded run, voided runs and their reversals together so they cancel.</summary>
    internal static decimal Liability(CompanyData data, DateTime first, string code) =>
        LinesIn(data, first).SelectMany(l => l.Za!.Statutory).Where(s => s.Code == code).Sum(s => s.Employee + s.Employer);

    /// <summary>What the month before carried forward, as its EMP201 declared it once submitted; nothing in March or September, where each six-month ETI period starts.</summary>
    internal static decimal BroughtForward(CompanyData data, DateTime first, Func<DateTime, ZaPayrollRateTable?> editionFor) =>
        first.Month is 3 or 9 ? 0m : ZaEti.Balance(data, first.AddMonths(-1), editionFor).CarriedForward;

    private static IEnumerable<PayRunLine> LinesIn(CompanyData data, DateTime first) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && FirstOf(r.PayDate) == first)
            .SelectMany(r => r.Lines)
            .Where(l => l.Za != null);

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);
}
