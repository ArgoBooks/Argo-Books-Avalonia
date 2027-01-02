using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

// Figures come from the Comptroller's 2026 Employer Withholding Guide and Withholding Tax Facts: the standard deduction allowance and
// exemption value for each pay period, and each county's 2026 rate. The 3.20% combined table (state 4.75% + local 3.20% = 7.95%) confirms
// the local tax is the county rate on the same taxable income the state rate is applied to.
public class MdLocalTaxTests
{
    private static readonly UsPayrollRateTable Rates = UsTestEditions.Load("2026-07");

    private static readonly UsPayrollRateTable Rates2027 = UsTestEditions.Load("2027-01");

    private static readonly MdLocalTax Tax = new();

    private static UsLocalAreaRates Area(string id, UsPayrollRateTable? rates = null) => (rates ?? Rates).Area(id)!;

    private static UsLocalTaxInput LocalInput(decimal wages, string? county = null, string home = "MD", int periods = 26, decimal bonus = 0m,
        int? exemptions = 1, string? filing = null, decimal stateTax = 100m, UsPayrollRateTable? rates = null)
    {
        rates ??= Rates;
        var form = new UsStateForm();
        if (exemptions != null)
        {
            form.Fields[UsStateForm.AllowancesKey] = exemptions.Value.ToString();
        }

        if (filing != null)
        {
            form.Fields[UsStateForm.FilingStatusKey] = filing;
        }

        return new UsLocalTaxInput(
            rates,
            Employee("MD", home, new UsEmployee { StateForm = form }),
            county == null ? [] : [Area(county, rates)],
            [],
            wages,
            bonus,
            periods,
            PayDate,
            stateTax,
            wages + bonus,
            new UsYearToDate(),
            null,
            null);
    }

    private static UsTaxLine Single(UsLocalTaxInput input) => Assert.Single(Tax.Calculate(input));

    [Fact]
    public void ItIsImplementedForMaryland()
    {
        Assert.True(Tax.IsImplemented);
        Assert.Equal("MD", Tax.State);
    }

