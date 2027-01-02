using ArgoBooks.Core.Models.Payroll.Co;

namespace ArgoBooks.Core.Services.Payroll.Co;

/// <summary>What changes from month to month for one employee: days, the hours worked at night, on holidays and as overtime, and one-off payments.</summary>
public sealed record CoPayInputs
{
    public int Days { get; init; } = 30;
    public decimal NightHours { get; init; }
    public decimal HolidayHours { get; init; }
    public decimal OvertimeHours { get; init; }
    public decimal CesantiasInterest { get; init; }
    /// <summary>The prima paid this month, or null for the half year's prima worked out in June and December.</summary>
    public decimal? Prima { get; init; }
}

/// <summary>Works out a Colombian employee's month: pay, the employee's health, pension and withholding, the employer's PILA contributions and the benefits set aside.</summary>
public static class CoPayrollCalculator
{
    public static CoPayLine Calculate(CoEmployee employee, CoPayInputs inputs, CoPayrollSetup setup, CoPayrollRates rates, DateTime payDate)
    {
        decimal salary = Round(employee.MonthlySalary * inputs.Days / 30m);
        decimal hourly = employee.MonthlySalary / rates.MonthlyHours;
        var line = new CoPayLine
        {
            Days = inputs.Days,
            Salary = salary,
            NightHours = inputs.NightHours,
            NightPay = Round(hourly * rates.NightSurcharge * inputs.NightHours),
            HolidayHours = inputs.HolidayHours,
            HolidayPay = Round(hourly * rates.HolidaySurcharge(payDate) * inputs.HolidayHours),
            OvertimeHours = inputs.OvertimeHours,
            OvertimePay = Round(hourly * rates.OvertimeDay * inputs.OvertimeHours),
            NonSalaryPay = Round(employee.NonSalaryAmount * inputs.Days / 30m),
            NonSalaryName = employee.NonSalaryAmount > 0 ? employee.NonSalaryName : null,
            CesantiasInterestPaid = inputs.CesantiasInterest,
            PrimaPaid = inputs.Prima ?? 0m,
        };

        decimal salaryPay = line.Salary + line.NightPay + line.HolidayPay + line.OvertimePay;
        line.MonthlySalary = employee.MonthlySalary;
        line.MonthlyTransport = employee.MonthlySalary <= 2m * rates.MinimumWage && !employee.IntegralSalary ? rates.TransportAllowance : 0m;
        line.TransportAllowance = Round(line.MonthlyTransport * inputs.Days / 30m);

        // Non-salary payments above 40% of everything paid count towards the IBC (Ley 1393 de 2010 art. 30).
        decimal excess = Math.Max(0m, line.NonSalaryPay - 0.40m * (salaryPay + line.NonSalaryPay));
        decimal ibc = (employee.IntegralSalary ? salaryPay * 0.70m : salaryPay) + excess;
        ibc = Math.Clamp(ibc, rates.MinimumWage * inputs.Days / 30m, 25m * rates.MinimumWage);
        // The IBC goes up to the next peso and each contribution up to the next hundred (Decreto 780 de 2016 art. 3.2.1.5).
        line.Ibc = Math.Ceiling(ibc);

        line.HealthRate = rates.EmployeeHealthRate(line.Ibc);
        line.Health = Round(line.Ibc * line.HealthRate);
        line.Pension = employee.NoPension ? 0m : Round(line.Ibc * 0.04m);
        line.Solidarity = employee.NoPension ? 0m : Up100(line.Ibc * rates.SolidarityRate(line.Ibc, payDate));

        (line.Withholding, line.WithholdingBaseUvt) = Withholding(salaryPay + line.PrimaPaid, line.Health + line.Pension + line.Solidarity, rates, employee.Dependants);

        decimal overThree = setup.Exempt1141 ? Math.Max(0m, line.Ibc - 3m * rates.MinimumWage) : 0m;
        // The employee's share stays at the peso on the payslip, so the employer's share takes the rounding of each subsystem.
        decimal employerHealth = setup.Exempt1141 ? overThree * 0.15m : line.Ibc * 0.085m;
        line.EmployerHealth = Up100(line.Health + employerHealth) - line.Health;
        line.HealthRounding = line.EmployerHealth - Round(employerHealth);
        line.Icbf = Up100(setup.Exempt1141 ? overThree * 0.05m : line.Ibc * 0.03m);
        line.Sena = Up100(setup.Exempt1141 ? overThree * 0.03m : line.Ibc * 0.02m);
        if (!employee.NoPension)
            Pension(line, employee, rates, payDate);
        line.ArlRate = rates.ArlRate(employee.RiskClass);
        line.Arl = Up100(line.Ibc * line.ArlRate);
        line.Caja = Up100(line.Ibc * 0.04m);

        if (!employee.IntegralSalary)
        {
            decimal benefitsBase = salaryPay + line.TransportAllowance;
            line.PrimaProvision = Round(benefitsBase * 30m / 360m);
            line.CesantiasProvision = Round(benefitsBase * 30m / 360m);
            line.InterestProvision = Round(line.CesantiasProvision * 0.12m);
        }

        line.VacationProvision = Round(line.Salary * 15m / 360m);
        return line;
    }

