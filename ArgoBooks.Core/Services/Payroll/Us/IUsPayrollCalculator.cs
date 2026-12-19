using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>The pay entered for one employee in one pay period.</summary>
public record UsPayAmounts(
    decimal BasePay,
    decimal OvertimeHours,
    decimal OvertimePay,
    decimal SickHours,
    decimal SickPay,
    decimal Bonus);

/// <summary>What one employee's pay period works out to.</summary>
/// <param name="FederalRegularWithholding">The part of the federal income tax withheld on regular wages, without any tax on a bonus.</param>
/// <param name="HomeWithholdingState">The home state whose income tax this pay withheld by reciprocity or a resident credit, which needs a withholding account in Payroll setup; null when only the work state withholds.</param>
public record UsPayResult(
    decimal GrossPay,
    IReadOnlyList<UsTaxLine> Taxes,
    IReadOnlyList<UsDeductionLine> Deductions,
    decimal EmployerHsa,
    decimal NetPay,
    decimal SickHoursEarned,
    decimal FederalRegularWithholding,
    string? HomeWithholdingState = null);

public interface IUsPayrollCalculator
{
    UsPayResult Calculate(UsPayInput input);
}
