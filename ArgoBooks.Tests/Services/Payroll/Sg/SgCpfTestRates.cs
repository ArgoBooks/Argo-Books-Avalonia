using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>CPF's 2026 and 2027 ceilings and rate Tables 1 to 5, typed from CPF Board's rate table PDFs, so the CPF tests don't depend on the built editions.</summary>
internal static class SgCpfTestRates
{
    public static SgCpfRates For(int year) => year switch
    {
        2026 => Rates(table1: [Band55(17, 20), Band("Above 55 to 60", 55, 16, 18), Band("Above 60 to 65", 60, 12.5m, 12.5m), Band65to70, Band70],
            table4: [Band55(17, 5), Band("Above 55 to 60", 55, 16, 5), Band("Above 60 to 65", 60, 12.5m, 5), Band("Above 65 to 70", 65, 9, 5), Band("Above 70", 70, 7.5m, 5)],
            table5: [Band55(17, 15), Band("Above 55 to 60", 55, 16, 12.5m), Band("Above 60 to 65", 60, 12.5m, 7.5m), Band("Above 65 to 70", 65, 9, 5), Band("Above 70", 70, 7.5m, 5)]),
        2027 => Rates(table1: [Band55(17, 20), Band("Above 55 to 60", 55, 16.5m, 19), Band("Above 60 to 65", 60, 13, 13), Band65to70, Band70],
            table4: [Band55(17, 5), Band("Above 55 to 60", 55, 16.5m, 5), Band("Above 60 to 65", 60, 13, 5), Band("Above 65 to 70", 65, 9, 5), Band("Above 70", 70, 7.5m, 5)],
            table5: [Band55(17, 15), Band("Above 55 to 60", 55, 16.5m, 12.5m), Band("Above 60 to 65", 60, 13, 7.5m), Band("Above 65 to 70", 65, 9, 5), Band("Above 70", 70, 7.5m, 5)]),
        _ => throw new ArgumentOutOfRangeException(nameof(year), year, "Only 2026 and 2027 are typed in."),
    };

    private static SgCpfBand Band65to70 => Band("Above 65 to 70", 65, 9, 7.5m);

    private static SgCpfBand Band70 => Band("Above 70", 70, 7.5m, 5);

    private static SgCpfRates Rates(List<SgCpfBand> table1, List<SgCpfBand> table4, List<SgCpfBand> table5) => new()
    {
        OwCeiling = 8_000m,
        AnnualCeiling = 102_000m,
        NoCpfUpTo = 50m,
        EmployeeShareFrom = 500m,
        FullRateFrom = 750m,
        LateInterestMonthlyPercent = 1.5m,
        LateInterestMinimum = 5m,
        DueDayOfNextMonth = 14,
        Tables =
        [
            new SgCpfTable { Id = "1", Name = "Citizens, and permanent residents from the 3rd year", Bands = table1 },
            new SgCpfTable
            {
                Id = "2", Name = "Permanent residents, 1st year, graduated rates",
                Bands = [Band55(4, 5), Band("Above 55 to 60", 55, 4, 5), Band("Above 60 to 65", 60, 3.5m, 5), Band("Above 65", 65, 3.5m, 5)],
            },
            new SgCpfTable
            {
                Id = "3", Name = "Permanent residents, 2nd year, graduated rates",
                Bands = [Band55(9, 15), Band("Above 55 to 60", 55, 6, 12.5m), Band("Above 60 to 65", 60, 3.5m, 7.5m), Band("Above 65", 65, 3.5m, 5)],
            },
            new SgCpfTable { Id = "4", Name = "Permanent residents, 1st year, full employer and graduated employee rates", Bands = table4 },
            new SgCpfTable { Id = "5", Name = "Permanent residents, 2nd year, full employer and graduated employee rates", Bands = table5 },
        ],
    };

    private static SgCpfBand Band55(decimal employer, decimal employee) => Band("55 and below", 0, employer, employee);

    // CPF's tables print the phase-in factor as three times the employee rate in every band.
    private static SgCpfBand Band(string label, int ageAbove, decimal employer, decimal employee) => new()
    {
        Label = label,
        AgeAbove = ageAbove,
        Employer = employer,
        Employee = employee,
        PhaseIn = 3 * employee,
    };
}
