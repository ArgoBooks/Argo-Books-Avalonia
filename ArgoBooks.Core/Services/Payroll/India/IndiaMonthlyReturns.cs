using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>A month's PF or ESI return: what it covers, when it is due, and whether it was filed.</summary>
/// <param name="Form">The ECR or the ESI contributions.</param>
/// <param name="Month">The first day of the wage month.</param>
/// <param name="Filed">The return marked as filed in Argo Books, or null.</param>
/// <param name="PaidOn">The day the month's payment was recorded as paid, or null while any of it is owed.</param>
public sealed record IndiaMonthlyReturn(IndiaPayrollReturnKind Form, DateTime Month, decimal Amount, int Members, DateTime Due, IndiaFiledPayrollReturn? Filed, DateTime? PaidOn,
    IndiaStatutoryPayment? Payment)
{
    /// <summary>True once marked as filed or paid, since both portals make the challan from the uploaded return.</summary>
    public bool IsFiled => Filed != null || PaidOn != null;

    public DateTime? FiledOn => Filed?.FiledOn ?? PaidOn;

    /// <summary>The TRRN or challan number from the filing, or else from the payment.</summary>
    public string? Reference => Filed?.Reference is { Length: > 0 } filed ? filed : Payment?.Reference;
}

/// <summary>A filing <see cref="IndiaMonthlyReturns.MarkFiled"/> made, with the one it replaced, so it can be undone.</summary>
public sealed record IndiaFilingMarked(IndiaFiledPayrollReturn Filing, IndiaFiledPayrollReturn? Replaced);

/// <summary>The monthly PF return (the ECR) and ESI contribution upload for each wage month, and marking them as filed.</summary>
public static class IndiaMonthlyReturns
{
    /// <summary>The lines of the recorded pay runs for the wage month, leaving out a voided run and its reversal, which cancel.</summary>
    public static IEnumerable<PayRunLine> LinesFor(CompanyData data, DateTime wageMonth) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 })
            .OrderBy(r => r.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.India != null && WageMonthOf(r, l) == wageMonth.Date));

    /// <summary>The first day of the month the line's wages are for.</summary>
    public static DateTime WageMonthOf(PayRun run, PayRunLine line) =>
        line.India is { WageMonth: var month } && month != default ? new DateTime(month.Year, month.Month, 1) : new DateTime(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);

    /// <summary>The wage months of the tax year starting on <paramref name="taxYearStart"/> that owe PF or ESI, latest first.</summary>
    public static List<DateTime> Months(CompanyData data, DateTime taxYearStart) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 })
            .SelectMany(r => r.Lines.Where(l => l.India?.Statutory.Any(s => s.AgencyId is IndiaStatutoryCodes.Epfo or IndiaStatutoryCodes.Esic) == true)
                .Select(l => WageMonthOf(r, l)))
            .Where(m => m >= taxYearStart && m < taxYearStart.AddYears(1))
            .Distinct()
            .OrderDescending()
            .ToList();

    /// <summary>The month's return, or null when nobody's pay that month owes the body.</summary>
    public static IndiaMonthlyReturn? For(CompanyData data, IndiaPayrollReturnKind form, DateTime month)
    {
        string agency = AgencyOf(form);
        var runs = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 })
            .Where(r => r.Lines.Any(l => l.India?.Statutory.Any(s => s.AgencyId == agency) == true && WageMonthOf(r, l) == month.Date))
            .ToList();
        if (runs.Count == 0)
        {
            return null;
        }

        List<IndiaStatutoryLine> lines = LinesFor(data, month).SelectMany(l => l.India!.Statutory).Where(s => s.AgencyId == agency).ToList();
        int members = LinesFor(data, month).Where(l => l.India!.Statutory.Any(s => s.AgencyId == agency)).Select(l => l.EmployeeId).Distinct().Count();
        List<Expense?> paid = runs
            .Select(r => r.IndiaRemittanceExpenseIds?.GetValueOrDefault(agency) is { Length: > 0 } id ? data.Expenses.FirstOrDefault(e => e.Id == id) : null)
            .ToList();
        Expense? latest = paid.All(e => e != null) ? paid.MaxBy(e => e!.Date) : null;
        IndiaFiledPayrollReturn? filed = data.IndiaPayrollFilings?.Returns.FirstOrDefault(f => f.Kind == form && f.Key == Key(month));
        return new IndiaMonthlyReturn(form, month.Date, lines.Sum(s => s.Employee + s.Employer), members, DueOf(month), filed, latest?.Date,
            latest == null ? null : data.IndiaPayrollFilings?.Payments.FirstOrDefault(p => p.ExpenseId == latest.Id));
    }

    /// <summary>Both are due fifteen days after the wage month ends, under the EPF Scheme 2026 and the ESI (General) Regulations 2026.</summary>
    public static DateTime DueOf(DateTime month) => new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(14);

    public static string AgencyOf(IndiaPayrollReturnKind form) => form == IndiaPayrollReturnKind.Ecr ? IndiaStatutoryCodes.Epfo : IndiaStatutoryCodes.Esic;

    /// <summary>How a filed mark names the wage month, such as "2026-12".</summary>
    public static string Key(DateTime month) => month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Marks the month's return as filed on the day, with the number the portal gave, in place of an earlier mark.</summary>
    public static IndiaFilingMarked MarkFiled(CompanyData data, IndiaPayrollReturnKind form, DateTime month, DateTime filedOn, string? reference)
    {
        IndiaPayrollFilingRecords records = IndiaSalaryTdsReturns.Records(data);
        string key = Key(month);
        IndiaFiledPayrollReturn? replaced = records.Returns.FirstOrDefault(f => f.Kind == form && f.Key == key);
        if (replaced != null)
        {
            records.Returns.Remove(replaced);
        }

        var filing = new IndiaFiledPayrollReturn { Kind = form, Key = key, FiledOn = filedOn.Date, Reference = reference?.Trim() ?? string.Empty };
        records.Returns.Add(filing);
        return new IndiaFilingMarked(filing, replaced);
    }

    /// <summary>Takes back what <see cref="MarkFiled"/> did.</summary>
    public static void Undo(CompanyData data, IndiaFilingMarked marked)
    {
        if (data.IndiaPayrollFilings is not { } records)
        {
            return;
        }

        records.Returns.RemoveAll(f => ReferenceEquals(f, marked.Filing));
        if (marked.Replaced != null)
        {
            records.Returns.Add(marked.Replaced);
        }

        IndiaSalaryTdsReturns.Tidy(data);
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, IndiaFilingMarked marked)
    {
        IndiaPayrollFilingRecords records = IndiaSalaryTdsReturns.Records(data);
        if (marked.Replaced != null)
        {
            records.Returns.RemoveAll(f => ReferenceEquals(f, marked.Replaced));
        }

        records.Returns.Add(marked.Filing);
    }
}
