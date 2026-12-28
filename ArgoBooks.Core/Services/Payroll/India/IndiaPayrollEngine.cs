using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>
/// Works out one employee's month: gross pay, then PF and ESI, the work state's Professional Tax and Labour Welfare Fund,
/// and last the income tax, which depends on the others.
/// </summary>
public class IndiaPayrollEngine : IIndiaPayrollCalculator
{
    public IndiaPayResult Calculate(IndiaPayInput input)
    {
        decimal gross = GrossPay(input);

        var statutory = new List<IndiaStatutoryLine>();
        statutory.AddRange(IndiaSocialSecurity.Calculate(input, gross));
        statutory.AddRange(IndiaStateLevies.Calculate(input, gross));
        statutory.AddRange(IndiaSalaryTds.Calculate(input, gross, statutory));

        return new IndiaPayResult(gross, statutory, gross - statutory.Sum(s => s.Employee));
    }

    private static decimal GrossPay(IndiaPayInput input) => input.Line.BasePay + input.Line.Bonus;
}
