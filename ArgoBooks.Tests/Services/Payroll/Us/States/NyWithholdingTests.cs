using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

/// <summary>New York withholding by NYS-50-T-NYS (1/26): Method II exact calculation, Method III top rates and the 11.70% supplemental rate.</summary>
public class NyWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    private static readonly NyWithholding Ny = new();

    private static UsStateForm Form(string filing = "single", int allowances = 0) => new()
    {
        Fields = { [UsStateForm.FilingStatusKey] = filing, [UsStateForm.AllowancesKey] = allowances.ToString() },
    };

    private static decimal Withhold(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m, string edition = "2026-07") =>
        Ny.Withhold(new UsStateWithholdingInput(
            UsTestEditions.Load(edition).StateFor("NY", PayDate)!, wages, supplemental, periods, PayDate, form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "NY"));

    [Theory]
    [InlineData("Single example 1, weekly 400, 3 exemptions: net 199.95, table II-A line 2: 36.95 x .044 = 1.63 + 6.38", "single", 3, 52, "400", "8.01")]
    // The guide prints 12.43 and 258.51 for single example 2, but 165.00 x .0753 = 12.4245, which rounds to 12.42, so 12.42 + 246.08 = 258.50.
    [InlineData("Single example 2, semimonthly 5000, 1 exemption: net 4650.00, table II-C line 7: 165.00 x .0753 = 12.42 + 246.08", "single", 1, 24, "5000", "258.50")]
    [InlineData("Single example 3, monthly 50000, 3 exemptions: net 49133.40, table II-D line 10: 27016.40 x .0735 = 1985.71 + 1590.92", "single", 3, 12, "50000", "3576.63")]
    [InlineData("Married example 1, weekly 400, 4 exemptions: net 170.10, table II-A line 2: 7.10 x .044 = .31 + 6.38", "married", 4, 52, "400", "6.69")]
    [InlineData("Married example 3, monthly 50000, 3 exemptions: net 49087.60, table II-D line 11: 17987.60 x .0735 = 1322.09 + 2300.00", "married", 3, 12, "50000", "3622.09")]
    // The guide prints 248.11 for married example 2 (58.80 x .070 = 4.15), but its table line 7 rate is .0707: 58.80 x .0707 = 4.157 = 4.16, + 243.96 = 248.12.
    [InlineData("Married example 2, semimonthly 5000, 3 exemptions: net 4543.80, table II-C line 7: 58.80 x .0707 = 4.16 + 243.96", "married", 3, 24, "5000", "248.12")]
    public void GuideExamples(string step, string filing, int allowances, int periods, string wages, string expected)
    {
        Assert.NotEmpty(step);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Withhold(decimal.Parse(wages, CultureInfo.InvariantCulture), periods, Form(filing, allowances)));
    }

    [Theory]
    [InlineData("Single weekly 100, 0 exemptions: table A 142.30 is more than the wages, so no net wages and no tax", "single", 0, 52, "100", "0")]
    [InlineData("Single weekly 305.30, 0 exemptions: net exactly 163 starts table II-A line 2: 0 x .044 + 6.38", "single", 0, 52, "305.30", "6.38")]
    [InlineData("Single monthly 1000, 0 exemptions: net 383.30, table II-D line 1: 383.30 x .039 = 14.95", "single", 0, 12, "1000", "14.95")]
    [InlineData("Married biweekly 2000, 2 exemptions: 305.80 + 2 x 38.50 = 382.80, net 1617.20, table II-B line 4: 1082.20 x .054 = 58.44 + 22.54", "married", 2, 26, "2000", "80.98")]
    [InlineData("Single semimonthly 9000, 0 exemptions: net 8691.65, table II-C line 8: 2122.65 x .064 = 135.85 + 403.04", "single", 0, 24, "9000", "538.89")]
    [InlineData("Married monthly 40000, 10 exemptions: 662.50 + 10 x 83.30 = 1495.50, net 38504.50, table II-D line 11: 7404.50 x .0735 = 544.23 + 2300.00", "married", 10, 12, "40000", "2844.23")]
    [InlineData("Single weekly 10000, 0 exemptions: net 9857.70, table II-A line 10: 4753.70 x .0735 = 349.40 + 367.13", "single", 0, 52, "10000", "716.53")]
    [InlineData("Married weekly 1000, 11 exemptions: table C past 10 exemptions, 152.90 + 11 x 19.25 = 364.65, net 635.35, table II-A line 4: 368.35 x .054 = 19.89 + 11.27", "married", 11, 52, "1000", "31.16")]
    [InlineData("Married weekly 500, 1 exemption: 152.90 + 19.25 = 172.15, net 327.85, table II-A line 4: 60.85 x .054 = 3.29 + 11.27", "married", 1, 52, "500", "14.56")]
    [InlineData("Married but withhold at higher single rate, monthly 3000, 1 exemption: single table 616.70 + 83.30 = 700.00, net 2300, table II-D line 4: 1142 x .054 = 61.67 + 48.83", "marriedHigherSingle", 1, 12, "3000", "110.50")]
    [InlineData("Single biweekly 3000, 0 exemptions: net 2715.40, table II-B line 4: 2180.40 x .054 = 117.74 + 22.54", "single", 0, 26, "3000", "140.28")]
    [InlineData("Married semimonthly 60000, 0 exemptions: net 59668.75, table II-C line 12 (married only): 14770.75 x .0765 = 1129.96 + 3307.04", "married", 0, 24, "60000", "4437.00")]
    public void WorkedByHandFromTheTables(string step, string filing, int allowances, int periods, string wages, string expected)
    {
        Assert.NotEmpty(step);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Withhold(decimal.Parse(wages, CultureInfo.InvariantCulture), periods, Form(filing, allowances)));
    }

    [Fact]
    public void MethodIII_Single_UsesTheTopRateOnAnnualizedNetWages()
    {
        // Monthly 1,000,000 less 616.70 = 999,383.30; annualized 11,992,599.60 is in the 5,000,000 to 25,000,000 row (.1110); 999,383.30 x .1110 = 110,931.5463.
        Assert.Equal(110931.55m, Withhold(1_000_000m, 12, Form("single")));
    }

    [Fact]
    public void MethodIII_Married_StartsAtTheMarriedLimit()
    {
        // Weekly 50,000 less 152.90 = 49,847.10, past the married weekly 41,449 limit; annualized 2,592,049.20 is in the .1045 row; 49,847.10 x .1045 = 5,209.022.
        Assert.Equal(5209.02m, Withhold(50_000m, 52, Form("married")));
    }

    [Fact]
    public void Supplemental_IsTaxedAtElevenPointSevenPercent_BesideTheRegularTax()
    {
        // Regular biweekly 2,000, 1 exemption: 284.60 + 38.50 = 323.10, net 1676.90, table II-B line 4: 1141.90 x .054 = 61.66 + 22.54 = 84.20; bonus 1,000 x .1170 = 117.00.
        Assert.Equal(201.20m, Withhold(2000m, 26, Form("single", 1), supplemental: 1000m));
    }

    [Fact]
    public void Supplemental_WithNoTaxOnTheRegularWages_IsAddedToThem_MethodB()
    {
        // 2 allowances take 284.60 + 2 x 38.50 = 361.60, so 350 has no tax; 1,350 nets 988.40, table II-B line 4: 453.40 x .054 = 24.48 + 22.54 = 47.02, where 11.70% would be 117.00.
        Assert.Equal(47.02m, Withhold(350m, 26, Form("single", 2), supplemental: 1000m));
    }

    [Fact]
    public void Supplemental_WithNoRegularWages_IsOnlyTheFlatRate()
    {
        // 1,000 x .1170 = 117.00.
        Assert.Equal(117.00m, Withhold(0m, 26, Form("single", 1), supplemental: 1000m));
    }

    [Fact]
    public void MissingFormFields_ReadAsSingleWithNoExemptions()
    {
        // Weekly 400 less 142.30 = 257.70, table II-A line 3 (225 to 267): 32.70 x .0515 = 1.68 + 9.08.
        Assert.Equal(10.76m, Withhold(400m, 52, new UsStateForm()));
    }

    [Fact]
    public void AnUnsupportedPayPeriodCount_IsRefused()
    {
        Assert.Throws<UsPayrollNotSupportedException>(() => Withhold(1000m, 4, Form()));
    }

    [Fact]
    public void FormFields_FollowTheIt2104Certificate()
    {
        Assert.True(Ny.IsImplemented);
        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey], Ny.FormFields.Select(f => f.Key));

        UsStateFormField status = Ny.FormFields[0];
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["single", "married", "marriedHigherSingle"], status.Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Count, Ny.FormFields[1].Kind);
    }

    [Fact]
    public void Edition2026_HoldsNewYorksProgramsAndUnemployment()
    {
        UsStateRates ny = UsTestEditions.Load("2026-07").StateFor("NY", PayDate)!;

        Assert.False(ny.CarriedForward);
        Assert.Equal(17600m, ny.Unemployment.WageBase);
        Assert.Equal(0.041m, ny.Unemployment.NewEmployerRate);
        UsProgramRates pfl = Assert.Single(ny.Programs, p => p.Code == "PFL");
        Assert.Equal(0.00432m, pfl.EmployeeRate);
        Assert.Equal(411.91m, pfl.EmployeeMaxPerYear);
        UsProgramRates dbl = Assert.Single(ny.Programs, p => p.Code == "DBL");
        Assert.Equal(0.005m, dbl.EmployeeRate);
        Assert.Equal(120m, dbl.WeeklyWageCap);
    }

    [Fact]
    public void Edition2027_HoldsTheJanuary2027TablesAndTheNewProgramFigures()
    {
        UsStateRates ny = UsTestEditions.Load("2027-01").StateFor("NY", new DateTime(2027, 2, 1))!;

        Assert.False(ny.CarriedForward);
        Assert.Equal(18600m, ny.Unemployment.WageBase);
        UsProgramRates pfl = Assert.Single(ny.Programs, p => p.Code == "PFL");
        Assert.Equal(0.00452m, pfl.EmployeeRate);
        Assert.Equal(451.81m, pfl.EmployeeMaxPerYear);
    }

    private static decimal Withhold2027(decimal wages, int periods, UsStateForm form) =>
        Ny.Withhold(new UsStateWithholdingInput(
            UsTestEditions.Load("2027-01").StateFor("NY", new DateTime(2027, 1, 1))!, wages, 0m, periods, new DateTime(2027, 1, 1), form,
            new UsW4(), 0m, 0m, 0m, 0m, true, "NY"));

    [Theory]
    [InlineData("2027 single example 1, weekly 400, 3 exemptions: net 199.95, line 2: 36.95 x .0430 = 1.59 + 6.21", "single", 3, 52, "400", "7.80")]
    [InlineData("2027 single example 2, semimonthly 5000, 1 exemption: net 4650.00, line 7: 165.00 x .0744 = 12.28 + 241.63", "single", 1, 24, "5000", "253.91")]
    [InlineData("2027 single example 3, monthly 50000, 3 exemptions: net 49133.40, line 10: 27016.40 x .0735 = 1985.71 + 1590.92", "single", 3, 12, "50000", "3576.63")]
    [InlineData("2027 married example 1, weekly 400, 4 exemptions: net 170.10, line 2: 7.10 x .0430 = .31 + 6.21", "married", 4, 52, "400", "6.52")]
    [InlineData("2027 married example 2, semimonthly 5000, 3 exemptions: net 4543.80, line 7: 58.80 x .0697 = 4.10 + 239.50", "married", 3, 24, "5000", "243.60")]
    [InlineData("2027 married example 3, monthly 50000, 3 exemptions: net 49087.60, line 11: 17987.60 x .0735 = 1322.09 + 2299.92", "married", 3, 12, "50000", "3622.01")]
    [InlineData("2027 single weekly 1500: net 1357.70, line 4: 1090.70 x .0530 = 57.81 + 11.00", "single", 0, 52, "1500", "68.81")]
    [InlineData("2027 married biweekly 3000: net 2694.20, line 4: 2159.20 x .0530 = 114.44 + 22.00", "married", 0, 26, "3000", "136.44")]
    [InlineData("2027 single semimonthly 3800: net 3491.65, line 5: 131.65 x .0580 = 7.64 + 171.21", "single", 0, 24, "3800", "178.85")]
    [InlineData("2027 single biweekly 5000: net 4715.40, line 7: 575.40 x .0744 = 42.81 + 223.04", "single", 0, 26, "5000", "265.85")]
    public void January2027_WorkedByHandFromTheTables(string step, string filing, int allowances, int periods, string wages, string expected)
    {
        Assert.NotEmpty(step);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Withhold2027(decimal.Parse(wages, CultureInfo.InvariantCulture), periods, Form(filing, allowances)));
    }

    [Fact]
    public void ThroughTheEngine_ShowsTheStateUnemploymentAcrossTheBaseAndEveryProgram()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = UsEngineTestData.Employee("NY");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:NY", TaxableWages = 16000m, Withheld = 656m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        var engine = new UsPayrollEngine(new UsStateWithholdingRegistry(), new FakeLocals());
        UsPayResult result = engine.Calculate(new UsPayInput(
            employee, new UsPayAmounts(3000m, 0m, 0m, 0m, 0m, 0m), PayDate, 26, null, rates, ytd, 5, 0m));

        // Single, 0 exemptions: biweekly 3000 less 284.60 = 2715.40, table II-B line 4: 2180.40 x .054 = 117.74 + 22.54 = 140.28.
        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:NY");
        Assert.Equal(140.28m, state.Employee);
        Assert.Equal("New York State Department of Taxation and Finance", state.AgencyName);

        // 17,600 - 16,000 = 1,600 under the base; 1,600 x .041 = 65.60.
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NY");
        Assert.Equal(1600m, sui.TaxableWages);
        Assert.Equal(65.60m, sui.Employer);

        // PFL 3000 x .00432 = 12.96; DBL wages capped at 120 x 52 / 26 = 240, 240 x .005 = 1.20.
        UsTaxLine pfl = Assert.Single(result.Taxes, t => t.Code == "program:NY:PFL");
        Assert.Equal(12.96m, pfl.Employee);
        UsTaxLine dbl = Assert.Single(result.Taxes, t => t.Code == "program:NY:DBL");
        Assert.Equal(240m, dbl.TaxableWages);
        Assert.Equal(1.20m, dbl.Employee);
    }
}
