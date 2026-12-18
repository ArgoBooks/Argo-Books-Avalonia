using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>What one state's local tax class works one pay period's local taxes out from.</summary>
/// <param name="Rates">The whole edition, for the collectors and any other area the rules refer to.</param>
/// <param name="HomeAreas">The areas of this state chosen for where the employee lives.</param>
/// <param name="WorkAreas">The areas of this state chosen for where the employee works.</param>
/// <param name="Wages">This period's regular wages, already lowered by the deductions this state allows for local tax.</param>
/// <param name="SupplementalWages">This period's bonus, already lowered by any of those deductions the regular wages could not absorb.</param>
/// <param name="StateWithholding">This state's income tax withheld this period, before the employee's additional withholding; zero when the state withholds nothing.</param>
/// <param name="StateWages">This state's taxable wages this period, regular and supplemental.</param>
/// <param name="YearToDate">The employee's year so far, for local taxes with yearly caps such as Kentucky's.</param>
public record UsLocalTaxInput(
    UsPayrollRateTable Rates,
    Employee Employee,
    IReadOnlyList<UsLocalAreaRates> HomeAreas,
    IReadOnlyList<UsLocalAreaRates> WorkAreas,
    decimal Wages,
    decimal SupplementalWages,
    int PayPeriodsPerYear,
    DateTime PayDate,
    decimal StateWithholding,
    decimal StateWages,
    UsYearToDate YearToDate);
