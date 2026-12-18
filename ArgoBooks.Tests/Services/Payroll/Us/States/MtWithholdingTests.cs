using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the Montana Employer and Information Agent Guide (V4 November 2025), page 16 to 19 formula W = A + (B x (G - C)), rounded to the nearest dollar as its examples show.
public class MtWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);
    private static readonly MtWithholding Mt = new();

    private static UsStateForm Form(string? status = null, decimal specified = 0m)
    {
        var form = new UsStateForm();
        if (status != null)
        {
            form.Fields[UsStateForm.FilingStatusKey] = status;
        }

        if (specified > 0m)
        {
            form.Fields["specifiedWithholding"] = specified.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return form;
    }

    private static decimal Tax(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m, string file = "2026-07")
    {
        UsStateRates rates = UsTestEditions.Load(file).StateFor("MT", PayDate)!;
        return Mt.Withhold(new UsStateWithholdingInput(rates, wages, supplemental, periods, PayDate, form, new UsW4(), 0m, 0m, 0m, 0m, true, "MT"));
    }

    [Fact]
    public void IsImplementedForMontana()
    {
        Assert.True(Mt.IsImplemented);
        Assert.Equal("MT", Mt.State);
    }

    // Guide page 17 to 19 worked examples.
    [Theory]
    [InlineData("single", 1375, 24, 33)] // 0 + 0.047 x (1,375 - 671) = 33.088
    [InlineData("bothSpousesWorking", 2950, 26, 114)] // 86 + 0.0565 x (2,950 - 2,446) = 114.476
    [InlineData("single", 475, 52, 8)] // 0 + 0.047 x (475 - 310) = 7.755
    [InlineData("marriedJointly", 1375, 24, 2)] // 0.047 x (1,375 - 1,342) = 1.551
    [InlineData("marriedJointly", 5950, 26, 232)] // 172 + 0.0565 x (5,950 - 4,892) = 231.777
    [InlineData("marriedJointly", 725, 52, 5)] // 0.047 x (725 - 619) = 4.982
    [InlineData("headOfHousehold", 1375, 24, 17)] // 0.047 x (1,375 - 1,006) = 17.343
    [InlineData("headOfHousehold", 4950, 26, 201)] // 129 + 0.0565 x (4,950 - 3,669) = 201.3765
    [InlineData("headOfHousehold", 575, 52, 5)] // 0.047 x (575 - 464) = 5.217
    public void GuideExamples(string status, decimal wages, int periods, decimal expected)
    {
        Assert.Equal(expected, Tax(wages, periods, Form(status)));
    }

    [Theory]
    [InlineData("single", 1300, 12, 0)] // monthly single: under the 1,342 zero bracket
    [InlineData("single", 6000, 12, 227)] // monthly single top bracket: 187 + 0.0565 x (6,000 - 5,300) = 226.55
    [InlineData("marriedJointly", 10000, 12, 344)] // monthly married middle bracket: 0.047 x (10,000 - 2,683) = 343.899
    [InlineData("headOfHousehold", 2000, 52, 74)] // weekly head of household top bracket: 65 + 0.0565 x (2,000 - 1,835) = 74.3225
    [InlineData("single", 1500, 52, 59)] // weekly single: 43 + 0.0565 x (1,500 - 1,223) = 58.6505
    [InlineData("bothSpousesWorking", 3000, 24, 114)] // semi-monthly line 2 uses the single table: 94 + 0.0565 x (3,000 - 2,650) = 113.775
    [InlineData("marriedJointly", 1200, 26, 0)] // bi-weekly married under the 1,238 zero bracket
    [InlineData("single", 300, 260, 12)] // daily single: 9 + 0.0565 x (300 - 245) = 12.1075
    [InlineData("single", 20000, 1, 183)] // annual single: 0.047 x (20,000 - 16,100) = 183.3
    public void HandWorkedFromTheFormula(string status, decimal wages, int periods, decimal expected)
    {
        Assert.Equal(expected, Tax(wages, periods, Form(status)));
    }

    [Fact]
    public void AnnualHeadOfHouseholdTopBracket()
    {
        // 3,349 + 0.0565 x (100,000 - 95,400) = 3,349 + 259.90 = 3,608.90
        Assert.Equal(3609m, Tax(100000m, 1, Form("headOfHousehold")));
    }

    [Fact]
    public void ABlankFormWithholdsAsSingle()
    {
        // The guide: without a Form MW-4 the employer withholds as single on line 1a. 86 + 0.0565 x (3,000 - 2,446) = 117.301
        Assert.Equal(117m, Tax(3000m, 26, new UsStateForm()));
    }

    [Fact]
    public void ABonusIsTaxedWithTheRegularWagesOfThePeriod()
    {
        // Guide, supplemental wages: tax on the total of regular and supplemental wages. 2,000 + 1,000 = 3,000 bi-weekly single: 117.301
        Assert.Equal(117m, Tax(2000m, 26, Form("single"), supplemental: 1000m));
    }

    [Fact]
    public void SpecifiedWithholdingReplacesTheCalculation()
    {
        // MW-4 line 4: the amount typed is withheld instead of the standard calculation.
        Assert.Equal(40m, Tax(3000m, 26, Form("single", specified: 40m)));
    }

    [Fact]
    public void APayFrequencyTheGuideDoesNotListSpreadsTheAnnualFormula()
    {
        // Quarterly 5,000 annualises to 20,000: 0.047 x (20,000 - 16,100) = 183.3, over 4 periods = 45.825.
        Assert.Equal(46m, Tax(5000m, 4, Form("single")));
    }

    [Fact]
    public void FormFieldsFollowTheMw4()
    {
        UsStateFormField status = Assert.Single(Mt.FormFields, f => f.Key == UsStateForm.FilingStatusKey);
        Assert.Equal(["single", "marriedJointly", "headOfHousehold", "bothSpousesWorking"], status.Options!.Select(o => o.Key));
        Assert.Contains(Mt.FormFields, f => f.Key == "specifiedWithholding" && f.Kind == UsStateFormFieldKind.Money);
    }

    [Fact]
    public void TheEditionCarriesMontanasUnemploymentAndNoPrograms()
    {
        UsStateRates rates = UsTestEditions.Load("2026-07").StateFor("MT", PayDate)!;

        Assert.True(rates.HasIncomeTax);
        Assert.Equal(47300m, rates.Unemployment.WageBase);
        Assert.Empty(rates.Programs);
        Assert.Equal(["ND"], rates.Reciprocity);
        Assert.Equal(20, rates.NewHire.Days);
    }

    [Fact]
    public void TheEngineRunsMontanaWithUnemploymentCrossingTheBase()
    {
        // Bi-weekly single 3,000: tax 117 (86 + 0.0565 x 554 = 117.301). Unemployment: 47,300 - 46,800 = 500 taxable x (2.00% + 0.18%) new employer rate = 10.90.
        var engine = new UsPayrollEngine(new FakeStates(new MtWithholding()));
        Employee employee = UsEngineTestData.Employee("MT");
        employee.Us!.StateForm.Fields[UsStateForm.FilingStatusKey] = "single";
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:MT", TaxableWages = 46800m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load("2026-07"), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MT");
        Assert.Equal(117m, state.Employee);
        Assert.Equal("state:MT", state.AgencyId);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MT");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(10.90m, sui.Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:MT", StringComparison.Ordinal));
    }
}
