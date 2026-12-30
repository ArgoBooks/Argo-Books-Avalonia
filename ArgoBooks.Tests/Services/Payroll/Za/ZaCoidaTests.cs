using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The COIDA Return of Earnings figures: pay without allowances or benefits, capped per person for the year, with directors apart.</summary>
public class ZaCoidaTests
{
    private const int AssessmentYear = 2027;

    private static ZaPayrollRateTable Edition() =>
        ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition covers 2026-12-24.");

    private static Employee Find(CompanyData data, string firstName) => data.Employees.Single(e => e.Za!.FirstNames == firstName);

    private static ZaPayItem Item(ZaPayItemKind kind, string code, decimal amount, bool inGross = true) =>
        new() { Kind = kind, Code = code, Name = kind.ToString(), Amount = amount, Taxable = amount, InGross = inGross };

    private static PayRunLine Line(Employee employee, params ZaPayItem[] items) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        GrossPay = items.Where(i => i.InGross).Sum(i => i.Amount),
        Za = new ZaPayLine { Items = [.. items], CoidaEarnings = ZaCoida.Earnings(items) },
    };

    private static PayRun AddRun(CompanyData data, DateTime payDate, params PayRunLine[] lines)
    {
        var run = new PayRun
        {
            Id = $"PR-{data.PayRuns.Count + 1:D3}",
            PayDate = payDate,
            PeriodStart = payDate,
            PeriodEnd = payDate,
            Status = PayRunStatus.Approved,
            Lines = [.. lines],
        };
        data.PayRuns.Add(run);
        return run;
    }

    private static IEnumerable<DateTime> MonthlyPayDays(int months) =>
        Enumerable.Range(0, months).Select(i => new DateTime(2026, 3, 25).AddMonths(i));

    [Fact]
    public void AllowancesAndBenefitsAreNotEarnings()
    {
        ZaPayItem[] items =
        [
            Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 65_000m),
            Item(ZaPayItemKind.Overtime, ZaIrp5Codes.Overtime, 300m),
            Item(ZaPayItemKind.Bonus, ZaIrp5Codes.AnnualPayment, 1_000m),
            Item(ZaPayItemKind.TravelAllowance, ZaIrp5Codes.TravelAllowance, 6_000m),
            Item(ZaPayItemKind.CellPhoneAllowance, ZaIrp5Codes.OtherAllowance, 500m),
            Item(ZaPayItemKind.PensionBenefit, ZaIrp5Codes.PensionBenefit, 4_875m, inGross: false),
            Item(ZaPayItemKind.KilometrePay, ZaIrp5Codes.ReimbursiveTravelNotTaxable, 990m, inGross: false),
            Item(ZaPayItemKind.Severance, ZaIrp5Codes.Severance, 50_000m),
        ];

        Assert.Equal(66_300.00m, ZaCoida.Earnings(items));
    }

    [Fact]
    public void EarningsAreCappedAtTheYearsMaximum()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee pieter = Find(data, "Pieter");
        foreach (DateTime payDay in MonthlyPayDays(12))
        {
            AddRun(data, payDay, Line(pieter,
                Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 60_000m),
                Item(ZaPayItemKind.TravelAllowance, ZaIrp5Codes.TravelAllowance, 6_000m)));
        }

        ZaCoidaReturn figures = ZaCoida.Return(data, AssessmentYear, Edition());

        ZaCoidaPerson person = Assert.Single(figures.Employees);
        Assert.Same(pieter, person.Employee);
        Assert.Equal(720_000.00m, person.Earnings);
        Assert.Equal(668_000.00m, person.Capped);
        Assert.Equal(668_000.00m, figures.EmployeesTotal);
        Assert.Empty(figures.Directors);
    }

    /// <summary>Every 2026 pay of the sample bakery up to December, as COIDA counts it.</summary>
    private static CompanyData SampleYear()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee naledi = Find(data, "Naledi"), pieter = Find(data, "Pieter"), ayesha = Find(data, "Ayesha"),
            sipho = Find(data, "Sipho"), thabo = Find(data, "Thabo"), lerato = Find(data, "Lerato");

        foreach (DateTime payDay in MonthlyPayDays(10))
        {
            bool december = payDay.Month == 12;
            AddRun(data, payDay,
                Line(naledi, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 65_000m), Item(ZaPayItemKind.TravelAllowance, ZaIrp5Codes.TravelAllowance, 6_000m),
                    Item(ZaPayItemKind.PensionBenefit, ZaIrp5Codes.PensionBenefit, 4_875m, inGross: false),
                    Item(ZaPayItemKind.MedicalBenefit, ZaIrp5Codes.MedicalBenefit, 3_450m, inGross: false)),
                Line(pieter, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 28_000m),
                    Item(ZaPayItemKind.ProvidentBenefit, ZaIrp5Codes.ProvidentBenefit, 1_400m, inGross: false),
                    Item(ZaPayItemKind.LoanBenefit, ZaIrp5Codes.FringeBenefit, 123.75m, inGross: false)),
                december
                    ? Line(ayesha, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 22_000m), Item(ZaPayItemKind.CellPhoneAllowance, ZaIrp5Codes.OtherAllowance, 500m),
                        Item(ZaPayItemKind.Bonus, ZaIrp5Codes.AnnualPayment, 22_000m))
                    : Line(ayesha, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 22_000m), Item(ZaPayItemKind.CellPhoneAllowance, ZaIrp5Codes.OtherAllowance, 500m)),
                Line(sipho, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 5_400m)),
                december
                    ? Line(thabo, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 7_200m), Item(ZaPayItemKind.Overtime, ZaIrp5Codes.Overtime, 332.31m))
                    : Line(thabo, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 7_200m)));
        }

        // The Christmas and New Year's Day Fridays are paid on the Thursdays before them, so all 27 pays fall in July to December.
        IEnumerable<DateTime> leratoPayDays = Enumerable.Range(0, 25).Select(i => new DateTime(2026, 7, 3).AddDays(7 * i))
            .Concat([new DateTime(2026, 12, 24), new DateTime(2026, 12, 31)]);
        foreach (DateTime payDay in leratoPayDays)
        {
            PayRunLine line = payDay == new DateTime(2026, 12, 18)
                ? Line(lerato, Item(ZaPayItemKind.Wages, ZaIrp5Codes.Salary, 1_280m), Item(ZaPayItemKind.Sunday, ZaIrp5Codes.Salary, 320m))
                : Line(lerato, Item(ZaPayItemKind.Wages, ZaIrp5Codes.Salary, 1_280m));
            AddRun(data, payDay, line);
        }

        return data;
    }

    [Fact]
    public void TheYearSoFarMatchesTheDesign()
    {
        ZaCoidaReturn figures = ZaCoida.Return(SampleYear(), AssessmentYear, Edition(), new DateTime(2027, 1, 4));

        Assert.Equal(AssessmentYear, figures.AssessmentYear);
        Assert.Equal(683_212.31m, figures.EmployeesTotal);
        Assert.Equal(650_000.00m, figures.DirectorsTotal);
        Assert.Equal(
            new Dictionary<string, decimal> { ["Pieter"] = 280_000.00m, ["Ayesha"] = 242_000.00m, ["Sipho"] = 54_000.00m, ["Thabo"] = 72_332.31m, ["Lerato"] = 34_880.00m },
            figures.Employees.ToDictionary(p => p.Employee.Za!.FirstNames!, p => p.Capped));
        ZaCoidaPerson naledi = Assert.Single(figures.Directors);
        Assert.Equal("Naledi", naledi.Employee.Za!.FirstNames);
        Assert.Equal(650_000.00m, naledi.Earnings);
        Assert.Equal(1_333_212.31m, figures.Projection);
    }

    [Fact]
    public void EachMonthCountsThePeoplePaidInIt()
    {
        ZaCoidaReturn figures = ZaCoida.Return(SampleYear(), AssessmentYear, Edition(), new DateTime(2027, 1, 4));

        Assert.Equal(12, figures.Headcount.Count);
        Assert.Equal(Enumerable.Range(0, 12).Select(i => new DateTime(2026, 3, 1).AddMonths(i)), figures.Headcount.Select(h => h.Month));
        Assert.All(figures.Headcount.Take(4), h => Assert.Equal((4, 1), (h.Employees, h.Directors)));
        Assert.All(figures.Headcount.Skip(4).Take(6), h => Assert.Equal((5, 1), (h.Employees, h.Directors)));
        Assert.All(figures.Headcount.Skip(10), h => Assert.Equal((0, 0), (h.Employees, h.Directors)));
    }

    [Fact]
    public void PayAfterTheDayAskedForIsLeftOut()
    {
        ZaCoidaReturn figures = ZaCoida.Return(SampleYear(), AssessmentYear, Edition(), new DateTime(2026, 6, 30));

        Assert.Equal(4 * 65_000.00m, figures.DirectorsTotal);
        Assert.DoesNotContain(figures.Employees, p => p.Employee.Za!.FirstNames == "Lerato");
    }

    [Fact]
    public void AVoidedRunIsCancelledByItsReversalAndNobodyIsCountedForIt()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee sipho = Find(data, "Sipho");
        PayRun march = AddRun(data, new DateTime(2026, 3, 25), Line(sipho, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 5_400m)));
        march.Status = PayRunStatus.Void;
        AddRun(data, march.PayDate, Line(sipho, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, -5_400m))).VoidsPayRunId = march.Id;
        AddRun(data, new DateTime(2026, 4, 24), Line(sipho, Item(ZaPayItemKind.Salary, ZaIrp5Codes.Salary, 5_400m)));

        ZaCoidaReturn figures = ZaCoida.Return(data, AssessmentYear, Edition());

        Assert.Equal(5_400.00m, Assert.Single(figures.Employees).Earnings);
        Assert.Equal(0, figures.Headcount[0].Employees);
        Assert.Equal(1, figures.Headcount[1].Employees);
    }
}
