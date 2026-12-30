using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>When CPF, the IR21, the IR8A and an IR21 directive's tax are due, and the interest on CPF paid late.</summary>
public static class SgDueDays
{
    public static DateTime CpfDue(SgCpfRates cpf, DateTime wageMonth, IReadOnlyList<SgPublicHoliday> holidays) => wageMonth;

    public static DateTime Ir21Due(DateTime lastDay) => lastDay;

    public static DateTime Ir8aDue(SgIr8aRules ir8a, int year) => new(year, 1, 1);

    public static DateTime DirectivePayBy(SgIr21Rules ir21, DateTime directiveOn) => directiveOn;

    public static decimal LateInterest(SgCpfRates cpf, decimal cpfAmount, DateTime wageMonth, DateTime paidOn) => 0m;
}
