using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>Everything one employee's pay for one period is worked out from.</summary>
/// <param name="Rates">The edition covering <paramref name="PayDate"/>.</param>
/// <param name="YearToDate">What the employee was already paid and charged this calendar year, without this pay.</param>
/// <param name="CompanyEmployeeCount">The company's employee count, which some state programs exempt small employers by.</param>
/// <param name="PriorYearSocialSecurityWages">Last year's Social Security wages from this company, which decide whether a pre-tax catch-up is allowed.</param>
public record UsPayInput(
    Employee Employee,
    UsPayAmounts Amounts,
    DateTime PayDate,
    int PayPeriodsPerYear,
    UsPayrollSetup? Setup,
    UsPayrollRateTable Rates,
    UsYearToDate YearToDate,
    int CompanyEmployeeCount,
    decimal PriorYearSocialSecurityWages);
