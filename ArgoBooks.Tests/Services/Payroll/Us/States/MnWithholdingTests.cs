using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the Computer Formula on page 34 of the Minnesota withholding booklet (2026 and 2027 editions).
public class MnWithholdingTests
{
    private static readonly DateTime Pay2026 = new(2026, 7, 15);
    private static readonly DateTime Pay2027 = new(2027, 1, 15);
    private static readonly MnWithholding Mn = new();

    private static UsStateForm Form(string? status = null, int allowances = 0)
    {
        var form = new UsStateForm();
        if (status != null)
        {
            form.Fields["filingStatus"] = status;
        }

        form.Fields["allowances"] = allowances.ToString();
        return form;
    }

    private static decimal Tax(UsStateForm form, decimal wages, int periods, decimal supplemental = 0m, bool resident = true,
        string edition = "2026-07")
    {
        DateTime date = edition == "2026-07" ? Pay2026 : Pay2027;
        UsStateRates rates = UsTestEditions.Load(edition).StateFor("MN", date)!;
        return Mn.Withhold(new UsStateWithholdingInput(rates, wages, supplemental, periods, date, form, new UsW4(), 0m, 0m, 0m, 0m,
            resident, resident ? "MN" : "WI"));
    }

    [Fact]
    public void Implemented_AndFormFieldsAreTheW4MnBoxes()
    {
        Assert.True(Mn.IsImplemented);
        Assert.Equal(["filingStatus", "allowances"], Mn.FormFields.Select(f => f.Key));
        Assert.Equal(["single", "married", "marriedHigherSingle"], Mn.FormFields[0].Options!.Select(o => o.Key));
    }

    [Fact]
    public void EditionFile_HoldsTheBookletFigures()
    {
        UsStateRates mn = UsTestEditions.Load("2026-07").StateFor("MN", Pay2026)!;
        Assert.True(mn.HasIncomeTax);
        Assert.Equal(44000m, mn.Unemployment.WageBase);
        UsProgramRates paidLeave = Assert.Single(mn.Programs);
        Assert.Equal(185000m, paidLeave.WageBase);
        Assert.Equal(0.0088m, paidLeave.EmployerRate);
        Assert.Equal(0.5m, paidLeave.EmployeeDefaultShare);
        Assert.Equal(["MI", "ND"], mn.Reciprocity);
        Assert.Equal(46000m, UsTestEditions.Load("2027-01").StateFor("MN", Pay2027)!.Unemployment.WageBase);
        Assert.Equal(192000m, UsTestEditions.Load("2027-01").StateFor("MN", Pay2027)!.Programs[0].WageBase);
    }

    [Fact]
    public void SingleBiweekly_OneAllowance_2026()
    {
        // 2,000 x 26 = 52,000; minus 5,300 = 46,700; single 38,010 to 114,130: 1,782.09 + 8,690 x 6.8% (590.92) = 2,373.01; / 26 = 91.27, rounds to 91.
        Assert.Equal(91m, Tax(Form("single", 1), 2000m, 26));
    }

    [Fact]
    public void SingleWeekly_NoAllowance_2026()
    {
        // 800 x 52 = 41,600; 1,782.09 + 3,590 x 6.8% (244.12) = 2,026.21; / 52 = 38.97, rounds to 39.
        Assert.Equal(39m, Tax(Form("single", 0), 800m, 52));
    }

    [Fact]
    public void MarriedBiweekly_TwoAllowances_SecondBracket_2026()
    {
        // 3,000 x 26 = 78,000; minus 10,600 = 67,400; married 63,400 to 208,180: 2,605.45 + 4,000 x 6.8% (272) = 2,877.45; / 26 = 110.67, rounds to 111.
        Assert.Equal(111m, Tax(Form("married", 2), 3000m, 26));
    }

    [Fact]
    public void MarriedMonthly_OneAllowance_FirstBracket_2026()
    {
        // 4,000 x 12 = 48,000; minus 5,300 = 42,700; married 14,700 to 63,400: 42,700 - 14,700 = 28,000 x 5.35% = 1,498; / 12 = 124.83, rounds to 125.
        Assert.Equal(125m, Tax(Form("married", 1), 4000m, 12));
    }