    [Fact]
    public void CountyRateAppliesToWagesLessTheStandardDeductionAndExemption()
    {
        // Howard 3.20%, biweekly 3,000, one exemption: 3,000 - 130.76 - 123.08 = 2,746.16; x 3.20% = 87.87712.
        UsTaxLine line = Single(LocalInput(3000m, "MD-14"));

        Assert.Equal(87.88m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal("local:MD-14", line.Code);
        Assert.Equal("local:MD-COMPTROLLER", line.AgencyId);
        Assert.Equal("Comptroller of Maryland", line.AgencyName);
        Assert.Equal(3000m, line.TaxableWages);
    }

    [Fact]
    public void MonthlyPayUsesTheMonthlyAllowancesAndTheCountysOwnRate()
    {
        // Talbot 2.40%, monthly 5,000, two exemptions: 5,000 - 283.33 - 2 x 266.67 = 4,183.33; x 2.40% = 100.39992.
        UsTaxLine line = Single(LocalInput(5000m, "MD-21", periods: 12, exemptions: 2));

        Assert.Equal(100.40m, line.Employee);
    }

    [Fact]
    public void ARateOtherThanThreeTwentyIsReadFromTheCounty()
    {
        // Garrett 2.65%, weekly 1,200, one exemption: 1,200 - 65.38 - 61.54 = 1,073.08; x 2.65% = 28.43662.
        Assert.Equal(28.44m, Single(LocalInput(1200m, "MD-12", periods: 52)).Employee);
    }

    [Fact]
    public void AnAnnualPayPeriodUsesTheAnnualAllowances()
    {
        // Worcester 2.25%, annual 60,000, three exemptions: 60,000 - 3,400 - 3 x 3,200 = 47,000; x 2.25% = 1,057.50.
        Assert.Equal(1057.50m, Single(LocalInput(60000m, "MD-24", periods: 1, exemptions: 3)).Employee);
    }

    [Fact]
    public void ABlankCertificateCountsOneExemption()
    {
        // Howard 3.20%, biweekly 3,000 with no certificate: same as one exemption, 87.88.
        Assert.Equal(87.88m, Single(LocalInput(3000m, "MD-14", exemptions: null)).Employee);
    }

    [Fact]
    public void ZeroExemptionsTakeOnlyTheStandardDeduction()
    {
        // Howard 3.20%, biweekly 3,000: 3,000 - 130.76 = 2,869.24; x 3.20% = 91.81568.
        Assert.Equal(91.82m, Single(LocalInput(3000m, "MD-14", exemptions: 0)).Employee);
    }

    [Fact]
    public void AnneArundelSingleUsesItsThreeBrackets()
    {
        // Biweekly 5,000, no exemptions: 4,869.24 x 26 = 126,600.24 a year. 50,000 x 2.70% = 1,350.00;
        // 76,600.24 x 2.94% = 2,252.047056; total 3,602.047056; / 26 = 138.5402.
        Assert.Equal(138.54m, Single(LocalInput(5000m, "MD-02", exemptions: 0, filing: "single")).Employee);
    }

    [Fact]
    public void AnneArundelMarriedUsesTheWiderJointBrackets()
    {
        // Same 126,600.24 a year: 75,000 x 2.70% = 2,025.00; 51,600.24 x 2.94% = 1,517.047056; total 3,542.047056; / 26 = 136.2325.
        Assert.Equal(136.23m, Single(LocalInput(5000m, "MD-02", exemptions: 0, filing: "married")).Employee);
    }

    [Fact]
    public void FrederickSingleUsesItsFourBrackets()
    {
        // Biweekly 8,000, no exemptions: 7,869.24 x 26 = 204,600.24 a year. 25,000 x 2.25% = 562.50; 25,000 x 2.75% = 687.50;
        // 100,000 x 2.96% = 2,960.00; 54,600.24 x 3.20% = 1,747.20768; total 5,957.20768; / 26 = 229.1235.
        Assert.Equal(229.12m, Single(LocalInput(8000m, "MD-11", exemptions: 0, filing: "single")).Employee);
    }

    [Fact]
    public void FrederickHeadOfHouseholdUsesTheJointBrackets()
    {
        // Same 204,600.24 a year: 25,000 x 2.25% = 562.50; 75,000 x 2.75% = 2,062.50; 104,600.24 x 2.96% = 3,096.167104;
        // total 5,721.167104; / 26 = 220.0449.
        Assert.Equal(220.04m, Single(LocalInput(8000m, "MD-11", exemptions: 0, filing: "headOfHousehold")).Employee);
    }

    [Fact]
    public void AMarriedFilingSeparatelyEmployeeUsesTheSingleBrackets()
    {
        Assert.Equal(229.12m, Single(LocalInput(8000m, "MD-11", exemptions: 0, filing: "marriedSeparately")).Employee);
    }

    [Fact]
    public void ABonusIsTaxedAtTheCountysHighestRateWithNoAllowances()
    {
        // Howard 3.20%: wages 2,000 - 130.76 - 123.08 = 1,746.16 x 3.20% = 55.87712 -> 55.88; bonus 10,000 x 3.20% = 320.00; line 375.88.
        UsTaxLine line = Single(LocalInput(2000m, "MD-14", bonus: 10000m));

        Assert.Equal(375.88m, line.Employee);
        Assert.Equal(12000m, line.TaxableWages);
    }

    [Fact]
    public void ABonusInAProgressiveCountyUsesItsTopRate()
    {
        // Anne Arundel's top rate is 3.20%: wages 0, bonus 5,000 x 3.20% = 160.00.
        Assert.Equal(160.00m, Single(LocalInput(0m, "MD-02", bonus: 5000m)).Employee);
    }

    [Fact]
    public void ANonresidentPaysTheSpecialTwoTwentyFivePercent()
    {
        // Lives in Texas, works in Maryland, monthly 4,000, one exemption: 4,000 - 283.33 - 266.67 = 3,450.00; x 2.25% = 77.625.
        UsTaxLine line = Single(LocalInput(4000m, home: "TX", periods: 12));

        Assert.Equal(77.63m, line.Employee);
        Assert.Equal("local:MD-NONRES", line.Code);
        Assert.Equal("local:MD-COMPTROLLER", line.AgencyId);
    }

    [Fact]
    public void ANonresidentIgnoresAnyCountyChosen()
    {
        Assert.Equal("local:MD-NONRES", Single(LocalInput(4000m, "MD-14", home: "TX", periods: 12)).Code);
    }

    [Fact]
    public void AResidentWithNoCountyIsTaxedAtTheHighestRate()
    {
        // Unknown county 3.30%, weekly 1,000, one exemption: 1,000 - 65.38 - 61.54 = 873.08; x 3.30% = 28.81164.
        UsTaxLine line = Single(LocalInput(1000m, periods: 52));

        Assert.Equal(28.81m, line.Employee);
        Assert.Equal("local:MD-UNKNOWN", line.Code);
    }

    [Fact]
    public void ANonresidentOwesNoLocalTaxWhenMarylandWithheldNoStateTax()
    {
        // A reciprocal state's resident or a military spouse has no Maryland tax and so no local tax.
        Assert.Empty(Tax.Calculate(LocalInput(3000m, home: "VA", stateTax: 0m)));
        Assert.Empty(Tax.Calculate(LocalInput(3000m, home: "VA", stateTax: 0m) with { Reciprocity = true }));
    }

    [Fact]
    public void AResidentExemptOnTheMw507OwesNoLocalTax()
    {
        UsLocalTaxInput input = LocalInput(3000m, "MD-14", stateTax: 0m);
        input.Employee.Us!.StateForm.Exempt = true;

        Assert.Empty(Tax.Calculate(input));
    }

    [Fact]
    public void AResidentWhoseOtherStateCreditLeavesNoStateTaxStillOwesCountyTax()
    {
        // Guide, Maryland residents who work in Delaware: the withholding keeps the local tax. Howard: (3,000 - 130.76 - 123.08) x 3.20% = 87.88.
        var mw507 = new UsStateForm { Fields = { [UsStateForm.AllowancesKey] = "1" } };
        UsLocalTaxInput input = LocalInput(3000m, "MD-14", stateTax: 0m) with
        {
            Employee = Employee("DE", "MD", new UsEmployee { HomeStateForm = mw507 }),
        };

        Assert.Equal(87.88m, Single(input).Employee);
    }

    [Fact]
    public void AResidentWorkingElsewhereIsTaxedFromTheMarylandCertificate()
    {
        // The MW507 claims 3 exemptions, the DC D-4 1: Howard (3,000 - 130.76 - 3 x 123.08) x 3.20% = 2,500.00 x 3.20% = 80.00.
        var d4 = new UsStateForm { Fields = { [UsStateForm.AllowancesKey] = "1" } };
        var mw507 = new UsStateForm { Fields = { [UsStateForm.AllowancesKey] = "3" } };
        UsLocalTaxInput input = LocalInput(3000m, "MD-14") with
        {
            Employee = Employee("DC", "MD", new UsEmployee { StateForm = d4, HomeStateForm = mw507 }),
        };

        Assert.Equal(80.00m, Single(input).Employee);
    }

    [Fact]
    public void APennsylvaniaResidentClaimingLine5OwesTheRateOfTheCountyTheyWorkIn()
    {
        // MW507 line 5 keeps the county tax where they work. Baltimore County 3.20%, weekly 1,500, one exemption: 1,373.08 x 3.20% = 43.94.
        UsLocalTaxInput input = LocalInput(1500m, home: "PA", periods: 52, stateTax: 0m) with
        {
            WorkAreas = [Area("MD-03")],
            Reciprocity = true,
        };

        UsTaxLine line = Single(input);

        Assert.Equal(43.94m, line.Employee);
        Assert.Equal("local:MD-03", line.Code);
    }

    [Theory]
    [InlineData("line6")]
    [InlineData("line7")]
    public void APennsylvaniaResidentClaimingLine6Or7OwesNoCountyTax(string line)
    {
        // MW507 lines 6 and 7 exempt a York or Adams County resident, or one of a locality that does not tax Maryland residents, from Maryland local tax.
        UsLocalTaxInput input = LocalInput(1500m, home: "PA", periods: 52, stateTax: 0m) with
        {
            WorkAreas = [Area("MD-03")],
            Reciprocity = true,
        };
        input.Employee.Us!.StateForm.Fields[line] = "true";

        Assert.Empty(Tax.Calculate(input));
    }

    [Fact]
    public void ThroughTheEngineAPennsylvaniaResidentClaimingLine5PaysTheWorkCountysTax()
    {
        // Pennsylvania withholds 3,000 x 3.07% = 92.10 instead of Maryland; Baltimore County (3,000 - 130.76 - 123.08) x 3.20% = 87.88.
        var mw507 = new UsStateForm { Fields = { [UsStateForm.AllowancesKey] = "1", ["line5"] = "true" } };
        Employee employee = Employee("MD", "PA", new UsEmployee { StateForm = mw507, WorkLocalAreaIds = ["MD-03"] });
        var engine = new UsPayrollEngine(locals: new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, Rates, 3000m));

        Assert.DoesNotContain(result.Taxes, t => t.Code == UsTaxCodes.State("MD"));
        Assert.Equal(92.10m, Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.State("PA")).Employee);
        Assert.Equal(87.88m, Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.Local("MD-03")).Employee);
    }

    [Fact]
    public void WagesUnderTheAllowancesOweNothing()
    {
        // 100 - 130.76 - 123.08 is below zero.
        Assert.Empty(Tax.Calculate(LocalInput(100m, "MD-14")));
    }

    [Fact]
    public void AMissingAreaInTheEditionRefusesThePay()
    {
        UsPayrollRateTable bare = Edition(State("MD"));

        var error = Assert.Throws<UsPayrollNotSupportedException>(() =>
            Tax.Calculate(LocalInput(3000m) with { Rates = bare }));

        Assert.Contains("Maryland", error.Message);
    }

    [Fact]
    public void ThroughTheEngineAResidentOfMontgomeryPaysItsCountyRate()
    {
        // The fake state class withholds 3,000 x 4.75% = 142.50. Montgomery 3.20%: (3,000 - 130.76 - 123.08) x 3.20% = 87.88.
        UsPayrollRateTable rates = Edition(State("MD"));
        rates.LocalAreas.AddRange(Rates.LocalAreas);
        rates.Collectors.AddRange(Rates.Collectors);
        Employee employee = Employee("MD", us: new UsEmployee
        {
            StateForm = new UsStateForm { Fields = { [UsStateForm.AllowancesKey] = "1" } },
            HomeLocalAreaIds = ["MD-16"],
        });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("MD", 0.0475m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, rates, 3000m));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.State("MD"));
        UsTaxLine local = Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.Local("MD-16"));
        Assert.Equal(142.50m, state.Employee);
        Assert.Equal(87.88m, local.Employee);
        Assert.Equal(UsTaxCodes.LocalAgency("MD-COMPTROLLER"), local.AgencyId);
    }

    [Fact]
    public void ThroughTheEngineANonresidentIsChargedTheSpecialRate()
    {
        // Lives in Ohio, works in Maryland, biweekly 3,000, one exemption: 2,746.16 x 2.25% = 61.7886 -> 61.79.
        UsPayrollRateTable rates = Edition(State("MD"));
        rates.LocalAreas.AddRange(Rates.LocalAreas);
        rates.Collectors.AddRange(Rates.Collectors);
        Employee employee = Employee("MD", "OH", new UsEmployee { StateForm = new UsStateForm { Fields = { [UsStateForm.AllowancesKey] = "1" } } });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("MD", 0.0475m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, rates, 3000m));

        Assert.Equal(61.79m, Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.Local("MD-NONRES")).Employee);
    }

    [Fact]
    public void EveryCountyIsInTheEditionWithItsRateAndCollector()
    {
        UsLocalAreaRates talbot = Area("MD-21");

        Assert.Equal("Talbot County", talbot.Name);
        Assert.Equal("MD", talbot.State);
        Assert.Equal(0.024m, talbot.ResidentRate);
        Assert.Equal(0.0225m, talbot.NonresidentRate);
        Assert.Equal("MD-COMPTROLLER", talbot.CollectorId);
        Assert.Equal("Baltimore City", Area("MD-04").Name);
        Assert.Equal(24, Rates.LocalAreas.Count(a => a.State == "MD" && a.Kind == "county"));
        Assert.Contains(Rates.Collectors, c => c.Id == "MD-COMPTROLLER" && c.Deposits.Count == 4);
    }

    [Fact]
    public void AZipCodeAndACensusCountyLookUpTheirCounty()
    {
        // 21201 is downtown Baltimore; Census county 24510 is Baltimore city and 24031 is Montgomery County.
        Assert.Contains("MD-04", Rates.Zips["21201"]);
        Assert.Contains("MD-16", Rates.Census["county:24031"]);
        Assert.Contains("MD-04", Rates.Census["county:24510"]);
    }

    [Fact]
    public void TheNonresidentAndUnknownAreasCannotBePickedFromAZip()
    {
        Assert.DoesNotContain(Rates.Zips.Values, ids => ids.Contains("MD-NONRES") || ids.Contains("MD-UNKNOWN"));
        Assert.DoesNotContain(Rates.Census.Values, ids => ids.Contains("MD-NONRES") || ids.Contains("MD-UNKNOWN"));
    }

    // The 2027 county rates come from the Department of Legislative Services county tax rate table (CY 2027 column): every county matches 2026
    // except Cecil (2.74% to 2.72%) and Montgomery, whose schedule is set by County Council Resolution 20-1121 (2.70% to 50,000, 3.00% to 150,000,
    // 3.30% above) on Maryland taxable income, with no single and joint split.
    [Fact]
    public void CecilCounty2027RateIsTwoPointSevenTwo()
    {
        // Biweekly 3,000, no exemptions: 3,000 - 130.76 = 2,869.24; x 2.72% = 78.043328.
        Assert.Equal(78.04m, Single(LocalInput(3000m, "MD-08", exemptions: 0, rates: Rates2027)).Employee);
        Assert.Equal(0.0274m, Area("MD-08").ResidentRate);
    }

    [Fact]
    public void Montgomery2027FirstBracketIsTwoSeventy()
    {
        // Biweekly 1,500, no exemptions: 1,369.24 x 26 = 35,600.24 a year, all in the first bracket; x 2.70% = 961.20648; / 26 = 36.9695.
        Assert.Equal(36.97m, Single(LocalInput(1500m, "MD-16", exemptions: 0, filing: "single", rates: Rates2027)).Employee);
    }

    [Fact]
    public void Montgomery2027SecondBracketIsThreePercent()
    {
        // Biweekly 3,000: 2,869.24 x 26 = 74,600.24 a year. 50,000 x 2.70% = 1,350.00; 24,600.24 x 3.00% = 738.0072; total 2,088.0072; / 26 = 80.3080.
        Assert.Equal(80.31m, Single(LocalInput(3000m, "MD-16", exemptions: 0, filing: "single", rates: Rates2027)).Employee);
    }

    [Fact]
    public void Montgomery2027ThirdBracketIsThreeThirty()
    {
        // Biweekly 6,000: 5,869.24 x 26 = 152,600.24 a year. 1,350.00 + 100,000 x 3.00% = 3,000.00 + 2,600.24 x 3.30% = 85.80792;
        // total 4,435.80792; / 26 = 170.6080.
        Assert.Equal(170.61m, Single(LocalInput(6000m, "MD-16", exemptions: 0, filing: "single", rates: Rates2027)).Employee);
    }

    [Fact]
    public void Montgomery2027JointFilersUseTheSameBrackets()
    {
        // The resolution gives one schedule, so the second-bracket case above is 80.31 for a married employee too.
        Assert.Equal(80.31m, Single(LocalInput(3000m, "MD-16", exemptions: 0, filing: "married", rates: Rates2027)).Employee);
    }

    [Fact]
    public void Montgomery2027BonusIsTaxedAtTheTopBracketRate()
    {
        // Wages 0, bonus 5,000 x 3.30% = 165.00.
        Assert.Equal(165.00m, Single(LocalInput(0m, "MD-16", bonus: 5000m, rates: Rates2027)).Employee);
        Assert.Equal(0.0330m, Area("MD-16", Rates2027).ResidentRate);
    }

    [Fact]
    public void Montgomery2026IsStillFlatThreeTwenty()
    {
        // Biweekly 3,000, no exemptions: 2,869.24 x 3.20% = 91.81568.
        Assert.Equal(91.82m, Single(LocalInput(3000m, "MD-16", exemptions: 0)).Employee);
    }
}
