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
public record UsPayResult(
    decimal GrossPay,
    IReadOnlyList<UsTaxLine> Taxes,
    IReadOnlyList<UsDeductionLine> Deductions,
    decimal EmployerHsa,
    decimal NetPay,
    decimal SickHoursEarned,
    decimal FederalRegularWithholding);

public interface IUsPayrollCalculator
{
    UsPayResult Calculate(UsPayInput input);
}
