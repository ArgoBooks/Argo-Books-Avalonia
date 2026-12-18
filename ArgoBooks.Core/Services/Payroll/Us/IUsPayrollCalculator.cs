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
public record UsPayResult(
    decimal GrossPay,
    IReadOnlyList<UsTaxLine> Taxes,
    IReadOnlyList<UsDeductionLine> Deductions,
    decimal EmployerHsa,
    decimal NetPay,
    decimal SickHoursEarned);

public interface IUsPayrollCalculator
{
    UsPayResult Calculate(UsPayInput input);
}
