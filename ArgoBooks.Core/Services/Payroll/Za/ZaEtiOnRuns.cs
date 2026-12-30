using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Puts the Employment Tax Incentive on a pay run as it is approved, so what the month's runs owe SARS is always what its EMP201 says to pay.</summary>
public static class ZaEtiOnRuns
{
    /// <summary>The employer amount of the run's ETI line: the change the run makes to the month's ETI utilised so far, negative when it claims more and positive when it gives some back.</summary>
    /// <remarks>The month can take as much ETI as it has brought forward and calculated, including this run's pay, but never more than its PAYE.</remarks>
    public static decimal AmountFor(CompanyData data, PayRun run, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        DateTime month = new(run.PayDate.Year, run.PayDate.Month, 1);
        List<PayRunLine> lines = run.Lines.Where(l => l.Za != null).ToList();

        // A recorded run is already in the month's figures, so only its own ETI line is taken out of what the month has used.
        bool recorded = run.Status != PayRunStatus.Draft && data.PayRuns.Contains(run);
        decimal ownLines = recorded ? -EtiLines(lines).Sum(s => s.Employer) : 0m;

        decimal available = ZaEmp201.BroughtForward(data, month, editionFor)
                            + ZaEti.ForCompanyMonth(data, month, editionFor, recorded ? null : lines).Sum(l => l.Result.Amount);
        decimal paye = ZaEmp201.Liability(data, month, ZaStatutoryCodes.Paye) + (recorded ? 0m : PayeOf(lines));
        decimal target = Math.Max(0m, Math.Min(available, paye));
        decimal utilisedSoFar = ZaEti.UtilisedOnLines(data, month) - ownLines;
        return utilisedSoFar - target;
    }

    /// <summary>Gives the run its ETI line in place of any it had, on the line with the most PAYE (the first of them on a tie), or none when the amount is nothing.</summary>
    public static void Apply(CompanyData data, PayRun run, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        decimal amount = AmountFor(data, run, editionFor);
        List<PayRunLine> lines = run.Lines.Where(l => l.Za != null).ToList();
        foreach (PayRunLine line in lines)
        {
            line.Za!.Statutory.RemoveAll(s => s.Code == ZaStatutoryCodes.Eti);
        }

        if (amount == 0m || lines.MaxBy(l => PayeOf([l])) is not { } most)
        {
            return;
        }

        List<PayrollStatutoryLine> statutory = most.Za!.Statutory;
        int afterSars = statutory.FindLastIndex(s => s.AgencyId == ZaStatutoryCodes.SarsAgency) + 1;
        statutory.Insert(afterSars, new PayrollStatutoryLine
        {
            Code = ZaStatutoryCodes.Eti,
            Name = ZaStatutoryCodes.EtiName,
            AgencyId = ZaStatutoryCodes.SarsAgency,
            AgencyName = ZaStatutoryCodes.SarsName,
            Employer = amount,
        });
    }

    private static IEnumerable<PayrollStatutoryLine> EtiLines(IEnumerable<PayRunLine> lines) =>
        lines.SelectMany(l => l.Za!.Statutory).Where(s => s.Code == ZaStatutoryCodes.Eti);

    private static decimal PayeOf(IEnumerable<PayRunLine> lines) =>
        lines.SelectMany(l => l.Za!.Statutory).Where(s => s.Code == ZaStatutoryCodes.Paye).Sum(s => s.Employee + s.Employer);
}
