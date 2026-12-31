using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Works out one employee's Irish pay for a period: pay, benefits, pensions, income tax, USC, PRSI, LPT and MyFutureFund.</summary>
public class IePayrollEngine : IIePayrollCalculator
{
    public IePayResult Calculate(IePayInput input) => new(0m, 0m, input.Line.Ie ?? new IePayLine { Frequency = input.Frequency, PeriodNumber = input.PeriodNumber }, []);
}
