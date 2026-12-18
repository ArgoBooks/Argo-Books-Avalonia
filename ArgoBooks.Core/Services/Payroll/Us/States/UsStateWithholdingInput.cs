using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>What a state's withholding class works one pay period's tax out from.</summary>
/// <param name="Rates">The state's figures in force on the pay date; its own formula is read with <c>Rates.Formula&lt;T&gt;()</c>.</param>
/// <param name="Wages">This period's regular wages, already lowered by the deductions this state allows.</param>
/// <param name="SupplementalWages">This period's bonus, already lowered by any of those deductions the regular wages could not absorb.</param>
/// <param name="Form">The employee's certificate for this state: the work state's form, or the home state's when the home state withholds.</param>
/// <param name="FederalW4">The federal W-4, for states that read it.</param>
/// <param name="FederalWithholding">The federal income tax withheld this period, regular and supplemental, for states that let it be deducted.</param>
/// <param name="FederalRegularWithholding">The federal income tax withheld this period on regular wages only, for states that deduct the federal tax on the wages their formula taxes.</param>
/// <param name="YearToDateWages">This state's taxable wages earlier in the year, without this pay.</param>
/// <param name="YearToDateSupplemental">Bonuses paid earlier in the year, without this pay.</param>
/// <param name="IsResident">True when the employee lives in this state.</param>
/// <param name="HomeState">The two-letter code of the state the employee lives in; this state's own code for a resident, so a state can treat residents of particular states differently.</param>
/// <param name="SocialSecurityAndMedicare">The employee's Social Security and Medicare tax on this period's regular wages, for states that let it be deducted.</param>
/// <param name="YearToDateSocialSecurityAndMedicare">The employee's Social Security and Medicare tax earlier in the year, without this pay, for states that cap that deduction for the year.</param>
/// <param name="EarlierRegularWages">This state's regular wages on the period's earlier pay when this pay is a bonus with no regular wages, which the bonus is added to; zero otherwise.</param>
/// <param name="FlatRateAllowed">False when no federal income tax has been withheld from regular wages this pay or earlier this year, so a state that follows federal can't use its flat bonus rate.</param>
/// <param name="CompanyEmployeeCount">The company's active employees, for rules that depend on the employer's size, such as Nebraska's minimum.</param>
public record UsStateWithholdingInput(
    UsStateRates Rates,
    decimal Wages,
    decimal SupplementalWages,
    int PayPeriodsPerYear,
    DateTime PayDate,
    UsStateForm Form,
    UsW4 FederalW4,
    decimal FederalWithholding,
    decimal FederalRegularWithholding,
    decimal YearToDateWages,
    decimal YearToDateSupplemental,
    bool IsResident,
    string HomeState,
    decimal SocialSecurityAndMedicare = 0m,
    decimal YearToDateSocialSecurityAndMedicare = 0m,
    decimal EarlierRegularWages = 0m,
    bool FlatRateAllowed = true,
    int CompanyEmployeeCount = 0);
