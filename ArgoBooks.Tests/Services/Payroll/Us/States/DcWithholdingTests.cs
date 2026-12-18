using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// The guide is the 2018 FR-230 (the newest OTR publishes). It has no worked example, so every expected value is hand arithmetic on its Table 1 and percentage tables.
public class DcWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    private static UsStateRates Rates() => UsTestEditions.Load("2026-07").StateFor("DC", PayDate)!;

    private static decimal Withhold(decimal wages, int periods, int allowances = 0, decimal supplemental = 0m,
        bool resident = true, string homeState = "DC", string? status = null, bool domicileElsewhere = false)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        if (status != null)
        {
            form.Fields[UsStateForm.FilingStatusKey] = status;
        }

        if (domicileElsewhere)
        {
            form.Fields["domicileElsewhere"] = "true";
        }

        return new DcWithholding().Withhold(new UsStateWithholdingInput(
            Rates(), wages, supplemental, periods, PayDate, form, new UsW4(), 0m, 0m, 0m, 0m, resident, homeState));
    }

    [Fact]
    public void IsImplemented_AndHasTheCertificateFields()
    {
        var dc = new DcWithholding();
        Assert.True(dc.IsImplemented);
        Assert.Contains(dc.FormFields, f => f.Key == UsStateForm.FilingStatusKey && f.Options!.Count == 5);
        Assert.Contains(dc.FormFields, f => f.Key == UsStateForm.AllowancesKey);
        Assert.Contains(dc.FormFields, f => f.Key == "domicileElsewhere");
    }

    // Table 1 allowance amounts: 4,150 / 52 = 79.81, / 26 = 159.62, / 24 = 172.92, / 12 = 345.83.
    [Theory]
    [InlineData(1000, 52, 0, "57.31")] // weekly, 0 allowances: 42.31 + 6.5% x (1,000 - 769.23 = 230.77) = 57.31005
    [InlineData(2000, 26, 2, "93.87")] // biweekly: 2,000 - 2 x 159.62 = 1,680.76; 84.62 + 6.5% x (1,680.76 - 1,538.46 = 142.30) = 93.8695
    [InlineData(3000, 24, 3, "144.62")] // semimonthly: 3,000 - 3 x 172.92 = 2,481.24; 91.67 + 6.5% x (2,481.24 - 1,666.67 = 814.57) = 144.61705
    [InlineData(6000, 12, 1, "347.27")] // monthly: 6,000 - 345.83 = 5,654.17; 291.67 + 8.5% x (5,654.17 - 5,000) = 347.27445
    [InlineData(20000, 4, 2, "1123.63")] // quarterly: 20,000 - 2 x 1,037.50 = 17,925; 875 + 8.5% x (17,925 - 15,000) = 1,123.625
    [InlineData(25000, 2, 0, "1425.00")] // semiannual: 1,100 + 6.5% x (25,000 - 20,000) = 1,425
    [InlineData(50000, 1, 1, "2580.25")] // annual: 50,000 - 4,150 = 45,850; 2,200 + 6.5% x (45,850 - 40,000) = 2,580.25
    [InlineData(100, 365, 0, "5.46")] // daily: 1.10 + 6% x (100 - 27.40 = 72.60) = 5.456
    public void PercentageMethod_ByPayFrequency(decimal wages, int periods, int allowances, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Withhold(wages, periods, allowances));
    }

    [Fact]
    public void FirstBracket_IsFourPercent()
    {
        // weekly 150 is under 192.31, so 4% x 150 = 6.00.
        Assert.Equal(6.00m, Withhold(150m, 52));
    }

    [Fact]
    public void WageLowerThanTheAllowances_WithholdsNothing()
    {
        // weekly 70 less 1 allowance of 79.81 is below zero.
        Assert.Equal(0m, Withhold(70m, 52, 1));
        Assert.Equal(0m, Withhold(0m, 26));
    }

    [Fact]
    public void TopBracket_Annual()
    {
        // 85,025 + 8.95% x (1,200,000 - 1,000,000) = 85,025 + 17,900 = 102,925.
        Assert.Equal(102925.00m, Withhold(1200000m, 1));
    }

    [Fact]
    public void TopBracket_Biweekly()
    {
        // 3,270.19 + 8.95% x (50,000 - 38,461.54 = 11,538.46) = 3,270.19 + 1,032.69217 = 4,302.88217.
        Assert.Equal(4302.88m, Withhold(50000m, 26));
    }

    [Fact]
    public void Bonus_IsTaxedWithTheRegularWages()
    {
        // The guide treats bonuses as wages: biweekly 2,000 + 500 = 2,500; 134.62 + 8.5% x (2,500 - 2,307.69 = 192.31) = 150.96635.
        Assert.Equal(150.97m, Withhold(2000m, 26, supplemental: 500m));
    }

    [Theory]
    [InlineData("single")]
    [InlineData("marriedJointly")]
    [InlineData("headOfHousehold")]
    [InlineData("marriedSeparately")]
    [InlineData("marriedSeparatelySameReturn")]
    public void EveryFilingStatus_UsesTheSameTable(string status)
    {
        // The percentage table is printed once for all five D-4 statuses (weekly 1,000 with 1 allowance: 920.19; 42.31 + 6.5% x 150.96 = 52.1224).
        Assert.Equal(52.12m, Withhold(1000m, 52, 1, status: status));
    }

    [Fact]
    public void ANonresident_HasNothingWithheld()
    {
        // FR-230: DC withholds only from employees who reside or are domiciled in DC.
        Assert.Equal(0m, Withhold(2000m, 26, resident: false, homeState: "VA"));
    }

    [Fact]
    public void DomicileInAnotherState_HasNothingWithheld()
    {
        // D-4 line 5: a domicile outside DC is the nonresident certificate.
        Assert.Equal(0m, Withhold(2000m, 26, domicileElsewhere: true));
    }

    [Fact]
    public void MissingCertificate_IsZeroAllowances()
    {
        // FR-230: without a D-4 the employer withholds as if no allowances were claimed (weekly 1,000: 57.31).
        var input = new UsStateWithholdingInput(Rates(), 1000m, 0m, 52, PayDate, new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "DC");
        Assert.Equal(57.31m, new DcWithholding().Withhold(input));
    }

    [Fact]
    public void AnUnlistedPayFrequency_AnnualisesTheWages()
    {
        // 104 pays: 500 x 104 = 52,000 less 4,150 = 47,850; 2,200 + 6.5% x 7,850 = 2,710.25; / 104 = 26.0601 (rounded to 26.06).
        Assert.Equal(26.06m, Withhold(500m, 104, 1));
    }

    [Fact]
    public void CarriedForwardEdition_HasTheSameFormula()
    {
        UsStateRates rates = UsTestEditions.Load("2027-01").StateFor("DC", new DateTime(2027, 1, 15))!;
        Assert.True(rates.CarriedForward);
        var input = new UsStateWithholdingInput(rates, 1000m, 0m, 52, new DateTime(2027, 1, 15), new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "DC");
        Assert.Equal(57.31m, new DcWithholding().Withhold(input));
    }

    [Fact]
    public void Engine_ShowsStateUnemploymentCrossingTheBaseAndTheProgram()
    {
        // Biweekly 2,000, 2 allowances: state 93.87 (see the biweekly row above). 9,000 base - 8,800 earlier = 200 x 2.7% = 5.40. PFL: 2,000 x 0.75% = 15.00, employer only.
        Employee employee = Employee("DC", us: new UsEmployee());
        employee.Us!.StateForm.Fields[UsStateForm.AllowancesKey] = "2";
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:DC", TaxableWages = 8800m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);

        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m,
            yearToDate: UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null)));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:DC");
        Assert.Equal(93.87m, state.Employee);
        Assert.Equal(2000m, state.TaxableWages);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:DC");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(5.40m, sui.Employer);

        UsTaxLine pfl = Assert.Single(result.Taxes, t => t.Code == "program:DC:PFL");
        Assert.Equal(0m, pfl.Employee);
        Assert.Equal(15.00m, pfl.Employer);
        Assert.Equal(2000m, pfl.TaxableWages);
    }
}
