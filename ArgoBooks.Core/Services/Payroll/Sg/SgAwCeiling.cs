using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The cap on the additional wages CPF is paid on: the annual ceiling less the year's ordinary wages subject to CPF, per employee, employer and calendar year.</summary>
public static class SgAwCeiling
{
    /// <summary>The ceiling left for this month's additional wages, estimated as CPF asks at every AW payment.</summary>
    /// <param name="owSubjectEarlier">Ordinary wages subject to CPF in the earlier months of the year, each after the OW ceiling.</param>
    /// <param name="owSubjectThisMonth">This month's ordinary wages, counted for every month left.</param>
    /// <param name="monthsLeftIncludingThis">This month and the rest of the year, or up to the month of the last day when one is set.</param>
    /// <param name="awSubjectEarlier">Additional wages earlier this year that have had CPF, top-ups included; all of them when a recompute this month tops the rest up first.</param>
    public static decimal Estimate(SgCpfRates cpf, decimal owSubjectEarlier, decimal owSubjectThisMonth, int monthsLeftIncludingThis, decimal awSubjectEarlier) =>
        Math.Max(0m, cpf.AnnualCeiling - owSubjectEarlier - Math.Min(owSubjectThisMonth, cpf.OwCeiling) * monthsLeftIncludingThis - awSubjectEarlier);

    /// <summary>The ceiling worked out again from the ordinary wages actually subject to CPF, as CPF asks in December or the last month of employment.</summary>
    /// <param name="months">Every month of the year with this employer, up to and including the month the recompute is made in.</param>
    public static SgAwRecompute Recompute(SgCpfRates cpf, IReadOnlyList<SgCpfMonth> months) =>
        Recompute(cpf, months, Math.Max(0m, cpf.AnnualCeiling - months.Sum(m => Math.Min(m.Ow, cpf.OwCeiling))));

    /// <summary>Shares the ceiling among the months' additional wages in the order they were paid, as CPF's AW Examples 11 and 14 do, giving the CPF still owed and any paid above it.</summary>
    /// <param name="ceiling">The year's AW ceiling, before any additional wages are taken off it.</param>
    public static SgAwRecompute Recompute(SgCpfRates cpf, IReadOnlyList<SgCpfMonth> months, decimal ceiling)
    {
        var topUps = new List<SgAwTopUpMonth>();
        decimal left = Math.Max(ceiling, 0m);
        decimal owedTotal = 0m, owedEmployee = 0m, overpaid = 0m;
        decimal roundedTotal = 0m, roundedEmployee = 0m;
        foreach (SgCpfMonth month in months.OrderBy(m => m.Month))
        {
            decimal share = Math.Min(Math.Max(month.Aw, 0m), left);
            left -= share;
            if (share == month.AwSubject)
                continue;

            decimal bandWages = month.Ow + month.Aw;
            decimal owSubject = Math.Min(month.Ow, cpf.OwCeiling);
            (decimal paidTotal, decimal paidEmployee) = SgCpf.Exact(cpf, month.Rate, bandWages, owSubject + month.AwSubject);
            (decimal dueTotal, decimal dueEmployee) = SgCpf.Exact(cpf, month.Rate, bandWages, owSubject + share);
            if (share < month.AwSubject)
            {
                overpaid += paidTotal - dueTotal;
                continue;
            }

            // CPF rounds the whole shortfall once, so each month's part is the change in the rounded running total.
            owedTotal += dueTotal - paidTotal;
            owedEmployee += dueEmployee - paidEmployee;
            decimal total = SgCpf.Dollars(owedTotal) - roundedTotal;
            decimal employee = Math.Floor(owedEmployee) - roundedEmployee;
            roundedTotal += total;
            roundedEmployee += employee;
            if (total != 0m || employee != 0m)
                topUps.Add(new SgAwTopUpMonth { Month = month.Month, Total = total, Employee = employee });
        }

        return new SgAwRecompute(topUps, SgCpf.Dollars(overpaid));
    }
}
