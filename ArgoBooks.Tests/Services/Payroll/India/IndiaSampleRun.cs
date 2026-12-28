using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The sample company's December 2026 pay run in Maharashtra, with the figures the design works out by hand.</summary>
internal static class IndiaSampleRun
{
    public static readonly DateTime PayDate = new(2026, 12, 31);
    public static readonly DateTime PeriodStart = new(2026, 12, 1);

    /// <summary>One employee's month: gross, then employee PF, ESI, PT, LWF and TDS, then the employer's pension, PF, EDLI, admin, ESI and LWF.</summary>
    public sealed record Pay(
        string Id, string Name, decimal Gross,
        decimal Pf, decimal Esi, decimal Pt, decimal Lwf, decimal Tds,
        decimal EmployerEps, decimal EmployerPf, decimal Edli, decimal Admin, decimal EmployerEsi, decimal EmployerLwf)
    {
        public decimal Net => Gross - Pf - Esi - Pt - Lwf - Tds;
    }

    public static readonly Pay[] Employees =
    [
        new("EMP-001", "Rahul Sharma", 52_000m, 3_000m, 0m, 200m, 0m, 0m, 0m, 3_000m, 125m, 125m, 0m, 0m),
        new("EMP-002", "Priya Nair", 1_25_000m, 3_000m, 0m, 200m, 25m, 8_125m, 0m, 3_000m, 125m, 125m, 0m, 75m),
        new("EMP-003", "Sneha Patil", 19_500m, 1_860m, 117m, 0m, 25m, 0m, 1_291m, 569m, 77m, 77m, 506m, 75m),
        new("EMP-004", "Amit Kulkarni", 18_715m, 1_488m, 93m, 200m, 25m, 0m, 1_033m, 455m, 62m, 62m, 403m, 75m),
        new("EMP-005", "Vikas Jadhav", 21_290m, 2_044m, 128m, 200m, 25m, 0m, 1_419m, 625m, 85m, 85m, 553m, 75m),
        new("EMP-006", "Meena Shinde", 14_000m, 1_380m, 87m, 0m, 25m, 0m, 958m, 422m, 58m, 58m, 373m, 75m),
    ];

    public static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Localization.Currency = "INR";
        foreach (Pay pay in Employees)
        {
            data.Employees.Add(new Employee
            {
                Id = pay.Id,
                Name = pay.Name,
                Province = "MH",
                PayType = PayType.Salary,
                PayRate = pay.Gross * 12,
                PayFrequency = PayFrequency.Monthly,
                India = new IndiaEmployee(),
            });
        }

        return data;
    }

    /// <summary>The statutory lines the engine is to produce for one employee, under the shared codes and agency ids.</summary>
    public static List<IndiaStatutoryLine> Statutory(Pay pay)
    {
        var lines = new List<IndiaStatutoryLine>
        {
            Line(IndiaStatutoryCodes.ProvidentFund, "Provident Fund", IndiaStatutoryCodes.Epfo, "EPFO", pay.Pf, pay.EmployerPf),
            Line(IndiaStatutoryCodes.Pension, "Pension (EPS)", IndiaStatutoryCodes.Epfo, "EPFO", 0m, pay.EmployerEps),
            Line(IndiaStatutoryCodes.Edli, "EDLI", IndiaStatutoryCodes.Epfo, "EPFO", 0m, pay.Edli),
            Line(IndiaStatutoryCodes.PfAdmin, "PF admin charge", IndiaStatutoryCodes.Epfo, "EPFO", 0m, pay.Admin),
        };
        if (pay.Esi != 0m || pay.EmployerEsi != 0m)
            lines.Add(Line(IndiaStatutoryCodes.Esi, "ESI", IndiaStatutoryCodes.Esic, "ESIC", pay.Esi, pay.EmployerEsi));
        if (pay.Pt != 0m)
            lines.Add(Line(IndiaStatutoryCodes.ProfessionalTax("MH"), "Professional Tax", "pt:MH", "Maharashtra Professional Tax", pay.Pt, 0m));
        if (pay.Lwf != 0m || pay.EmployerLwf != 0m)
            lines.Add(Line(IndiaStatutoryCodes.LabourWelfareFund("MH"), "Labour Welfare Fund", "lwf:MH", "Maharashtra Labour Welfare Fund", pay.Lwf, pay.EmployerLwf));
        if (pay.Tds != 0m)
            lines.Add(Line(IndiaStatutoryCodes.Tds, "Income tax (TDS)", IndiaStatutoryCodes.IncomeTax, "Income Tax Department", pay.Tds, 0m));
        return lines;
    }

    private static IndiaStatutoryLine Line(string code, string name, string agencyId, string agency, decimal employee, decimal employer) =>
        new() { Code = code, Name = name, AgencyId = agencyId, AgencyName = agency, Employee = employee, Employer = employer };

    /// <summary>A recorded December run built straight from the figures, for reports that only read stored lines.</summary>
    public static PayRun RecordedRun(string id = "PR-0001") => new()
    {
        Id = id,
        PayDate = PayDate,
        PeriodStart = PeriodStart,
        PeriodEnd = PayDate,
        RateEditionId = "IN-2026-27",
        Status = PayRunStatus.Approved,
        Lines = [.. Employees.Select(p => new PayRunLine
        {
            EmployeeId = p.Id,
            EmployeeName = p.Name,
            Province = "MH",
            BasePay = p.Gross,
            GrossPay = p.Gross,
            NetPay = p.Net,
            India = new IndiaPayLine { Statutory = Statutory(p) },
        })],
    };

    /// <summary>Stands in for the engine pieces still to come, answering with the sample figures.</summary>
    public sealed class Calculator : IIndiaPayrollCalculator
    {
        public List<IndiaPayInput> Inputs { get; } = [];

        public Func<IndiaPayInput, Exception?>? Fail { get; init; }

        public IndiaPayResult Calculate(IndiaPayInput input)
        {
            Inputs.Add(input);
            if (Fail?.Invoke(input) is { } error)
                throw error;

            Pay pay = Employees.Single(p => p.Id == input.Employee.Id);
            return new IndiaPayResult(pay.Gross, Statutory(pay), pay.Net);
        }
    }
}