    /// <summary>
    /// The employer's pension, with each administrator's part rounded up to the hundred: from the reform, Colpensiones takes the pension on the first
    /// 2.3 minimum wages of the IBC and the worker's fund the rest (Ley 2381 de 2024 art. 19), unless Colpensiones is the worker's fund.
    /// </summary>
    private static void Pension(CoPayLine line, CoEmployee employee, CoPayrollRates rates, DateTime payDate)
    {
        bool reformed = payDate >= rates.PensionReformStartsOn;
        decimal firstWages = Math.Min(line.Ibc, rates.ColpensionesWages * rates.MinimumWage);
        decimal total;
        if (reformed && line.Ibc > firstWages && !employee.PensionFund.Contains("Colpensiones", StringComparison.OrdinalIgnoreCase))
        {
            line.ColpensionesPart = Up100(firstWages * 0.16m);
            total = line.ColpensionesPart + Up100((line.Ibc - firstWages) * 0.16m);
        }
        else
        {
            total = Up100(line.Pension + line.Ibc * 0.12m);
            line.ColpensionesPart = reformed ? total : 0m;
        }
        line.EmployerPension = total - line.Pension;
        line.PensionRounding = Math.Max(0m, line.EmployerPension - Round(line.Ibc * 0.12m));
    }

    /// <summary>
    /// Procedure 1 of ET art. 383: 40 UVT a year for each dependant up to four, then the 25% exempt income on what is left, capped at 40%, then the table,
    /// rounded to the peso. A month takes a twelfth of each yearly figure.
    /// </summary>
    public static (decimal Amount, decimal BaseUvt) Withholding(decimal taxable, decimal mandatoryContributions, CoPayrollRates rates, int dependants = 0)
    {
        decimal net = taxable - mandatoryContributions;
        // The dependants' UVT come on top of the 40% cap (ET art. 336 num. 3 as Ley 2646 de 2026 art. 52 writes it).
        decimal forDependants = Math.Min(Math.Max(0m, net), Math.Clamp(dependants, 0, 4) * 40m / 12m * rates.Uvt);
        decimal exempt = Math.Min((net - forDependants) * 0.25m, 630m / 12m * rates.Uvt);
        decimal cap = Math.Min(net * 0.40m, 1_180m / 12m * rates.Uvt);
        decimal baseUvt = (net - forDependants - Math.Min(exempt, cap)) / rates.Uvt;
        return (Round(CoPayrollRates.WithholdingUvt(baseUvt) * rates.Uvt), Math.Round(baseUvt, 2));
    }

    /// <summary>The year's interest on cesantías: 12% a year on the cesantías, for the days worked.</summary>
    public static decimal CesantiasInterest(decimal cesantias, int days) => Round(cesantias * 0.12m * days / 360m);

    private static decimal Round(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    internal static decimal Up100(decimal value) => Math.Ceiling(value / 100m) * 100m;
}