    [Fact]
    public void MarriedSemiMonthly_ThreeAllowances_2026()
    {
        // 2,500 x 24 = 60,000; minus 15,900 = 44,100; 44,100 - 14,700 = 29,400 x 5.35% = 1,572.90; / 24 = 65.54, rounds to 66.
        Assert.Equal(66m, Tax(Form("married", 3), 2500m, 24));
    }

    [Fact]
    public void MarriedWithholdAtHigherSingleRate_UsesSingleChart_2026()
    {
        // 1,000 x 52 = 52,000; minus 5,300 = 46,700; single chart 2,373.01 (as the single biweekly case); / 52 = 45.63, rounds to 46.
        Assert.Equal(46m, Tax(Form("marriedHigherSingle", 1), 1000m, 52));
    }

    [Fact]
    public void WageTooLowToWithhold_SingleZeroAllowances_2026()
    {
        // 150 x 26 = 3,900 is not above 4,700, so nothing is withheld.
        Assert.Equal(0m, Tax(Form("single", 0), 150m, 26));
    }

    [Fact]
    public void AllowancesLargerThanWages_StopsAtZero_2026()
    {
        // 400 x 12 = 4,800; minus 1 allowance of 5,300 is below zero, so nothing is withheld.
        Assert.Equal(0m, Tax(Form("single", 1), 400m, 12));
    }

    [Fact]
    public void TopBracketSingle_2026()
    {
        // 10,000 x 26 = 260,000; over 207,850: 14,315.27 + 52,150 x 9.85% (5,136.775) = 19,452.045; / 26 = 748.16, rounds to 748.
        Assert.Equal(748m, Tax(Form("single", 0), 10000m, 26));
    }

    [Fact]
    public void TopBracketMarried_2026()
    {
        // 40,000 x 12 = 480,000; over 352,630: 23,789.82 + 127,370 x 9.85% (12,545.945) = 36,335.765; / 12 = 3,027.98, rounds to 3,028.
        Assert.Equal(3028m, Tax(Form("married", 0), 40000m, 12));
    }

    [Fact]
    public void NoCertificate_IsSingleWithZeroAllowances()
    {
        // The booklet: no W-4MN means single, zero allowances. 2,000 x 26 = 52,000; 1,782.09 + 13,990 x 6.8% (951.32) = 2,733.41; / 26 = 105.13, rounds to 105.
        Assert.Equal(105m, Tax(new UsStateForm(), 2000m, 26));
    }

    [Fact]
    public void Supplemental_IsTablesOnRegularPlusSixAndAQuarterPercent()
    {
        // Method 2: regular 2,000 with one allowance is 91 (as above); the 1,000 bonus is 1,000 x 6.25% = 62.50.
        Assert.Equal(153.50m, Tax(Form("single", 1), 2000m, 26, supplemental: 1000m));
    }

    [Fact]
    public void SupplementalAlone_IgnoresAllowances()
    {
        // 800 x 6.25% = 50.00 whatever the allowances claimed; no regular wages gives no table tax.
        Assert.Equal(50m, Tax(Form("married", 10), 0m, 26, supplemental: 800m));
    }

    [Fact]
    public void Nonresident_ExpectedPayUnderTheMinimum_NothingWithheld_2026()
    {
        // 500 x 26 = 13,000 is under 15,300, so a nonresident has no Minnesota withholding.
        Assert.Equal(0m, Tax(Form("single", 0), 500m, 26, resident: false));
    }

    [Fact]
    public void Resident_SamePay_IsStillWithheld_2026()
    {
        // 13,000 - 4,700 = 8,300 x 5.35% = 444.05; / 26 = 17.08, rounds to 17.
        Assert.Equal(17m, Tax(Form("single", 0), 500m, 26));
    }

    [Fact]
    public void Nonresident_ExpectedPayOverTheMinimum_IsWithheld_2026()
    {
        // 700 x 26 = 18,200; 18,200 - 4,700 = 13,500 x 5.35% = 722.25; / 26 = 27.78, rounds to 28.
        Assert.Equal(28m, Tax(Form("single", 0), 700m, 26, resident: false));
    }

