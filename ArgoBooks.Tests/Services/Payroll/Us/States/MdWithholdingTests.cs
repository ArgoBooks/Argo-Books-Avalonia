using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Every expected value is hand arithmetic on the 2026 Maryland Employer Withholding Guide: taxable income = wages - standard deduction allowance
// - exemptions x one exemption value, then the state rates (4.75% to 6.5%) on the brackets. The guide's tables add the county rate to these
// rates (for example 8.05% = 4.75% + 3.30%), so the state part is the table's rate less the local rate.
public class MdWithholdingTests
{
    private static readonly MdWithholding Md = new();

    private static UsStateRates Rates() => UsTestEditions.Load("2026-07").States["MD"][0];

    private static UsStateForm Form(string status, int? exemptions, params (string Key, string Value)[] more)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        if (exemptions != null)
        {
            form.Fields[UsStateForm.AllowancesKey] = exemptions.Value.ToString();
        }

        foreach ((string key, string value) in more)
        {
            form.Fields[key] = value;
        }

        return form;
    }

    private static decimal Tax(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m, bool resident = true, string home = "MD") =>
        Md.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, periods, new DateTime(2026, 7, 15), form, new UsW4(), 0m, 0m, 0m, 0m, resident, home));

    [Fact]
    public void IsBuiltAndNamesItsState()
    {
        Assert.True(Md.IsImplemented);
        Assert.Equal("MD", Md.State);
        Assert.NotEmpty(Md.FormFields);
    }

    [Fact]
    public void Weekly_Single_OneExemption_FirstBracket()
    {
        // 1,000 - 65.38 - 61.54 = 873.08; x 4.75% = 41.4713 -> 41.47. (The 3.30% weekly table: 8.05% x 873.08 = 70.28, less 3.30% x 873.08 = 28.81, is 41.47.)
        Assert.Equal(41.47m, Tax(1000m, 52, Form("single", 1)));
    }

    [Fact]
    public void Weekly_MarriedRate_TwoExemptions()
    {
        // 1,500 - 65.38 - 2 x 61.54 = 1,311.54; x 4.75% = 62.2982 -> 62.30.
        Assert.Equal(62.30m, Tax(1500m, 52, Form("married", 2)));
    }

    [Fact]
    public void Biweekly_MarriedRate_ThreeExemptions()
    {
        // 3,000 - 130.76 - 3 x 123.08 = 2,500.00; x 4.75% = 118.75.
        Assert.Equal(118.75m, Tax(3000m, 26, Form("married", 3)));
    }

    [Fact]
    public void SemiMonthly_Single_OneExemption()
    {
        // 5,000 - 141.66 - 133.33 = 4,725.01. Single 5.00% starts at 100,000 / 24 = 4,166.6667: 4,166.6667 x 4.75% = 197.9167
        // + 558.3433 x 5% = 27.9172 -> 225.8339 -> 225.83.
        Assert.Equal(225.83m, Tax(5000m, 24, Form("single", 1)));
    }

    [Fact]
    public void Monthly_Single_NoExemptions()
    {
        // 2,000 - 283.33 = 1,716.67; x 4.75% = 81.5418 -> 81.54.
        Assert.Equal(81.54m, Tax(2000m, 12, Form("single", 0)));
    }

    [Fact]
    public void Quarterly_Single_CrossesTheSecondBracket()
    {
        // 30,000 - 850 - 800 = 28,350. Single 5.00% starts at 100,000 / 4 = 25,000: 25,000 x 4.75% = 1,187.50 + 3,350 x 5% = 167.50 -> 1,355.00.
        Assert.Equal(1355.00m, Tax(30000m, 4, Form("single", 1)));
    }

    [Fact]
    public void Daily_Single_OneExemption()
    {
        // The daily row: 200 - 9.31 - 8.77 = 181.92; x 4.75% = 8.6412 -> 8.64.
        Assert.Equal(8.64m, Tax(200m, 365, Form("single", 1)));
    }

    [Fact]
    public void Weekly_Single_CrossesIntoTheFivePercentBracket()
    {
        // 2,200 - 65.38 - 61.54 = 2,073.08. The single 5.00% bracket starts at 100,000 / 52 = 1,923.0769:
        // 1,923.0769 x 4.75% = 91.3462 + 150.0031 x 5% = 7.5002 -> 98.8464 -> 98.85.
        Assert.Equal(98.85m, Tax(2200m, 52, Form("single", 1)));
    }

    [Fact]
    public void Weekly_MarriedRate_StaysInTheFirstBracketWhereSingleLeavesIt()
    {
        // The same 2,073.08 on the joint brackets (4.75% to 150,000 / 52 = 2,884.62): 2,073.08 x 4.75% = 98.4713 -> 98.47.
        Assert.Equal(98.47m, Tax(2200m, 52, Form("married", 1)));
    }

    [Fact]
    public void MarriedButSingleRate_UsesTheSingleBrackets()
    {
        // MW507's third box: the same 2,073.08 as the single case -> 98.85.
        Assert.Equal(98.85m, Tax(2200m, 52, Form("married-single-rate", 1)));
    }

    [Fact]
    public void Biweekly_Single_TopBracket()
    {
        // 60,000 - 130.76 - 123.08 = 59,746.16. Single tax to 1,000,000 a year is 4,750 + 1,250 + 1,312.50 + 5,500 + 14,375 + 31,250 = 58,437.50,
        // /26 = 2,247.5962 at 38,461.5385; (59,746.16 - 38,461.5385) x 6.5% = 1,383.5004 -> 3,631.0966 -> 3,631.10.
        Assert.Equal(3631.10m, Tax(60000m, 26, Form("single", 1)));
    }

    [Fact]
    public void Annual_Married_TopBracket()
    {
        // 1,300,000 - 3,400 - 2 x 3,200 = 1,290,200. Joint tax to 1,200,000 is 7,125 + 1,250 + 2,625 + 4,125 + 17,250 + 37,500 = 69,875;
        // (1,290,200 - 1,200,000) x 6.5% = 5,863 -> 75,738.00.
        Assert.Equal(75738.00m, Tax(1300000m, 1, Form("married", 2)));
    }

    [Theory]
    [InlineData(52, 95.99)]
    [InlineData(26, 191.99)]
    [InlineData(24, 207.99)]
    [InlineData(12, 416.99)]
    [InlineData(4, 1249.99)]
    [InlineData(1, 4999.99)]
    [InlineData(365, 13.69)]
    public void WagesUnderTheGuidesFloor_WithholdNothing(int periods, double wages) =>
        // "DO NOT WITHHOLD ON GROSS WAGES LESS THAN" $96.00 weekly, $192.00 biweekly, $208.00, $417.00, $1,250.00, $5,000.00 and $13.70 daily.
        Assert.Equal(0m, Tax((decimal)wages, periods, Form("single", 0)));

    [Fact]
    public void WagesAtTheFloor_WithholdOnlyWhatTheAllowancesLeave()
    {
        // Weekly 96.00 - 65.38 = 30.62 with no exemptions; x 4.75% = 1.45445 -> 1.45.
        Assert.Equal(1.45m, Tax(96m, 52, Form("single", 0)));
    }

    [Fact]
    public void AllowancesLargerThanWages_WithholdNothing() =>
        // 100 - 65.38 - 2 x 61.54 is below zero.
        Assert.Equal(0m, Tax(100m, 52, Form("single", 2)));

    [Fact]
    public void NoCertificate_CountsOneExemptionAtTheSingleRate()
    {
        // Guide p. 5: with no certificate, withhold as if one exemption were claimed. Same as the first weekly case: 41.47.
        Assert.Equal(41.47m, Tax(1000m, 52, new UsStateForm()));
    }

    [Fact]
    public void Supplemental_IsTheTopStateRate()
    {
        // Guide p. 9: lump sum annual bonus at the highest state rate, 6.50%. 2,000 x 6.5% = 130.00; the regular 41.47 is unchanged.
        Assert.Equal(171.47m, Tax(1000m, 52, Form("single", 1), supplemental: 2000m));
        Assert.Equal(650.00m, Tax(0m, 52, Form("single", 1), supplemental: 10000m));
    }

    [Fact]
    public void Lines4And5_AreLeftToTheEnginesReciprocityRule()
    {
        // MW507 lines 4 and 5 are reciprocity claims, so the class withholds the same 41.47 and the engine decides.
        Assert.Equal(41.47m, Tax(1000m, 52, Form("single", 1, ("line4", "true")), resident: false, home: "VA"));
        Assert.Equal(41.47m, Tax(1000m, 52, Form("single", 1, ("line5", "true")), resident: false, home: "PA"));
        Assert.True(Md.ClaimsReciprocity(Form("single", 1, ("line4", "true"))));
        Assert.True(Md.ClaimsReciprocity(Form("single", 1, ("line5", "true"))));
        Assert.False(Md.ClaimsReciprocity(Form("single", 1, ("line8", "true"))));
    }

    [Fact]
    public void MilitarySpouse_ClaimingLine8_WithholdsNothing() =>
        Assert.Equal(0m, Tax(1000m, 52, Form("single", 1, ("line8", "true")), resident: false, home: "OH"));

    [Fact]
    public void ResidentTickingANonresidentLine_StillPays() =>
        Assert.Equal(41.47m, Tax(1000m, 52, Form("single", 1, ("line4", "true"))));

    [Fact]
    public void NonresidentWithNoLineClaimed_PaysTheSameStateTax() =>
        Assert.Equal(41.47m, Tax(1000m, 52, Form("single", 1), resident: false, home: "OH"));

    [Fact]
    public void FormFields_FollowTheMw507()
    {
        Assert.Equal(
            [UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey, "line4", "line5", "line6", "line7", "line8"],
            Md.FormFields.Select(f => f.Key).ToArray());
        UsStateFormField status = Md.FormFields[0];
        Assert.Equal(UsStateFormFieldKind.Choice, status.Kind);
        Assert.Equal(["single", "married", "married-single-rate"], status.Options!.Select(o => o.Key).ToArray());
        Assert.Equal(UsStateFormFieldKind.Count, Md.FormFields[1].Kind);
        Assert.All(Md.FormFields.Skip(2), f => Assert.Equal(UsStateFormFieldKind.Toggle, f.Kind));
    }

    [Fact]
    public void StateFile_HoldsTheGuidesFigures()
    {
        UsStateRates md = Rates();
        Assert.True(md.HasIncomeTax);
        Assert.False(md.CarriedForward);
        Assert.Equal("state:MD", md.WithholdingAgency.Id);
        Assert.Equal("sui:MD", md.UnemploymentAgency.Id);
        Assert.Equal(8500m, md.Unemployment.WageBase);
        Assert.Equal(0.026m, md.Unemployment.NewEmployerRate);
        Assert.Empty(md.Programs);
        Assert.NotEmpty(md.Sources);
    }

    [Fact]
    public void Engine_WorkerInMaryland_ShowsStateAndUnemploymentCrossingTheBase()
    {
        // Biweekly 2,000, single, one exemption: 2,000 - 130.76 - 123.08 = 1,746.16; x 4.75% = 82.9426 -> 82.94.
        // Maryland unemployment: 8,500 base with 8,300 paid earlier leaves 200; employer 200 x 2.6% = 5.20. No Maryland program lines.
        var us = new UsEmployee { StateForm = Form("single", 1) };
        Core.Models.Payroll.Employee employee = Employee("MD", us: us);
        employee.EarlierThisYear = new Core.Models.Payroll.EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:MD", TaxableWages = 8300m, Withheld = 215.80m }],
        };
        var data = new Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        var engine = new UsPayrollEngine(new FakeStates(new MdWithholding()), new FakeLocals());
        UsPayResult result = engine.Calculate(Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MD");
        Assert.Equal(82.94m, state.Employee);
        Assert.Equal("state:MD", state.AgencyId);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MD");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(5.20m, sui.Employer);
        Assert.Equal("sui:MD", sui.AgencyId);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:MD"));
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void Rates_ListTheFourReciprocalStatesAndOfferAResidentCredit(string edition)
    {
        UsStateRates md = UsTestEditions.Load(edition).States["MD"][0];

        Assert.Equal(["DC", "PA", "VA", "WV"], md.Reciprocity.OrderBy(s => s).ToArray());
        Assert.True(md.ResidentCredit);
    }

    [Fact]
    public void Engine_MarylandResidentWorkingInVirginiaWithACertificate_IsWithheldByMaryland()
    {
        // Biweekly 2,000, single, one exemption: 1,746.16 x 4.75% = 82.94 withheld for Maryland, none for Virginia.
        var us = new UsEmployee { HomeStateForm = Form("single", 1), HomeStateCertificateFiled = true };
        Core.Models.Payroll.Employee employee = Employee("VA", "MD", us);
        var engine = new UsPayrollEngine(new FakeStates(new MdWithholding()), new FakeLocals());

        UsPayResult result = engine.Calculate(Input(employee, Edition(State("VA"), Rates()), 2000m));

        Assert.Equal(82.94m, Assert.Single(result.Taxes, t => t.Code == "state:MD").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:VA");
    }

    [Fact]
    public void Edition2027_UsesTheMw507StandardDeductionOf3500()
    {
        // 2027 MW507: standard deduction 3,500, biweekly 134.61; 2,000 - 134.61 - 123.08 = 1,742.31 x 4.75% = 82.76.
        UsStateRates md = UsTestEditions.Load("2027-01").States["MD"][0];
        var payDate = new DateTime(2027, 1, 15);
        Assert.Equal(82.76m, Md.Withhold(new UsStateWithholdingInput(md, 2000m, 0m, 26, payDate, Form("single", 1), new UsW4(), 0m, 0m, 0m, 0m, true, "MD")));
    }

    [Theory]
    [InlineData(15, 9.00)]
    [InlineData(14, 0)]
    public void Edition2027_ChargesFamliAtHalfOfPointNinePercentEach_WithNoEmployerShareUnder15(int employees, double employer)
    {
        // FAMLI from January 1, 2027: 0.9% split 0.45% each; 2,000 x 0.45% = 9.00, and under 15 employees only the employee share is owed.
        UsPayrollRateTable rates = UsTestEditions.Load("2027-01");
        UsProgramRates famli = Assert.Single(rates.States["MD"][0].Programs);
        Assert.Equal("famli:MD", famli.Agency.Id);
        Assert.Equal(192300m, famli.WageBase);

        var engine = new UsPayrollEngine(new FakeStates(new MdWithholding()), new FakeLocals());
        UsPayResult result = engine.Calculate(Input(Employee("MD", us: new UsEmployee { StateForm = Form("single", 1) }), rates, 2000m,
            employeeCount: employees) with { PayDate = new DateTime(2027, 1, 15) });

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "program:MD:famli");
        Assert.Equal(9.00m, line.Employee);
        Assert.Equal((decimal)employer, line.Employer);
        Assert.Equal("famli:MD", line.AgencyId);
    }
}
