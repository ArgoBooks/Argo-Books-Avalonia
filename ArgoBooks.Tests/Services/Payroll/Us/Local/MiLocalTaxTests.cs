using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

// Rates and exemptions come from the Grand Rapids list of Michigan income tax cities; the method and the Detroit examples from Treasury's 2026 Form 5469.
public class MiLocalTaxTests
{
    private static readonly UsPayrollRateTable Rates = UsTestEditions.Load("2026-07");
    private static readonly MiLocalTax Tax = new();

    private static UsLocalAreaRates Area(string id) => Rates.Area(id) ?? throw new InvalidOperationException($"{id} is missing from the 2026-07 edition.");

    private static UsStateForm Form(decimal exemptions, decimal? workPercent = null, bool dw4 = true)
    {
        var form = new UsStateForm();
        form.Fields["dw4"] = dw4 ? "true" : "false";
        form.Fields["exemptions"] = exemptions.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (workPercent != null)
        {
            form.Fields["workPercent"] = workPercent.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return form;
    }

    private static IReadOnlyList<UsTaxLine> Run(string[] home, string[] work, decimal wages, int periods, UsStateForm? form,
        decimal supplemental = 0m) =>
        Tax.Calculate(new UsLocalTaxInput(Rates, Employee("MI"), home.Select(Area).ToList(), work.Select(Area).ToList(),
            wages, supplemental, periods, PayDate, 0m, wages + supplemental, new UsYearToDate(), form, null));

    private static UsTaxLine Line(IReadOnlyList<UsTaxLine> lines, string areaId) =>
        Assert.Single(lines, l => l.Code == $"local:{areaId}");

    #region Detroit

    [Fact]
    public void Detroit_ResidentSourceExample_WeeklyThreeExemptions()
    {
        // Form 5469: $200.00 weekly, 3 exemptions of $11.54: 200.00 - 34.62 = 165.38; 165.38 x 0.024 = 3.97.
        IReadOnlyList<UsTaxLine> lines = Run(["MI-DETROIT"], [], 200m, 52, Form(3));

        UsTaxLine line = Line(lines, "MI-DETROIT");
        Assert.Equal(3.97m, line.Employee);
        Assert.Equal(165.38m, line.TaxableWages);
        Assert.Equal(0m, line.Employer);
        Assert.Equal("local:MI-TREASURY-DETROIT", line.AgencyId);
    }

    [Theory]
    [InlineData(52, 11.54)]
    [InlineData(26, 23.08)]
    [InlineData(24, 25.00)]
    [InlineData(12, 50.00)]
    public void Detroit_ExemptionValuePerPeriod_MatchesTheGuideTable(int periods, decimal exemption)
    {
        // One exemption on wages of 1,000: (1,000 - table value) x 0.024 by hand.
        decimal expected = Round((1000m - exemption) * 0.024m);

        Assert.Equal(expected, Line(Run(["MI-DETROIT"], [], 1000m, periods, Form(1)), "MI-DETROIT").Employee);
    }

    [Fact]
    public void Detroit_NonresidentWorkingSixtyPercentInDetroit()
    {
        // Form 5469: 60% of 200.00 = 120.00; one weekly exemption 11.54 leaves 108.46; 108.46 x 0.012 = 1.30152 = 1.30.
        IReadOnlyList<UsTaxLine> lines = Run([], ["MI-DETROIT"], 200m, 52, Form(1, 60m));

        UsTaxLine line = Line(lines, "MI-DETROIT");
        Assert.Equal(1.30m, line.Employee);
        Assert.Equal(108.46m, line.TaxableWages);
    }

    [Fact]
    public void Detroit_NonresidentBelowTwentyFivePercent_PaysNothing()
    {
        // The predominant place of employment needs 25% or more of the employee's pay.
        Assert.Empty(Run([], ["MI-DETROIT"], 2000m, 26, Form(1, 24m)));
    }

    [Fact]
    public void Detroit_NonresidentAtExactlyTwentyFivePercent_Pays()
    {
        // 25% of 2,000 = 500.00; minus 1 biweekly exemption 23.08 = 476.92; x 0.012 = 5.72304 = 5.72.
        Assert.Equal(5.72m, Line(Run([], ["MI-DETROIT"], 2000m, 26, Form(1, 25m)), "MI-DETROIT").Employee);
    }

    [Fact]
    public void Detroit_ResidentWorkingInAnotherTaxCity_IsChargedLessThatCitysTax()
    {
        // Biweekly 2,000, 2 exemptions x 23.08 = 46.16: Lansing charges its 0.5% non-resident rate on 1,953.84 = 9.7692 = 9.77.
        // Detroit 2.4% on 1,953.84 = 46.89216 = 46.89, less Lansing's 9.77 = 37.12.
        IReadOnlyList<UsTaxLine> lines = Run(["MI-DETROIT"], ["MI-LANSING"], 2000m, 26, Form(2));

        Assert.Equal(2, lines.Count);
        Assert.Equal(37.12m, Line(lines, "MI-DETROIT").Employee);
        Assert.Equal(9.77m, Line(lines, "MI-LANSING").Employee);
    }

    [Fact]
    public void Detroit_ResidentWorkingUnderAQuarterInAnotherCity_PaysTheFullDetroitRate()
    {
        // 20% in Grand Rapids is under the 25% rule, so Grand Rapids withholds nothing and Detroit takes 2.4% of 2,000 - 23.08 = 1,976.92: 47.44608 = 47.45.
        IReadOnlyList<UsTaxLine> lines = Run(["MI-DETROIT"], ["MI-GRANDRAPIDS"], 2000m, 26, Form(1, 20m));

        Assert.Equal(47.45m, Assert.Single(lines).Employee);
        Assert.Equal("local:MI-DETROIT", lines[0].Code);
    }

    [Fact]
    public void Detroit_SavedFormWithoutTheCertificate_TaxesANonresidentAtTheResidentRateWithNoExemptions()
    {
        // DW-4 not on file: 2,000 x 2.4% = 48.00, ignoring the 2 exemptions and the 60% share entered.
        UsTaxLine line = Line(Run([], ["MI-DETROIT"], 2000m, 26, Form(2, 60m, dw4: false)), "MI-DETROIT");

        Assert.Equal(48.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Fact]
    public void Detroit_BonusIsTaxedInFullWithNoExemptions()
    {
        // Regular 2,000 less 2 x 23.08 = 1,953.84, plus the 1,000 bonus untouched = 2,953.84; x 0.024 = 70.89216 = 70.89.
        Assert.Equal(70.89m, Line(Run(["MI-DETROIT"], [], 2000m, 26, Form(2), supplemental: 1000m), "MI-DETROIT").Employee);
    }

    [Fact]
    public void Detroit_NoCertificate_TaxesEverythingAtTheResidentRateWithNoExemptions()
    {
        // The guide: without Form 5527 the tax is withheld at the resident rate with no exemptions. 2,000 x 0.024 = 48.00, even for a work area.
        Assert.Equal(48.00m, Line(Run([], ["MI-DETROIT"], 2000m, 26, null), "MI-DETROIT").Employee);
    }

    [Fact]
    public void Detroit_ExemptionsLargerThanThePayLeaveNothingToTax()
    {
        // 30.00 - 3 x 23.08 = 30.00 - 69.24 is below zero, so nothing is taxed.
        Assert.Empty(Run(["MI-DETROIT"], [], 30m, 26, Form(3)));
    }

    [Fact]
    public void Detroit_RatesAndCollectorFollowTheGuide()
    {
        UsLocalAreaRates detroit = Area("MI-DETROIT");
        Assert.Equal(0.024m, detroit.ResidentRate);
        Assert.Equal(0.012m, detroit.NonresidentRate);
        Assert.Equal("2.4% resident, 1.2% non-resident", detroit.RateText);

        UsCollector collector = Assert.Single(Rates.Collectors, c => c.Id == detroit.CollectorId);
        UsDepositOption deposit = Assert.Single(collector.Deposits);
        Assert.Equal(UsDepositFrequency.Monthly, deposit.Frequency);
        Assert.Equal("dayOfNextMonth", deposit.Due.Rule);
        Assert.Equal(15, deposit.Due.Day);
    }

    #endregion

    #region Other cities

    [Fact]
    public void GrandRapids_ResidentBiweekly_OneExemption()
    {
        // 1.5% resident, $600 exemption: 600 / 26 = 23.08; 2,000 - 23.08 = 1,976.92; x 0.015 = 29.6538 = 29.65.
        Assert.Equal(29.65m, Line(Run(["MI-GRANDRAPIDS"], [], 2000m, 26, Form(1)), "MI-GRANDRAPIDS").Employee);
    }

    [Fact]
    public void Grayling_ExemptionIsThreeThousand()
    {
        // 1% resident, $3,000 exemption: 3,000 / 12 = 250.00; 4,000 - 250 = 3,750; x 0.01 = 37.50.
        Assert.Equal(37.50m, Line(Run(["MI-GRAYLING"], [], 4000m, 12, Form(1)), "MI-GRAYLING").Employee);
    }

    [Fact]
    public void BattleCreek_NonresidentPaysHalfTheResidentRate()
    {
        // 0.5% non-resident, $750 exemption: 750 / 24 = 31.25; 3,000 - 31.25 = 2,968.75; x 0.005 = 14.84375 = 14.84.
        Assert.Equal(14.84m, Line(Run([], ["MI-BATTLECREEK"], 3000m, 24, Form(1)), "MI-BATTLECREEK").Employee);
    }

    [Fact]
    public void HighlandPark_ResidentTwoPercent_NoExemptionsClaimed()
    {
        // 2.00% resident; no exemptions on the form: 1,500 x 0.02 = 30.00.
        Assert.Equal(30.00m, Line(Run(["MI-HIGHLANDPARK"], [], 1500m, 26, Form(0)), "MI-HIGHLANDPARK").Employee);
    }

    [Fact]
    public void NoCertificate_OtherCitiesTakeNoExemptions()
    {
        // A resident of Albion with no certificate: 1% of 1,000 = 10.00.
        Assert.Equal(10.00m, Line(Run(["MI-ALBION"], [], 1000m, 26, null), "MI-ALBION").Employee);
    }

    [Fact]
    public void ResidentWorkingInTheirOwnCity_IsChargedOnce()
    {
        // Lansing resident working in Lansing pays the resident rate 1%: 1,000 x 0.01 = 10.00, one line.
        Assert.Equal(10.00m, Assert.Single(Run(["MI-LANSING"], ["MI-LANSING"], 1000m, 26, null)).Employee);
    }

    [Fact]
    public void NoAreaChosen_ChargesNothing() => Assert.Empty(Run([], [], 1000m, 26, null));

    [Fact]
    public void FormFields_AskForExemptionsAndTheShareOfPayEarnedInTheCity()
    {
        Assert.Equal(UsStateFormFieldKind.Toggle, Assert.Single(Tax.FormFields, f => f.Key == "dw4").Kind);
        Assert.Contains(Tax.FormFields, f => f.Key == "exemptions");
        Assert.Contains(Tax.FormFields, f => f.Key == "workPercent");
        Assert.True(Tax.IsImplemented);
        Assert.Equal("MI", Tax.State);
    }

    #endregion

    #region Edition data

    [Fact]
    public void Edition_HasTheTwentyFourCitiesTheTreasuryListNames()
    {
        List<UsLocalAreaRates> areas = Rates.LocalAreas.Where(a => a.State == "MI").ToList();

        Assert.Equal(24, areas.Count);
        Assert.All(areas, a => Assert.StartsWith("MI-", a.Id));
        Assert.All(areas, a => Assert.Contains(Rates.Collectors, c => c.Id == a.CollectorId));
        Assert.Equal(0.015m, Area("MI-GRANDRAPIDS").ResidentRate);
        Assert.Equal(0.0075m, Area("MI-GRANDRAPIDS").NonresidentRate);
    }

    [Fact]
    public void Flint_PaysTheStateFromJanuary2027()
    {
        // Treasury administers Flint's income tax beginning January 1, 2027.
        string before = Area("MI-FLINT").CollectorId;
        string after = UsTestEditions.Load("2027-01").Area("MI-FLINT")!.CollectorId;

        Assert.Equal("MI-FLINT", before);
        Assert.Equal("MI-TREASURY-FLINT", after);
    }

    [Fact]
    public void ZipAndCensusLookups_FindTheCity()
    {
        // The Census ZCTA-to-place file lists ZIP 48201 inside Detroit (place 2622000) and 49503 inside Grand Rapids (2634000).
        Assert.Contains("MI-DETROIT", Rates.Zips["48201"]);
        Assert.Contains("MI-GRANDRAPIDS", Rates.Zips["49503"]);
        Assert.Contains("MI-DETROIT", Rates.Census["place:2622000"]);
    }

    #endregion

    #region Engine

    [Fact]
    public void Engine_DetroitResidentWorkingInLansing_ChargesBothCities()
    {
        // 2,000 biweekly, 2 exemptions: Detroit 46.89 less Lansing's 9.77 = 37.12; Lansing 0.5% on 1,953.84 = 9.77 (same figures as the hand case above).
        UsPayrollRateTable edition = Edition(State("MI"));
        edition.LocalAreas.AddRange(Rates.LocalAreas);
        edition.Collectors.AddRange(Rates.Collectors);
        var employee = Employee("MI", us: new UsEmployee
        {
            HomeLocalAreaIds = ["MI-DETROIT"],
            WorkLocalAreaIds = ["MI-LANSING"],
            LocalForms = new Dictionary<string, UsStateForm> { ["MI"] = Form(2) },
        });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("MI", 0.0425m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, edition, 2000m));

        Assert.Equal(37.12m, Assert.Single(result.Taxes, t => t.Code == "local:MI-DETROIT").Employee);
        UsTaxLine lansing = Assert.Single(result.Taxes, t => t.Code == "local:MI-LANSING");
        Assert.Equal(9.77m, lansing.Employee);
        Assert.Equal("City of Lansing income tax", lansing.AgencyName);
    }

    #endregion
}
