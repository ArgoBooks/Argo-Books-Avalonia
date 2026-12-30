using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Works out the Skills Development Levy, which the employer alone pays on each line, following SARS's guides in taking it after the retirement deduction.</summary>
public static class ZaSdl
{
    /// <summary>The remuneration the levy is worked on.</summary>
    /// <param name="learnershipPay">Pay under a registered learnership, which the Skills Development Act leaves out.</param>
    public static decimal Base(decimal remuneration, decimal retirementDeduction, decimal learnershipPay) =>
        Math.Max(0m, remuneration - retirementDeduction - learnershipPay);

    /// <param name="registered">False for a business that isn't registered for the levy, which then pays none.</param>
    public static decimal ForLine(decimal remuneration, decimal retirementDeduction, decimal learnershipPay, bool registered, ZaSdlRates r) =>
        registered ? Math.Round(Base(remuneration, retirementDeduction, learnershipPay) * r.Rate, 2, MidpointRounding.AwayFromZero) : 0m;
}
