using ArgoBooks.Core.Models.Payroll.Sg;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The CPF table and age band that apply to an employee's month, with its rates as percents.</summary>
/// <param name="Band">The band's label, such as "Above 60 to 65".</param>
public record SgCpfRate(string TableId, string Band, decimal Employer, decimal Employee, decimal PhaseIn);

/// <summary>One month's CPF: the wages it was paid on after the ceilings, and the total and employee share.</summary>
public record SgCpfAmount(decimal OwSubject, decimal AwSubject, decimal Total, decimal Employee)
{
    public decimal Employer => Total - Employee;
}

/// <summary>A month of the year as the AW ceiling's recompute at the year's end needs it.</summary>
public record SgCpfMonth(DateTime Month, decimal Ow, decimal Aw, decimal AwSubject, decimal Total, decimal Employee, SgCpfRate Rate);

/// <summary>The year's AW ceiling worked out again: CPF still owed on earlier months, and any CPF paid above the ceiling.</summary>
public record SgAwRecompute(IReadOnlyList<SgAwTopUpMonth> TopUps, decimal Excess);

/// <summary>One fund's amount for the month, its Mendaki part for MBMF, and the body it is paid to.</summary>
public record SgFundAmount(SgFund Fund, decimal Amount, decimal Mendaki, string AgencyId);

/// <summary>What an identity number looks like: its type, whether its shape is right, and whether its check letter matches, null where there's no check.</summary>
public record SgIdCheck(SgIdType? Type, bool Shape, bool? CheckLetter);
