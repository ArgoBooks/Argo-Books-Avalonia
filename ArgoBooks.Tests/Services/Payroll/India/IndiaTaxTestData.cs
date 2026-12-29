using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The built-in 2026-27 edition's income tax figures, and the sample company's Priya Kulkarni paid month by month.</summary>
internal static class IndiaTaxTestData
{
    private static readonly Lazy<IndiaPayrollRateTable> BuiltIn = new(Load);

    /// <summary>A fresh copy each time, so a test that changes a figure can't affect another.</summary>
    public static IndiaPayrollRateTable Edition() => IndiaRateFile.Read(new MemoryStream(IndiaRateFile.Write(BuiltIn.Value)))!;

    public static IndiaIncomeTaxRates IncomeTax() => Edition().IncomeTax;

    public static Employee Priya(IndiaTaxRegime regime = IndiaTaxRegime.New, string pan = "BQKPK7723L") => new()
    {
        Id = "EMP-002",
        Name = "Priya Kulkarni",
        Province = "MH",
        PayType = PayType.Salary,
        PayRate = 15_00_000m,
        PayFrequency = PayFrequency.Monthly,
        StartDate = new DateTime(2024, 7, 15),
        Address = { City = "Pune" },
        India = new IndiaEmployee { Pan = pan, Gender = IndiaGender.Female, TaxRegime = regime, DateOfBirth = new DateTime(1994, 4, 12) },
    };

    /// <summary>A recorded month's line with the employee's PF, Professional Tax and TDS.</summary>
    public static PayRunLine Paid(Employee employee, decimal gross, decimal tds, decimal pf = 0m, decimal pt = 0m)
    {
        var statutory = new List<IndiaStatutoryLine>();
        if (pf != 0m)
            statutory.Add(new IndiaStatutoryLine { Code = IndiaStatutoryCodes.ProvidentFund, AgencyId = IndiaStatutoryCodes.Epfo, Employee = pf, Employer = pf });
        if (pt != 0m)
            statutory.Add(new IndiaStatutoryLine { Code = IndiaStatutoryCodes.ProfessionalTax("MH"), AgencyId = "pt:MH", Employee = pt });
        if (tds != 0m)
            statutory.Add(new IndiaStatutoryLine { Code = IndiaStatutoryCodes.Tds, AgencyId = IndiaStatutoryCodes.IncomeTax, Employee = tds });

        return new PayRunLine
        {
            EmployeeId = employee.Id,
            EmployeeName = employee.Name,
            Province = employee.Province,
            BasePay = gross,
            GrossPay = gross,
            India = new IndiaPayLine { Statutory = statutory },
        };
    }

    /// <summary>The month being worked out, with nothing worked out yet.</summary>
    public static IndiaPayInput Input(Employee employee, DateTime payDate, IReadOnlyList<PayRunLine> earlier, decimal bonus = 0m, IndiaPayrollRateTable? rates = null)
    {
        PayRunLine line = IndiaPayrollService.NewLine(employee);
        line.Bonus = bonus;
        var start = new DateTime(payDate.Year, payDate.Month, 1);
        return new IndiaPayInput(employee, line, payDate, start, start.AddMonths(1).AddDays(-1), rates ?? Edition(), earlier);
    }

    /// <summary>Last days of each month from April of the tax year up to, but not including, the month of the date.</summary>
    public static List<DateTime> MonthsBefore(DateTime payDate)
    {
        var months = new List<DateTime>();
        for (var month = IndiaTaxYear.Start(payDate); month.Year != payDate.Year || month.Month != payDate.Month; month = month.AddMonths(1))
            months.Add(month.AddMonths(1).AddDays(-1));
        return months;
    }

    private static IndiaPayrollRateTable Load()
    {
        Assembly core = typeof(IndiaPayrollRateService).Assembly;
        string name = core.GetManifestResourceNames().Single(n => n.StartsWith(IndiaPayrollRateService.ResourcePrefix, StringComparison.Ordinal)
                                                                  && n.EndsWith("2026-27.json.gz", StringComparison.Ordinal));
        using Stream stream = core.GetManifestResourceStream(name)!;
        return IndiaRateFile.Read(stream)!;
    }
}
