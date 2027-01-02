using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>What one state's local tax class works one pay period's local taxes out from.</summary>
/// <param name="Rates">The whole edition, for the collectors and any other area the rules refer to.</param>
/// <param name="HomeAreas">The areas of this state chosen for where the employee lives; empty when none is chosen.</param>
/// <param name="WorkAreas">The areas of this state chosen for where the employee works; empty when none is chosen.</param>
/// <param name="Wages">This period's regular wages, already lowered by the deductions this state allows for local tax.</param>
/// <param name="SupplementalWages">This period's bonus, already lowered by any of those deductions the regular wages could not absorb.</param>
/// <param name="StateWithholding">This state's income tax withheld this period, before the employee's additional withholding; zero when the state withholds nothing.</param>
/// <param name="StateWages">This state's taxable wages this period, regular and supplemental.</param>
/// <param name="YearToDate">The employee's year so far, for local taxes with yearly caps such as Kentucky's.</param>
/// <param name="Form">The employee's local certificate for this state from <c>UsEmployee.LocalForms</c>, or null when they have none.</param>
/// <param name="Setup">The company's payroll setup, for rules that depend on the company having an account with a collector.</param>
/// <param name="Reciprocity">True when the home state withholds instead of the work state under a reciprocity agreement.</param>
/// <param name="GrossWages">This period's regular and supplemental pay and taxed tips, cash tips included, before any pre-tax deduction, for taxes on total compensation such as St. Louis' payroll expense tax; null when unknown, which falls back to the local wages.</param>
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
    UsYearToDate YearToDate,
    UsStateForm? Form,
    UsPayrollSetup? Setup,
    bool Reciprocity = false,
    decimal? GrossWages = null);
