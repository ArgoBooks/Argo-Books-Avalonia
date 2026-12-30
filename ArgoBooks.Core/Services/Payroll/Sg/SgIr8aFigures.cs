using ArgoBooks.Core.Models.Payroll.Sg;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>One employee's IR8A for a year: the particulars and every box, in dollars and cents until <see cref="Rounded"/>.</summary>
/// <param name="BenefitsInKind">The Appendix 8A total, IR8A d8.</param>
/// <param name="Donations">Mendaki, SINDA, CDAC, ECF and Community Chest taken from pay.</param>
/// <param name="MosqueBuildingFund">The Mosque Building and Religious Education part of MBMF.</param>
/// <param name="ExcessCpf">IR8A d6.</param>
/// <param name="OnIr21">The year's income went on an IR21, which leaves the employee out of the IR8A file.</param>
public sealed record SgIr8aFigures(
    string EmployeeId,
    string Name,
    SgIdType IdType,
    string IdNumber,
    SgSex Sex,
    DateTime? DateOfBirth,
    string Designation,
    string Address,
    string PostalCode,
    string BankName,
    DateTime? Commencement,
    DateTime? Cessation,
    decimal Salary,
    decimal Bonus,
    decimal DirectorFees,
    decimal Allowances,
    decimal Commission,
    decimal LumpSum,
    decimal LossOfOffice,
    decimal Pension,
    decimal BenefitsInKind,
    decimal EmployeeCpf,
    decimal Donations,
    decimal MosqueBuildingFund,
    decimal ExcessCpf,
    bool OnIr21)
{
    /// <summary>The figures in whole dollars as IRAS takes them: income with the cents dropped, deductions rounded up.</summary>
    public SgIr8aFigures Rounded() => this with
    {
        Salary = Math.Floor(Salary),
        Bonus = Math.Floor(Bonus),
        DirectorFees = Math.Floor(DirectorFees),
        Allowances = Math.Floor(Allowances),
        Commission = Math.Floor(Commission),
        LumpSum = Math.Floor(LumpSum),
        LossOfOffice = Math.Floor(LossOfOffice),
        Pension = Math.Floor(Pension),
        BenefitsInKind = Math.Floor(BenefitsInKind),
        ExcessCpf = Math.Floor(ExcessCpf),
        EmployeeCpf = Math.Ceiling(EmployeeCpf),
        Donations = Math.Ceiling(Donations),
        MosqueBuildingFund = Math.Ceiling(MosqueBuildingFund),
    };

    /// <summary>The year's taxable pay, items a to d, leaving out compensation for loss of office as IRAS's own total does.</summary>
    public decimal TotalPay => Salary + Bonus + DirectorFees + Allowances + Commission + LumpSum + Pension + ExcessCpf + BenefitsInKind;
}
