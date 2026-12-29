using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>
/// Works out one employee's month: gross pay, then PF and ESI, the work state's Professional Tax and Labour Welfare Fund,
/// and last the income tax, which depends on the others.
/// </summary>
public class IndiaPayrollEngine : IIndiaPayrollCalculator
{
    public IndiaPayResult Calculate(IndiaPayInput input)
    {
        IndiaWageBreakdown wages = IndiaWages.For(input);
        decimal gross = wages.Gross;

        var statutory = new List<IndiaStatutoryLine>();
        statutory.AddRange(IndiaSocialSecurity.Calculate(input, wages));
        statutory.AddRange(IndiaStateLevies.Calculate(input, gross, IndiaStateLevies.ContextFor(input, wages)));
        statutory.AddRange(IndiaSalaryTds.Calculate(input, wages, statutory));

        return new IndiaPayResult(gross, statutory, gross - statutory.Sum(s => s.Employee)) { Wages = wages };
    }

    public void SettleRun(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, IndiaPayrollRateTable rates) =>
        IndiaSocialSecurity.SettleRun(run, earlierThisWageMonth, rates);
}