    private static decimal NonresidentBonusAlone(decimal bonus, decimal earlierRegularWages, decimal yearToDateWages) =>
        Mn.Withhold(new UsStateWithholdingInput(UsTestEditions.Load("2026-07").StateFor("MN", Pay2026)!, 0m, bonus, 26, Pay2026,
            Form("single", 0), new UsW4(), 0m, 0m, yearToDateWages, 0m, false, "WI", EarlierRegularWages: earlierRegularWages));

    [Fact]
    public void Nonresident_BonusOnItsOwnCheck_IsJudgedByTheRegularPayAndThePaySoFar_2026()
    {
        // 2,307.69 x 26 + 5,000 = 64,999.94 is expected for the year, so the bonus takes 6.25%: 312.50.
        Assert.Equal(312.50m, NonresidentBonusAlone(5000m, 2307.69m, 0m));

        // No regular pay this period, but 20,000 paid so far this year passes 15,300: 1,000 x 6.25% = 62.50.
        Assert.Equal(62.50m, NonresidentBonusAlone(1000m, 0m, 20000m));

        // 500 x 26 + 1,000 = 14,000 expected, and 5,000 + 1,000 paid this year, are both under 15,300.
        Assert.Equal(0m, NonresidentBonusAlone(1000m, 500m, 5000m));
    }

    [Fact]
    public void SingleBiweekly_OneAllowance_2027()
    {
        // 2,000 x 26 = 52,000; minus 5,500 = 46,500; 2027 single 39,190 to 117,780: 1,839.87 + 7,310 x 6.8% (497.08) = 2,336.95; / 26 = 89.88, rounds to 90.
        Assert.Equal(90m, Tax(Form("single", 1), 2000m, 26, edition: "2027-01"));
    }

    [Fact]
    public void MarriedMonthly_OneAllowance_2027()
    {
        // 4,000 x 12 = 48,000; minus 5,500 = 42,500; 42,500 - 15,100 = 27,400 x 5.35% = 1,465.90; / 12 = 122.16, rounds to 122.
        Assert.Equal(122m, Tax(Form("married", 1), 4000m, 12, edition: "2027-01"));
    }

    [Fact]
    public void Nonresident_MinimumIs15800In2027()
    {
        // 600 x 26 = 15,600 is under 2027's 15,800, so nothing; 2026's 15,300 would withhold (15,600 - 4,700 = 10,900 x 5.35% = 583.15; / 26 = 22.43, rounds to 22).
        Assert.Equal(0m, Tax(Form("single", 0), 600m, 26, resident: false, edition: "2027-01"));
        Assert.Equal(22m, Tax(Form("single", 0), 600m, 26, resident: false));
    }

    [Fact]
    public void Engine_MinnesotaResident_StateUnemploymentCrossingTheBase_AndPaidLeave()
    {
        // Single, 1 allowance, biweekly 2,000: state tax 91 (case above). Unemployment: wage base 44,000, earlier 43,500, so 500 taxable x 1.4% = 7.00.
        // Paid Leave: 2,000 x 0.44% = 8.80 each side, under the 185,000 base. FUTA, Social Security and Medicare are the federal figures.
        var employee = new Employee
        {
            Id = "EMP-001",
            Name = "Pat Doe",
            Province = "MN",
            Address = new ArgoBooks.Core.Models.Common.Address { State = "MN" },
            PayType = PayType.Salary,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee { StateForm = Form("single", 1) },
        };
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:MN", TaxableWages = 43500m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        var input = new UsPayInput(employee, new UsPayAmounts(2000m, 0m, 0m, 0m, 0m, 0m), Pay2026, 26, null, rates,
            UsYearToDate.For(data, employee, Pay2026, null), 5, 0m);

        UsPayResult result = new UsPayrollEngine().Calculate(input);

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MN");
        Assert.Equal(91m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MN");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(7.00m, sui.Employer);
        UsTaxLine leave = Assert.Single(result.Taxes, t => t.Code == "program:MN:PL");
        Assert.Equal(8.80m, leave.Employee);
        Assert.Equal(8.80m, leave.Employer);
        Assert.Equal(2000m, leave.TaxableWages);
        Assert.Equal("sui:MN", leave.AgencyId);
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security" && t.Employee == 124.00m);
        Assert.Contains(result.Taxes, t => t.Code == "medicare" && t.Employee == 29.00m);
        Assert.Contains(result.Taxes, t => t.Code == "futa" && t.Employer == 12.00m);
    }
}
