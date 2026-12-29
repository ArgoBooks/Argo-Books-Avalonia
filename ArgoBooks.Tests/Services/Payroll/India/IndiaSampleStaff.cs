using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The sample company's six employees with their real salaries, PF and ESI details, as section 3 of the design gives them.</summary>
internal static class IndiaSampleStaff
{
    public static readonly DateTime PayDate = new(2026, 12, 31);
    public static readonly DateTime PeriodStart = new(2026, 12, 1);

    /// <summary>One employee's December: gross, Code wages, then PF, ESI and the employer's pension, PF, EDLI, admin and ESI.</summary>
    public sealed record December(
        string Id, string Name, decimal Gross, decimal CodeWages,
        decimal Pf, decimal Esi, decimal EmployerEps, decimal EmployerPf, decimal Edli, decimal Admin, decimal EmployerEsi);

    public static readonly December[] Expected =
    [
        new("EMP-001", "Rahul Patil", 52_000m, 39_000m, 3_000m, 0m, 0m, 3_000m, 125m, 125m, 0m),
        new("EMP-002", "Priya Kulkarni", 1_25_000m, 1_00_000m, 3_000m, 0m, 0m, 3_000m, 125m, 125m, 0m),
        new("EMP-003", "Sneha Joshi", 19_500m, 15_500m, 1_860m, 117m, 1_291m, 569m, 77m, 77m, 504m),
        new("EMP-004", "Amit Shinde", 18_715m, 12_400m, 1_488m, 93m, 1_033m, 455m, 62m, 62m, 403m),
        new("EMP-005", "Vikas More", 21_290m, 17_032m, 2_044m, 128m, 1_419m, 625m, 85m, 85m, 554m),
        new("EMP-006", "Meena Gaikwad", 14_000m, 11_500m, 1_380m, 87m, 958m, 422m, 58m, 58m, 374m),
    ];

    public static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();

        data.Employees.Add(Person("EMP-001", "Rahul Patil", new DateTime(2019, 6, 1), pension: false,
            Salary(new DateTime(2019, 6, 1), ("basic", 26_000m), ("hra", 13_000m), ("special", 13_000m))));
        data.Employees.Add(Person("EMP-002", "Priya Kulkarni", new DateTime(2024, 7, 15), pension: false,
            Salary(new DateTime(2024, 7, 15), ("basic", 55_000m), ("hra", 22_000m), ("special", 33_000m)),
            Salary(new DateTime(2026, 4, 1), ("basic", 62_500m), ("hra", 25_000m), ("special", 37_500m))));
        data.Employees.Add(Person("EMP-003", "Sneha Joshi", new DateTime(2025, 2, 1), pension: true,
            Salary(new DateTime(2025, 2, 1), ("basic", 10_000m), ("hra", 4_000m), ("special", 5_500m))));
        data.Employees.Add(Person("EMP-004", "Amit Shinde", new DateTime(2023, 3, 10), pension: true,
            Salary(new DateTime(2023, 3, 10), ("basic", 9_000m), ("hra", 3_600m), ("conveyance", 2_000m), ("special", 3_400m))));
        data.Employees.Add(Person("EMP-005", "Vikas More", new DateTime(2021, 8, 5), pension: true,
            Salary(new DateTime(2021, 8, 5), ("basic", 11_000m), ("hra", 4_400m), ("special", 6_600m))));
        data.Employees.Add(Person("EMP-006", "Meena Gaikwad", new DateTime(2026, 4, 1), pension: true,
            Salary(new DateTime(2026, 4, 1), ("basic", 9_000m), ("hra", 2_500m), ("special", 2_500m))));

        // Section 3's women start Maharashtra Professional Tax above 25,000, and its manager is outside the welfare fund.
        foreach (string id in new[] { "EMP-002", "EMP-003", "EMP-006" })
            data.Employees.Single(e => e.Id == id).India!.Gender = IndiaGender.Female;
        data.Employees.Single(e => e.Id == "EMP-001").India!.StateLevies.Role = IndiaLwfRole.Manager;
        return data;
    }

    /// <summary>December's attendance: Amit Shinde's 6 overtime hours and Vikas More's day without pay.</summary>
    public static void EnterDecember(PayRun run)
    {
        run.Lines.Single(l => l.EmployeeId == "EMP-004").India!.OvertimeHours = 6m;
        run.Lines.Single(l => l.EmployeeId == "EMP-005").India!.DaysWithoutPay = 1m;
    }

    public static IndiaSalary Salary(DateTime from, params (string Id, decimal Amount)[] parts) => new()
    {
        From = from,
        Components = [.. parts.Select(p => new IndiaComponentAmount { ComponentId = p.Id, Amount = p.Amount })],
    };

    public static Employee Person(string id, string name, DateTime joined, bool pension, params IndiaSalary[] salaries)
    {
        var india = new IndiaEmployee
        {
            PfMember = true,
            InPensionScheme = pension,
            Uan = "1012345678" + id[^2..],
            Salaries = [.. salaries],
        };
        return new Employee
        {
            Id = id,
            Name = name,
            Province = "MH",
            PayType = PayType.Salary,
            PayFrequency = PayFrequency.Monthly,
            PayRate = salaries[^1].MonthlyGross * 12,
            StartDate = joined,
            India = india,
        };
    }
}
