using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Every expected value is worked by hand from Idaho's Table for Percentage Computation Method of Withholding (EPB00744, 7/23/2026):
// tax = 5.3% of the wages over the status's threshold for the pay period, rounded to the whole dollar; allowances are worth $0.
public class IdWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    private static UsStateRates Rates(string fileId = "2026-07") =>
        UsTestEditions.Load(fileId).StateFor("ID", PayDate)!;

    private static UsStateForm Form(string status = "A", int allowances = 0) => new()
    {
        Fields = new Dictionary<string, string> { ["filingStatus"] = status, ["allowances"] = allowances.ToString() },
    };

    private static decimal Withhold(decimal wages, int periods, string status = "A", int allowances = 0, decimal supplemental = 0m,
        string fileId = "2026-07") =>
        new IdWithholding().Withhold(new UsStateWithholdingInput(
            Rates(fileId), wages, supplemental, periods, PayDate, Form(status, allowances), new UsW4(), 0m, 0m, 0m, 0m, true, "ID"));

    [Fact]
    public void Guide_Example_SingleBiweekly1212With4Allowances()
    {
        // Idaho Computing page example: 1,212 - 4 x $0 = 1,212; 5.3% of the amount over $619 = 593 x 0.053 = 31.43 -> $31.
        Assert.Equal(31m, Withhold(1212m, 26, "A", 4));
    }

    [Fact]
    public void Guide_Example_MarriedWeekly1000_PercentageTable()
    {
        // The page's annualized example gives $20 a week; the weekly married table agrees: (1,000 - 619) x 0.053 = 20.19 -> $20.
        Assert.Equal(20m, Withhold(1000m, 52, "B", 4));
    }

    [Fact]
    public void Married_Monthly_ThresholdOf2683()
    {
        // Monthly married table: (5,000 - 2,683) x 0.053 = 122.80 -> $123.
        Assert.Equal(123m, Withhold(5000m, 12, "B"));
    }

    [Fact]
    public void StatusC_MarriedButWithholdAtSingle_UsesTheSingleWeeklyTable()
    {
        // Single weekly table: (800 - 310) x 0.053 = 25.97 -> $26; the married table would give (800 - 619) x 0.053 = 9.59 -> $10.
        Assert.Equal(26m, Withhold(800m, 52, "C"));
    }

    [Fact]
    public void HeadOfHouseholdChecksBoxA_Semimonthly_SingleTable()
    {
        // Single semimonthly table: (3,000 - 671) x 0.053 = 123.44 -> $123.
        Assert.Equal(123m, Withhold(3000m, 24, "A"));
    }

    [Fact]
    public void Married_Semimonthly_ThresholdOf1342()
    {
        // Married semimonthly table: (2,000 - 1,342) x 0.053 = 34.87 -> $35.
        Assert.Equal(35m, Withhold(2000m, 24, "B"));
    }

    [Theory]
    [InlineData(600, "A")]
    [InlineData(619, "A")]
    [InlineData(1238, "B")]
    [InlineData(0, "A")]
    public void WageAtOrUnderTheBiweeklyThreshold_WithholdsNothing(int wages, string status)
    {
        // Biweekly tables: wages from $1 up to $619 single or $1,238 married show $0.
        Assert.Equal(0m, Withhold(wages, 26, status));
    }

    [Fact]
    public void TopWage_Monthly50000_Single()
    {
        // Monthly single table has one bracket: (50,000 - 1,342) x 0.053 = 2,578.87 -> $2,579.
        Assert.Equal(2579m, Withhold(50000m, 12, "A"));
    }

    [Fact]
    public void Allowances_AreWorthZero_AfterTheChildTaxCreditSunset()
    {
        // The Computing page sets one allowance to $0.00, so 10 allowances leave 2,000: (2,000 - 619) x 0.053 = 73.19 -> $73.
        Assert.Equal(73m, Withhold(2000m, 26, "A", 10));
        Assert.Equal(Withhold(2000m, 26, "A", 0), Withhold(2000m, 26, "A", 10));
    }

    [Fact]
    public void Supplemental_SeparatelyIssuedBonus_IsFlat5Point3Percent()
    {
        // Computing page: a separate supplemental payment x 5.3%. 1,234.56 x 0.053 = 65.43 -> 65; regular 1,212 single biweekly = 31; total 96.
        Assert.Equal(96m, Withhold(1212m, 26, "A", 0, 1234.56m));
    }

    [Fact]
    public void Supplemental_WithNoRegularWages()
    {
        // 10,000 x 0.053 = 530.
        Assert.Equal(530m, Withhold(0m, 26, "A", 0, 10000m));
    }

    [Fact]
    public void Daily_SingleTable_ThresholdOf62()
    {
        // Daily or miscellaneous single table: (200 - 62) x 0.053 = 7.31 -> $7.
        Assert.Equal(7m, Withhold(200m, 260, "A"));
    }

    [Fact]
    public void Daily_MarriedTable_ThresholdOf124()
    {
        // (150 - 124) x 0.053 = 1.38 -> $1.
        Assert.Equal(1m, Withhold(150m, 260, "B"));
    }

    [Fact]
    public void Annual_MarriedTable_ThresholdOf32200()
    {
        // (40,000 - 32,200) x 0.053 = 413.40 -> $413.
        Assert.Equal(413m, Withhold(40000m, 1, "B"));
    }

    [Fact]
    public void Quarterly_HasNoTable_UsesTheAnnualizedWageMethod()
    {
        // 5,000 x 4 = 20,000; annual single table (20,000 - 16,100) x 0.053 = 206.70; / 4 = 51.675 -> $52.
        Assert.Equal(52m, Withhold(5000m, 4, "A"));
    }

    [Fact]
    public void ANegativeAmount_WithholdsNothing()
    {
        Assert.Equal(0m, Withhold(-50m, 26));
    }

    [Fact]
    public void Form_MatchesTheIdW4_FieldByField()
    {
        IReadOnlyList<UsStateFormField> fields = new IdWithholding().FormFields;

        UsStateFormField status = Assert.Single(fields, f => f.Key == "filingStatus");
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["A", "B", "C"], status.Options!.Select(o => o.Key).ToArray());
        UsStateFormField allowances = Assert.Single(fields, f => f.Key == "allowances");
        Assert.Equal(UsStateFormFieldKind.Count, allowances.Kind);
        Assert.Equal(2, fields.Count);
    }

    [Fact]
    public void IsImplemented_AndTheStateFileIsFilled()
    {
        Assert.True(new IdWithholding().IsImplemented);
        UsStateRates id = Rates();
        Assert.True(id.HasIncomeTax);
        Assert.False(id.CarriedForward);
        Assert.Equal(58300m, id.Unemployment.WageBase);
        Assert.Equal(0.01m, id.Unemployment.NewEmployerRate);
        Assert.Equal(0m, id.Unemployment.EmployeeRate);
        Assert.Empty(id.Programs);
        Assert.Equal(20, id.NewHire.Days);
    }

    [Fact]
    public void Edition2027_CarriesTheRulesForward_AndWithholdsTheSame()
    {
        UsStateRates id = UsTestEditions.Load("2027-01").StateFor("ID", new DateTime(2027, 1, 15))!;
        Assert.True(id.CarriedForward);
        Assert.Equal(31m, Withhold(1212m, 26, "A", 4, fileId: "2027-01"));
        // The Department of Labor's Unemployment Tax Rates page: 2027 base 61,500, standard rate 1.000%.
        Assert.Equal(61500m, id.Unemployment.WageBase);
        Assert.Equal(0.01m, id.Unemployment.NewEmployerRate);
    }

    [Fact]
    public void ThroughTheEngine_StateTaxUnemploymentAcrossTheWageBase_AndNoProgramLines()
    {
        // Biweekly 3,000 single: (3,000 - 619) x 0.053 = 126.19 -> 126. Earlier this year 56,000 of the 58,300 base leaves 2,300; 2,300 x 1.00% = 23.00 employer.
        Employee employee = UsEngineTestData.Employee("ID", us: new UsEmployee { StateForm = Form("A") });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:ID", TaxableWages = 56000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:ID");
        Assert.Equal(126m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        Assert.Equal("Idaho income tax", state.Name);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:ID");
        Assert.Equal(2300m, sui.TaxableWages);
        Assert.Equal(23.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
        Assert.Equal(
            ["federal", "futa", "medicare", "social-security", "state:ID", "sui:ID"],
            result.Taxes.Select(t => t.Code).Order().ToArray());
    }
}
