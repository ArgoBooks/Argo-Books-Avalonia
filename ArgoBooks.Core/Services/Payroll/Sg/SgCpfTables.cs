using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Picks the CPF table and age band for an employee's month, by citizenship, permanent residence year and age.</summary>
public static class SgCpfTables
{
    private static readonly int[] BandAges = [70, 65, 60, 55];

    /// <summary>The table and band for the wage month; null for a foreigner, a month before permanent residence, or when the date of birth or PR date that decides it is missing.</summary>
    public static SgCpfRate? RateFor(SgCpfRates cpf, SgEmployee sg, DateTime wageMonth)
    {
        if (sg.Citizenship == SgCitizenship.Foreigner || sg.DateOfBirth is not { } born)
            return null;

        string? tableId = TableId(sg, wageMonth);
        if (tableId is null)
            return null;

        SgCpfTable table = cpf.Tables.FirstOrDefault(t => t.Id == tableId)
                           ?? throw new SgPayrollNotSupportedException($"the CPF rates have no Table {tableId}");
        SgCpfBand band = table.Bands.Where(b => b.AgeAbove <= 0 || IsAbove(born, wageMonth, b.AgeAbove)).MaxBy(b => b.AgeAbove)
                         ?? throw new SgPayrollNotSupportedException($"CPF Table {tableId} has no band for {wageMonth:MMMM yyyy}");
        return new SgCpfRate(table.Id, band.Label, band.Employer, band.Employee, band.PhaseIn);
    }

    /// <summary>1 up to the end of the month of the first anniversary of permanent residence, 2 to the end of the month of the second, then 3.</summary>
    public static int PrYear(DateTime prSince, DateTime wageMonth)
    {
        int months = MonthNumber(wageMonth) - MonthNumber(prSince);
        return months <= 12 ? 1 : months <= 24 ? 2 : 3;
    }

    /// <summary>The age the employee's band starts above: it moves up on the 1st of the month after the month of the 55th, 60th, 65th or 70th birthday.</summary>
    public static int AgeAbove(DateTime dateOfBirth, DateTime wageMonth) =>
        BandAges.FirstOrDefault(age => IsAbove(dateOfBirth, wageMonth, age));

    private static string? TableId(SgEmployee sg, DateTime wageMonth)
    {
        if (sg.Citizenship == SgCitizenship.Citizen)
            return "1";
        if (sg.PrSince is not { } prSince || MonthNumber(wageMonth) < MonthNumber(prSince))
            return null;

        return (sg.PrRates, PrYear(prSince, wageMonth)) switch
        {
            (_, >= 3) or (SgPrRates.Full, _) => "1",
            (SgPrRates.FullEmployerGraduatedEmployee, 1) => "4",
            (SgPrRates.FullEmployerGraduatedEmployee, _) => "5",
            (_, 1) => "2",
            _ => "3",
        };
    }

    private static bool IsAbove(DateTime dateOfBirth, DateTime wageMonth, int age) =>
        MonthNumber(wageMonth) > MonthNumber(dateOfBirth) + 12 * age;

    private static int MonthNumber(DateTime date) => date.Year * 12 + date.Month;
}
