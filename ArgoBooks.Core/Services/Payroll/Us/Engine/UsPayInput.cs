using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>Everything one employee's pay for one period is worked out from.</summary>
/// <param name="Rates">The edition covering <paramref name="PayDate"/>.</param>
/// <param name="YearToDate">What the employee was already paid and charged this calendar year, without this pay.</param>
/// <param name="CompanyEmployeeCount">The company's employee count, which some state programs exempt small employers by.</param>
/// <param name="PriorYearSocialSecurityWages">Last year's Social Security wages from this company, which decide whether a pre-tax catch-up is allowed.</param>
/// <param name="PeriodRegularPay">The employee's latest regular pay for this period or the one before, paid in the same calendar year, which a bonus on its own check is added to; null when there is none.</param>
public record UsPayInput(
    Employee Employee,
    UsPayAmounts Amounts,
    DateTime PayDate,
    int PayPeriodsPerYear,
    UsPayrollSetup? Setup,
    UsPayrollRateTable Rates,
    UsYearToDate YearToDate,
    int CompanyEmployeeCount,
    decimal PriorYearSocialSecurityWages,
    UsRegularPay? PeriodRegularPay = null);

/// <summary>One earlier pay's regular wages subject to federal income tax, and the federal tax withheld from them.</summary>
/// <param name="StateWages">That pay's regular wages for each state's income tax, by state code; a state missing here takes the federal wages.</param>
public record UsRegularPay(decimal FederalWages, decimal FederalWithholding, IReadOnlyDictionary<string, decimal>? StateWages = null);
