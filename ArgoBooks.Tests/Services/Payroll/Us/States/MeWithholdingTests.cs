using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Every expected value is the guide's worked example or hand arithmetic on its published steps and schedules.
public class MeWithholdingTests
{
    private static readonly MeWithholding Me = new();

    private static UsStateWithholdingInput Pay(string edition, decimal wages, int periods, string status, int allowances, decimal bonus = 0m)
    {
        DateTime date = edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 2, 15);
        UsStateRates rates = UsTestEditions.Load(edition).StateFor("ME", date)!;
        var form = new UsStateForm();
        if (status.Length > 0)
        {
            form.Fields[UsStateForm.FilingStatusKey] = status;
        }

        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        return new UsStateWithholdingInput(rates, wages, bonus, periods, date, form, new UsW4(), 0m, 0m, 0m, 0m, true, "ME");
    }

    [Fact]
    public void IsImplementedAndOffersTheW4MeFields()
    {
        Assert.True(Me.IsImplemented);
        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey], Me.FormFields.Select(f => f.Key));
        Assert.Equal(["single", "married", "marriedHigherSingle"], Me.FormFields[0].Options!.Select(o => o.Key));
    }

    [Theory]
    // 2026 guide Example 1: 15,600 - 10,600 - 12,850 is below zero.
    [InlineData("2026-07", 300, 52, "single", 2, 0)]
    // 2026 guide Example 2: 52,000 - 10,600 - 12,850 = 28,550; 1,589 + 6.75% x 1,150 = 1,667; /52 = 32.06.
    [InlineData("2026-07", 1000, 52, "single", 2, 32)]
    // 2026 guide Example 3: married, 234,000, deduction 28,550 x 120,550 / 150,000; 13,292 / 52 = 255.62.
    [InlineData("2026-07", 4500, 52, "married", 2, 256)]
    // 2027 guide Example 1: below zero.
    [InlineData("2027-01", 300, 52, "single", 2, 0)]
    // 2027 guide Example 2: 62,400 - 10,900 - 13,750 = 37,750; 1,639 + 6.75% x 9,500 = 2,280; /52 = 43.85.
    [InlineData("2027-01", 1200, 52, "single", 2, 44)]
    // 2027 guide Example 3: 13,044 / 52 = 250.85.
    [InlineData("2027-01", 4500, 52, "married", 2, 251)]
    public void MatchesTheGuidesWorkedExamples(string edition, decimal wages, int periods, string status, int allowances, decimal expected) =>
        Assert.Equal(expected, Me.Withhold(Pay(edition, wages, periods, status, allowances)));

    [Theory]
    // Married, biweekly: 52,000 - 10,600 - 28,550 = 12,850 x 5.8% = 745.30; /26 = 28.67.
    [InlineData("2026-07", 2000, 26, "married", 2, 29)]
    // Higher single rate, monthly, married box ignored: 60,000 - 5,300 - 12,850 = 41,850; 1,589 + 6.75% x 14,450 = 2,564.375; /12 = 213.70.
    [InlineData("2026-07", 5000, 12, "marriedHigherSingle", 1, 214)]
    // Single, semimonthly, no allowances: 72,000 - 12,850 = 59,150; 1,589 + 6.75% x 31,750 = 3,732.125; /24 = 155.51.
    [InlineData("2026-07", 3000, 24, "single", 0, 156)]
    // Single, weekly, top bracket and deduction phased out: 260,000; 4,117 + 7.15% x 195,150 = 18,070.225; /52 = 347.50.
    [InlineData("2026-07", 5000, 52, "single", 0, 348)]
    // Single phase-out: 130,000; deduction 12,850 x 47,250 / 75,000 = 8,095.5; income 116,604.5; 4,117 + 7.15% x 51,754.5 = 7,817.44675; /52 = 150.34.
    [InlineData("2026-07", 2500, 52, "single", 1, 150)]
    // Married top bracket: 520,000; 8,237 + 7.15% x 390,250 = 36,139.875; /52 = 694.998.
    [InlineData("2026-07", 10000, 52, "married", 0, 695)]
    // Daily (260): 52,000 - 5,300 - 12,850 = 33,850; 1,589 + 6.75% x 6,450 = 2,024.375; /260 = 7.79.
    [InlineData("2026-07", 200, 260, "single", 1, 8)]
    // No filing status means single with no allowances: 52,000 - 12,850 = 39,150; 1,589 + 6.75% x 11,750 = 2,382.125; /52 = 45.81.
    [InlineData("2026-07", 1000, 52, "", 0, 46)]
    // 2027 married phase-out: 260,000; deduction 30,350 x 100,850 / 150,000 = 20,405.3167; income 228,694.6833; 8,491 + 7.15% x 94,944.6833 = 15,279.5448; /52 = 293.84.
    [InlineData("2027-01", 5000, 52, "married", 2, 294)]
    public void MatchesHandWorkedCases(string edition, decimal wages, int periods, string status, int allowances, decimal expected) =>
        Assert.Equal(expected, Me.Withhold(Pay(edition, wages, periods, status, allowances)));

    [Fact]
    public void SurchargeAddsTwoPercentOfIncomeOverOneMillionForSingle()
    {
        // 1,300,000; 4,117 + 7.15% x 1,235,150 = 92,430.225; plus 2% x 300,000 = 6,000; 98,430.225 / 26 = 3,785.78.
        Assert.Equal(3786m, Me.Withhold(Pay("2026-07", 50000, 26, "single", 0)));
    }

    [Fact]
    public void BonusPaidWithRegularWagesIsWithheldAsOnePayment()
    {
        // 1,000 + 500 = 1,500 weekly; 78,000 - 10,600 - 12,850 = 54,550; 1,589 + 6.75% x 27,150 = 3,421.625; /52 = 65.80.
        Assert.Equal(66m, Me.Withhold(Pay("2026-07", 1000, 52, "single", 2, bonus: 500)));
    }

    [Fact]
    public void BonusPaidAloneIsWithheldAtFivePercent()
    {
        // The guide's flat 5% on a separate payment: 1,000 x 5% = 50.
        Assert.Equal(50m, Me.Withhold(Pay("2026-07", 0, 52, "single", 2, bonus: 1000)));
    }

    [Fact]
    public void NoWagesWithholdsNothing() =>
        Assert.Equal(0m, Me.Withhold(Pay("2026-07", 0, 52, "single", 0)));

    [Fact]
    public void EnginePayRunShowsStateUnemploymentCrossingTheWageBaseAndPaidLeave()
    {
        // Biweekly 2,000 single, no allowances: 52,000 - 12,850 = 39,150; 1,589 + 6.75% x 11,750 = 2,382.125; /26 = 91.62 -> 92.
        // Unemployment: 12,000 - 11,000 earlier = 1,000 taxable x 2.23% = 22.30. Paid leave: 2,000 x 0.5% = 10.00 employee; 15 employees so 10.00 employer.
        UsPayrollRateTable edition = UsTestEditions.Load("2026-07");
        Employee employee = Employee("ME");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:ME", TaxableWages = 11000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, edition, 2000m, yearToDate: ytd, employeeCount: 15));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:ME");
        Assert.Equal(92m, state.Employee);
        Assert.Equal("Maine Revenue Services", state.AgencyName);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:ME");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(22.30m, sui.Employer);
        UsTaxLine leave = Assert.Single(result.Taxes, t => t.Code == "program:ME:PFML");
        Assert.Equal(10.00m, leave.Employee);
        Assert.Equal(10.00m, leave.Employer);
        Assert.Equal(2000m, leave.TaxableWages);
    }
}
