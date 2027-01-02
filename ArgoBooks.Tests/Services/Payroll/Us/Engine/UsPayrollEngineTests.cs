using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

// Federal figures come from the 2026-07 edition; state rates, wage bases and programs are made up for the fakes, which charge a flat rate.
public class UsPayrollEngineTests
{
    /// <summary>An engine whose only state class is New Jersey at a flat 2%.</summary>
    private static UsPayrollEngine Engine() => new(new FakeStates(new FakeStateWithholding("NJ", 0.02m)));

    private static UsTaxLine Tax(UsPayResult result, string code) => Assert.Single(result.Taxes, t => t.Code == code);

    private static UsYearToDate Earlier(Employee employee, params (string Code, decimal Wages, decimal Withheld)[] taxes)
    {
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = taxes.Select(t => new UsTaxAmount { Code = t.Code, TaxableWages = t.Wages, Withheld = t.Withheld }).ToList(),
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        return UsYearToDate.For(data, employee, PayDate, null);
    }

    #region Review Focus 1: yearly limits crossed mid-pay, counting "Earlier this year"

    [Fact]
    public void SocialSecurity_ChargesOnlyThePartUnderTheBase()
    {
        // 184,500 - 184,300 = 200 taxable; 200 x 6.2% = 12.40 each side. Medicare has no base: 1,000 x 1.45% = 14.50.
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("social-security", 184300m, 11426.60m));

        UsPayResult result = Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m, yearToDate: ytd));

        UsTaxLine ss = Tax(result, "social-security");
        Assert.Equal(200m, ss.TaxableWages);
        Assert.Equal(12.40m, ss.Employee);
        Assert.Equal(12.40m, ss.Employer);
        Assert.Equal(14.50m, Tax(result, "medicare").Employee);
    }

    [Fact]
    public void SocialSecurity_AYearOfRoundedPaysWithholdsNoMoreThanTheYearsMaximum()
    {
        // 25 pays of 7,096.25 withhold 439.97 each; the 26th's 439.81 would make 11,439.06, so it takes the 439.75 left of 184,500 x 6.2% = 11,439.00.
        Employee employee = Employee();
        decimal wages = 0m, withheld = 0m;
        UsTaxLine last = new();
        for (int pay = 0; pay < 26; pay++)
        {
            var ytd = new UsYearToDate
            {
                TaxableWages = new Dictionary<string, decimal> { ["social-security"] = wages },
                Employee = new Dictionary<string, decimal> { ["social-security"] = withheld },
            };
            last = Tax(Engine().Calculate(Input(employee, Edition(State("NJ")), 7096.25m, yearToDate: ytd)), "social-security");
            wages += last.TaxableWages;
            withheld += last.Employee;
        }

        Assert.Equal(184500m, wages);
        Assert.Equal(11439.00m, withheld);
        Assert.Equal(439.75m, last.Employee);
        Assert.Equal(439.81m, last.Employer);
    }

    [Fact]
    public void Futa_ChargesOnlyThePartUnderTheBase()
    {
        // 7,000 - 6,800 = 200 taxable; 200 x 0.6% = 1.20, employer only.
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("futa", 6800m, 40.80m));

        UsTaxLine futa = Tax(Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m, yearToDate: ytd)), "futa");

        Assert.Equal(200m, futa.TaxableWages);
        Assert.Equal(0m, futa.Employee);
        Assert.Equal(1.20m, futa.Employer);
    }

    [Fact]
    public void AdditionalMedicare_ChargesOnlyThePartPastTheThreshold()
    {
        // 1,000 x 1.45% = 14.50 each; the employee adds 0.9% on the 800 past 200,000 = 7.20, so 21.70.
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("medicare", 199800m, 2897.10m));

        UsTaxLine medicare = Tax(Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m, yearToDate: ytd)), "medicare");

        Assert.Equal(1000m, medicare.TaxableWages);
        Assert.Equal(21.70m, medicare.Employee);
        Assert.Equal(14.50m, medicare.Employer);
    }

    [Fact]
    public void StateUnemployment_ChargesOnlyThePartUnderTheStateBase()
    {
        // 10,000 - 9,800 = 200 taxable; 200 x 3% new employer rate = 6.00.
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("sui:NJ", 9800m, 294m));

        UsTaxLine sui = Tax(Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m, yearToDate: ytd)), "sui:NJ");

        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(6.00m, sui.Employer);
        Assert.Equal("sui:NJ", sui.AgencyId);
    }

    [Fact]
    public void Traditional401k_ReachingItsLimitMidPayDeductsOnlyTheRemainder()
    {
        // 24,500 - 24,300 = 200 of the 500 asked for; federal wages are 1,000 - 200 = 800.
        Employee employee = Employee(us: new UsEmployee
        {
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 500m }],
        });
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            UsDeductions = [new UsDeductionAmount { Kind = UsDeductionKind.Traditional401k, Amount = 24300m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);

        UsPayResult result = Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m,
            yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        Assert.Equal(200m, Assert.Single(result.Deductions).Amount);
        Assert.Equal(800m, Tax(result, "federal").TaxableWages);
    }

    #endregion

    #region Review Focus 3: voided runs

    [Fact]
    public void WagesFromAVoidedRunStopCountingTowardTheSocialSecurityBase()
    {
        // 183,500 earlier plus a 1,000 run reach the 184,500 base; once that run is voided, 1,000 is taxable again: 62.00.
        Employee employee = Employee();
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            UsTaxes = [new UsTaxAmount { Code = "social-security", TaxableWages = 183500m, Withheld = 11377m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        var run = new PayRun
        {
            Id = "PR-001",
            PayDate = new DateTime(2026, 7, 1),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = employee.Id,
                    BasePay = 1000m,
                    GrossPay = 1000m,
                    Us = new UsPayLine
                    {
                        Taxes = [new UsTaxLine { Code = "social-security", Employee = 62m, Employer = 62m, TaxableWages = 1000m }],
                    },
                },
            ],
        };
        data.PayRuns.Add(run);
        UsPayrollRateTable rates = Edition(State("NJ"));

        UsTaxLine before = Tax(Engine().Calculate(Input(employee, rates, 1000m, yearToDate: UsYearToDate.For(data, employee, PayDate, null))),
            "social-security");
        Assert.NotNull(new UsPayrollService().Void(data, run));
        UsTaxLine after = Tax(Engine().Calculate(Input(employee, rates, 1000m, yearToDate: UsYearToDate.For(data, employee, PayDate, null))),
            "social-security");

        Assert.Equal(0m, before.TaxableWages);
        Assert.Equal(1000m, after.TaxableWages);
        Assert.Equal(62.00m, after.Employee);
    }

    #endregion

    #region Taxable wages per tax

    [Fact]
    public void Traditional401k_LowersFederalAndStateWagesButNotSocialSecurity()
    {
        // 10% of 2,000 = 200; federal and state wages 1,800; Social Security, Medicare, FUTA and unemployment stay at 2,000.
        var nj = new FakeStateWithholding("NJ", 0.02m);
        Employee employee = Employee(us: new UsEmployee
        {
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 10m, IsPercentOfGross = true }],
        });

        UsPayResult result = new UsPayrollEngine(new FakeStates(nj)).Calculate(Input(employee, Edition(State("NJ")), 2000m));

        Assert.Equal(200m, Assert.Single(result.Deductions).Amount);
        Assert.Equal(1800m, Tax(result, "federal").TaxableWages);
        Assert.Equal(2000m, Tax(result, "social-security").TaxableWages);
        Assert.Equal(2000m, Tax(result, "medicare").TaxableWages);
        Assert.Equal(2000m, Tax(result, "futa").TaxableWages);
        Assert.Equal(2000m, Tax(result, "sui:NJ").TaxableWages);
        Assert.Equal(1800m, nj.Last!.Wages);
        Assert.Equal(1800m, Tax(result, "state:NJ").TaxableWages);
    }

    [Fact]
    public void AStateOverrideLeavesStateWagesUnreducedByA401k()
    {
        // The state file says a 401(k) doesn't lower its income tax wages: state wages stay 2,000 while federal wages are 1,800.
        UsStateRates pa = JsonSerializer.Deserialize<UsStateRates>("""
            {
              "state": "PA", "name": "Pennsylvania", "hasIncomeTax": true,
              "unemployment": { "wageBase": 10000, "newEmployerRate": 0.03 },
              "deductionTaxability": { "Traditional401k": { "state": false } }
            }
            """, UsRateJson.Options)!;
        var fake = new FakeStateWithholding("PA", 0.0307m);
        Employee employee = Employee("PA", us: new UsEmployee
        {
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 10m, IsPercentOfGross = true }],
        });

        UsPayResult result = new UsPayrollEngine(new FakeStates(fake)).Calculate(Input(employee, Edition(pa), 2000m));

        Assert.Equal(2000m, fake.Last!.Wages);
        Assert.Equal(2000m, Tax(result, "state:PA").TaxableWages);
        Assert.Equal(61.40m, Tax(result, "state:PA").Employee);
        Assert.Equal(1800m, Tax(result, "federal").TaxableWages);
    }

    [Fact]
    public void AHealthPremiumLowersEveryTaxAndNetPayAddsUp()
    {
        // All wages 900: federal (900 x 26 - 8,600 - 7,500) x 10% / 26 = 28.08; 55.80 + 13.05 + state 18.00; net 1,000 - 100 - 114.93 = 785.07.
        Employee employee = Employee(us: new UsEmployee
        {
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Section125Health, Amount = 100m }],
        });

        UsPayResult result = Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m));

        Assert.Equal(28.08m, Tax(result, "federal").Employee);
        Assert.Equal(55.80m, Tax(result, "social-security").Employee);
        Assert.Equal(13.05m, Tax(result, "medicare").Employee);
        Assert.Equal(18.00m, Tax(result, "state:NJ").Employee);
        Assert.Equal(900m, Tax(result, "sui:NJ").TaxableWages);
        Assert.Equal(1000m, result.GrossPay);
        Assert.Equal(785.07m, result.NetPay);
    }

    #endregion

    #region Federal

    [Fact]
    public void ABonusOnlyPayWithNoFederalTaxWithheldThisYearIsTaxedAsThePeriodsWages()
    {
        // Pub. 15 (2026) p. 24, method 1b: 2,000 x 26 = 52,000; less 8,600 = 43,400. Row at 19,900: 1,240.00 + 12% x 23,500 = 4,060.00. 4,060 / 26 = 156.15.
        var nj = new FakeStateWithholding("NJ", 0.02m);
        UsPayResult result = new UsPayrollEngine(new FakeStates(nj)).Calculate(Input(Employee(), Edition(State("NJ")), 0m, bonus: 2000m));

        UsTaxLine federal = Tax(result, "federal");
        Assert.Equal(156.15m, federal.Employee);
        Assert.Equal(2000m, federal.TaxableWages);
        Assert.Equal(0m, result.FederalRegularWithholding);
        Assert.Equal(156.15m, nj.Last!.FederalWithholding);
        Assert.Equal(0m, nj.Last.FederalRegularWithholding);
    }

    [Fact]
    public void ABonusOnlyPayAfterARegularPayThatWithheldTaxUsesTheFlatRate()
    {
        // An earlier regular pay of 1,000 withheld (26,000 - 8,600 - 7,500) x 10% / 26 = 38.08; the bonus is then 2,000 x 22% = 440.00.
        Employee employee = Employee();
        var data = new CompanyData();
        data.Employees.Add(employee);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-001",
            PayDate = new DateTime(2026, 7, 1),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = employee.Id,
                    BasePay = 1000m,
                    GrossPay = 1000m,
                    Us = new UsPayLine
                    {
                        FederalRegularWithholding = 38.08m,
                        Taxes = [new UsTaxLine { Code = "federal", Employee = 38.08m, TaxableWages = 1000m }],
                    },
                },
            ],
        });

        UsTaxLine federal = Tax(Engine().Calculate(Input(employee, Edition(State("NJ")), 0m, bonus: 2000m,
            yearToDate: UsYearToDate.For(data, employee, PayDate, null))), "federal");

        Assert.Equal(440.00m, federal.Employee);
    }

    [Fact]
    public void ABonusPaidWithRegularWagesThatCarryWithholdingUsesTheFlatRate()
    {
        // Regular 1,000: 26,000 - 8,600 = 17,400; row at 7,500: 10% x 9,900 = 990.00 / 26 = 38.08. Bonus 2,000 x 22% = 440.00. Total 478.08.
        var nj = new FakeStateWithholding("NJ", 0.02m);
        UsPayResult result = new UsPayrollEngine(new FakeStates(nj)).Calculate(Input(Employee(), Edition(State("NJ")), 1000m, bonus: 2000m));

        Assert.Equal(478.08m, Tax(result, "federal").Employee);
        Assert.Equal(38.08m, result.FederalRegularWithholding);
        Assert.Equal(38.08m, nj.Last!.FederalRegularWithholding);
    }

    [Fact]
    public void ABonusPaidWithRegularWagesTooLowToWithholdIsTaxedWithThem()
    {
        // Regular 300 x 26 = 7,800 is under the 8,600 of line 1g, so nothing; together 2,300 x 26 = 59,800 - 8,600 = 51,200: 1,240.00 + 12% x 31,300 = 4,996.00 / 26 = 192.15.
        UsPayResult result = Engine().Calculate(Input(Employee(), Edition(State("NJ")), 300m, bonus: 2000m));

        Assert.Equal(192.15m, Tax(result, "federal").Employee);
        Assert.Equal(0m, result.FederalRegularWithholding);
    }

    [Fact]
    public void ABonusOnItsOwnCheckIsAddedToThePeriodsRegularPay()
    {
        // Regular 1,500 with a 4,000 Step 3 credit withholds nothing; with the 2,000 bonus 91,000 - 8,600 = 82,400: 5,800.00 + 22% x 24,500 = 11,190.00, (11,190 - 4,000) / 26 = 276.54, less the 0 withheld.
        Employee employee = Employee(us: new UsEmployee { W4 = new UsW4 { DependentsAmount = 4000m } });
        UsPayInput input = Input(employee, Edition(State("NJ")), 0m, bonus: 2000m) with { PeriodRegularPay = new UsRegularPay(1500m, 0m) };

        UsPayResult result = Engine().Calculate(input);

        Assert.Equal(276.54m, Tax(result, "federal").Employee);
        Assert.Equal(0m, result.FederalRegularWithholding);
    }

    [Fact]
    public void TheStateGetsTheCompanysEmployeeCount()
    {
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj), new FakeLocals());

        engine.Calculate(Input(Employee(), Edition(State("NJ")), 2000m, employeeCount: 31));

        Assert.Equal(31, nj.Last!.CompanyEmployeeCount);
    }

    [Fact]
    public void ABonusAloneGivesTheStateItsWagesFromThePeriodsRegularPay()
    {
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj), new FakeLocals());
        var earlier = new UsRegularPay(1900m, 150m, new Dictionary<string, decimal> { ["NJ"] = 1800m });

        engine.Calculate(Input(Employee(), Edition(State("NJ")), 0m, bonus: 500m) with { PeriodRegularPay = earlier });

        Assert.Equal(1800m, nj.Last!.EarlierRegularWages);
        Assert.False(nj.Last.FlatRateAllowed);
    }

    [Fact]
    public void ABonusAloneFallsBackToTheFederalWagesForAStateTheEarlierPayDidNotRecord()
    {
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj), new FakeLocals());

        engine.Calculate(Input(Employee(), Edition(State("NJ")), 0m, bonus: 500m) with { PeriodRegularPay = new UsRegularPay(1900m, 150m) });

        Assert.Equal(1900m, nj.Last!.EarlierRegularWages);
    }

    [Fact]
    public void ABonusWithRegularWagesGivesTheStateNoEarlierWagesAndAllowsTheFlatRate()
    {
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj), new FakeLocals());
        var earlier = new UsRegularPay(1900m, 150m, new Dictionary<string, decimal> { ["NJ"] = 1800m });

        engine.Calculate(Input(Employee(), Edition(State("NJ")), 2000m, bonus: 500m) with { PeriodRegularPay = earlier });

        Assert.Equal(0m, nj.Last!.EarlierRegularWages);
        Assert.True(nj.Last.FlatRateAllowed);
    }

    [Fact]
    public void TheStateGetsTheFederalTaxOnRegularWagesWithoutTheBonusTax()
    {
        // The bonus's federal tax is 1,000 x 22% = 220.00; the regular wages' federal tax is what the same pay without a bonus withholds.
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj), new FakeLocals());
        UsPayrollRateTable rates = Edition(State("NJ"));

        UsPayResult withoutBonus = engine.Calculate(Input(Employee(), rates, 1000m));
        decimal regularOnly = Tax(withoutBonus, "federal").Employee;
        UsPayResult withBonus = engine.Calculate(Input(Employee(), rates, 1000m, bonus: 1000m));

        Assert.Equal(regularOnly + 220.00m, Tax(withBonus, "federal").Employee);
        Assert.Equal(regularOnly + 220.00m, nj.Last!.FederalWithholding);
        Assert.Equal(regularOnly, nj.Last.FederalRegularWithholding);
    }

    [Fact]
    public void AnExemptW4WithholdsNoFederalTaxButKeepsTheWages()
    {
        Employee employee = Employee(us: new UsEmployee { W4 = new UsW4 { Exempt = true } });

        UsTaxLine federal = Tax(Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m, bonus: 1000m)), "federal");

        Assert.Equal(0m, federal.Employee);
        Assert.Equal(2000m, federal.TaxableWages);
    }

    [Fact]
    public void AStatutoryEmployeeHasNoFederalIncomeTaxButKeepsTheWagesAndOtherTaxes()
    {
        // Social Security is still 2,000 x 6.2% = 124.00 and Medicare 2,000 x 1.45% = 29.00.
        Employee employee = Employee(us: new UsEmployee { StatutoryEmployee = true });

        UsPayResult result = Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m, bonus: 1000m));

        UsTaxLine federal = Tax(result, "federal");
        Assert.Equal(0m, federal.Employee);
        Assert.Equal(2000m, federal.TaxableWages);
        Assert.Equal(124.00m, Tax(result, "social-security").Employee);
        Assert.Equal(29.00m, Tax(result, "medicare").Employee);
        Assert.Equal(40.00m, Tax(result, "state:NJ").Employee);
    }

    [Fact]
    public void ExemptionFlagsDropSocialSecurityMedicareAndFuta()
    {
        Employee employee = Employee(us: new UsEmployee { ExemptFromSocialSecurityAndMedicare = true, ExemptFromFuta = true });

        UsPayResult result = Engine().Calculate(Input(employee, Edition(State("NJ")), 1000m));

        Assert.Equal(["federal", "sui:NJ", "state:NJ"], result.Taxes.Select(t => t.Code).ToArray());
    }

    #endregion

    #region State unemployment

    [Fact]
    public void Unemployment_UsesTheSetupRowRateOverTheNewEmployerRate()
    {
        // 1,000 x 4.1% = 41.00 with the assigned rate; 1,000 x 3% = 30.00 without a setup row.
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "NJ", UnemploymentRate = 0.041m }] };
        UsPayrollRateTable rates = Edition(State("NJ"));

        UsTaxLine assigned = Tax(Engine().Calculate(Input(Employee(), rates, 1000m, setup: setup)), "sui:NJ");
        UsTaxLine fallback = Tax(Engine().Calculate(Input(Employee(), rates, 1000m)), "sui:NJ");

        Assert.Equal(41.00m, assigned.Employer);
        Assert.Equal(30.00m, fallback.Employer);
    }

    [Fact]
    public void Unemployment_EmployeeShareStopsAtItsBase()
    {
        // Both shares on the 200 left under 10,000: employer 200 x 3% = 6.00, employee 200 x 0.425% = 0.85.
        UsStateRates nj = State("NJ");
        nj.Unemployment.EmployeeRate = 0.00425m;
        nj.Unemployment.EmployeeWageBase = 10000m;
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("sui:NJ", 9800m, 294m));

        UsTaxLine sui = Tax(Engine().Calculate(Input(employee, Edition(nj), 1000m, yearToDate: ytd)), "sui:NJ");

        Assert.Equal(6.00m, sui.Employer);
        Assert.Equal(0.85m, sui.Employee);
    }

    [Fact]
    public void Unemployment_EmployeeShareWithNoBaseCarriesOnPastTheEmployerBase()
    {
        // The employer's base is used up, so the employer owes nothing; the employee share has no base: 1,000 x 0.07% = 0.70.
        UsStateRates pa = State("PA");
        pa.Unemployment.EmployeeRate = 0.0007m;
        Employee employee = Employee("PA");
        UsYearToDate ytd = Earlier(employee, ("sui:PA", 10000m, 300m));

        UsTaxLine sui = Tax(new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.0307m)))
            .Calculate(Input(employee, Edition(pa), 1000m, yearToDate: ytd)), "sui:PA");

        Assert.Equal(0m, sui.TaxableWages);
        Assert.Equal(0m, sui.Employer);
        Assert.Equal(0.70m, sui.Employee);
    }

    #endregion

    #region Programs

    private static UsStateRates WithProgram(UsProgramRates program)
    {
        UsStateRates nj = State("NJ");
        nj.Programs.Add(program);
        return nj;
    }

    private static UsProgramRates Fli(int? exemptUnder = null) => new()
    {
        Code = "FLI",
        Name = "Family leave insurance",
        Agency = new UsAgencyRef("nj-labor", "New Jersey Department of Labor"),
        EmployeeRate = 0.001m,
        EmployerRate = 0.005m,
        EmployerExemptUnder = exemptUnder,
    };

    [Fact]
    public void AProgramWaivesTheEmployerShareBelowItsEmployeeCount()
    {
        // Employee 1,000 x 0.1% = 1.00 either way; employer 1,000 x 0.5% = 5.00 only once the company has 10 employees.
        UsPayrollRateTable rates = Edition(WithProgram(Fli(exemptUnder: 10)));

        UsTaxLine nine = Tax(Engine().Calculate(Input(Employee(), rates, 1000m, employeeCount: 9)), "program:NJ:FLI");
        UsTaxLine ten = Tax(Engine().Calculate(Input(Employee(), rates, 1000m, employeeCount: 10)), "program:NJ:FLI");

        Assert.Equal(0m, nine.Employer);
        Assert.Equal(1.00m, nine.Employee);
        Assert.Equal(5.00m, ten.Employer);
        Assert.Equal("nj-labor", ten.AgencyId);
        Assert.Equal("Family leave insurance", ten.Name);
    }

    [Fact]
    public void AProgramStopsAtItsWageBase()
    {
        // 5,000 - 4,800 = 200 taxable: employee 0.20, employer 1.00.
        UsProgramRates fli = Fli();
        fli.WageBase = 5000m;
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("program:NJ:FLI", 4800m, 4.80m));

        UsTaxLine line = Tax(Engine().Calculate(Input(employee, Edition(WithProgram(fli)), 1000m, yearToDate: ytd)), "program:NJ:FLI");

        Assert.Equal(200m, line.TaxableWages);
        Assert.Equal(0.20m, line.Employee);
        Assert.Equal(1.00m, line.Employer);
    }

    [Fact]
    public void AProgramsWeeklyCapCoversEachWeekOfThePeriod()
    {
        // 300 a week over a two-week period caps the 1,000 at 600: employee 0.60.
        UsProgramRates fli = Fli();
        fli.WeeklyWageCap = 300m;

        UsTaxLine line = Tax(Engine().Calculate(Input(Employee(), Edition(WithProgram(fli)), 1000m)), "program:NJ:FLI");

        Assert.Equal(600m, line.TaxableWages);
        Assert.Equal(0.60m, line.Employee);
    }

    [Fact]
    public void AProgramStopsAtTheEmployeesYearlyMaximum()
    {
        // 1.00 this pay, but only 10.00 - 9.50 = 0.50 is left of the year's maximum.
        UsProgramRates fli = Fli();
        fli.EmployeeMaxPerYear = 10m;
        Employee employee = Employee();
        UsYearToDate ytd = Earlier(employee, ("program:NJ:FLI", 9500m, 9.50m));

        UsTaxLine line = Tax(Engine().Calculate(Input(employee, Edition(WithProgram(fli)), 1000m, yearToDate: ytd)), "program:NJ:FLI");

        Assert.Equal(0.50m, line.Employee);
    }

    [Fact]
    public void AnOwnerTypedProgramReadsTheSetupRowsAmount()
    {
        var dbl = new UsProgramRates { Code = "DBL", Name = "Disability benefits", Agency = new UsAgencyRef("carrier", "Insurer"), OwnerTyped = true };
        var setup = new UsPayrollSetup
        {
            States = [new UsStateAccount { State = "NJ", ProgramAmounts = new Dictionary<string, decimal> { ["DBL"] = 1.20m } }],
        };

        UsTaxLine line = Tax(Engine().Calculate(Input(Employee(), Edition(WithProgram(dbl)), 1000m, setup: setup)), "program:NJ:DBL");

        Assert.Equal(1.20m, line.Employee);
        Assert.Equal(0m, line.Employer);
    }

    [Fact]
    public void AProgramRatedByCompanyUsesTheSetupRowsRateOrElseTheEditionsRate()
    {
        // 1,000 x 0.75% = 7.50 with the company's own rate; 1,000 x 0.5% = 5.00 with no rate on file or when the program isn't rated by company.
        UsProgramRates rated = Fli();
        rated.EmployerRateByCompany = true;
        var withRate = new UsPayrollSetup
        {
            States = [new UsStateAccount { State = "NJ", ProgramEmployerRates = new Dictionary<string, decimal> { ["FLI"] = 0.0075m } }],
        };
        var withoutRate = new UsPayrollSetup { States = [new UsStateAccount { State = "NJ" }] };

        UsTaxLine assigned = Tax(Engine().Calculate(Input(Employee(), Edition(WithProgram(rated)), 1000m, setup: withRate)), "program:NJ:FLI");
        UsTaxLine fallback = Tax(Engine().Calculate(Input(Employee(), Edition(WithProgram(rated)), 1000m, setup: withoutRate)), "program:NJ:FLI");
        UsTaxLine notByCompany = Tax(Engine().Calculate(Input(Employee(), Edition(WithProgram(Fli())), 1000m, setup: withRate)), "program:NJ:FLI");

        Assert.Equal(7.50m, assigned.Employer);
        Assert.Equal(1.00m, assigned.Employee);
        Assert.Equal(5.00m, fallback.Employer);
        Assert.Equal(5.00m, notByCompany.Employer);
    }

    [Fact]
    public void AProgramTheEmployeeIsExemptFromIsSkipped()
    {
        Employee employee = Employee(us: new UsEmployee { ProgramExemptions = ["fli"] });

        UsPayResult result = Engine().Calculate(Input(employee, Edition(WithProgram(Fli())), 1000m));

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }

    #endregion

    #region State income tax

    [Fact]
    public void TheStateFormsAdditionalWithholdingIsAddedAndExemptWithholdsNothing()
    {
        // 1,000 x 2% = 20.00 plus 15.00 additional. An exempt form keeps the wages but withholds nothing.
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj));
        UsPayrollRateTable rates = Edition(State("NJ"));

        UsTaxLine extra = Tax(engine.Calculate(Input(Employee(us: new UsEmployee { StateForm = new UsStateForm { AdditionalWithholding = 15m } }),
            rates, 1000m)), "state:NJ");
        UsTaxLine exempt = Tax(engine.Calculate(Input(Employee(us: new UsEmployee { StateForm = new UsStateForm { Exempt = true, AdditionalWithholding = 15m } }),
            rates, 1000m)), "state:NJ");

        Assert.Equal(35.00m, extra.Employee);
        Assert.Equal(0m, exempt.Employee);
        Assert.Equal(1000m, exempt.TaxableWages);
    }

    [Fact]
    public void ReciprocityRoutesWithholdingToTheHomeState()
    {
        // Pennsylvania lists New Jersey: with the certificate filed, Pennsylvania withholds 1,000 x 3% = 30.00 and New Jersey nothing.
        UsStateRates pa = State("PA");
        pa.Reciprocity = ["NJ"];
        var njFake = new FakeStateWithholding("NJ", 0.02m);
        var paFake = new FakeStateWithholding("PA", 0.03m);
        var homeForm = new UsStateForm { Fields = { [UsStateForm.FilingStatusKey] = "single" } };
        Employee employee = Employee("NJ", "PA", new UsEmployee { HomeStateCertificateFiled = true, HomeStateForm = homeForm });

        UsPayResult result = new UsPayrollEngine(new FakeStates(njFake, paFake)).Calculate(Input(employee, Edition(State("NJ"), pa), 1000m));

        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:NJ");
        Assert.Equal(30.00m, Tax(result, "state:PA").Employee);
        Assert.Equal("sui:NJ", Tax(result, "sui:NJ").AgencyId);
        Assert.Same(homeForm, paFake.Last!.Form);
        Assert.True(paFake.Last.IsResident);
        Assert.Equal("PA", paFake.Last.HomeState);
        Assert.Null(njFake.Last);
    }

    [Fact]
    public void WithoutTheCertificateTheWorkStateWithholdsAndTheHomeStateIsNotNeeded()
    {
        // Pennsylvania isn't in the edition and no certificate names it, so the run goes ahead without it.
        var njFake = new FakeStateWithholding("NJ", 0.02m);
        Employee employee = Employee("NJ", "PA");

        UsPayResult result = new UsPayrollEngine(new FakeStates(njFake)).Calculate(Input(employee, Edition(State("NJ")), 1000m));

        Assert.Equal(20.00m, Tax(result, "state:NJ").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:PA");
        Assert.False(njFake.Last!.IsResident);
    }

    [Fact]
    public void TheWorkStatesClassIsToldWhichStateTheEmployeeLivesIn()
    {
        var nj = new FakeStateWithholding("NJ", 0.02m);
        var engine = new UsPayrollEngine(new FakeStates(nj));
        UsPayrollRateTable rates = Edition(State("NJ"));

        engine.Calculate(Input(Employee("NJ", "PA"), rates, 1000m));
        (string, bool) commuter = (nj.Last!.HomeState, nj.Last.IsResident);
        engine.Calculate(Input(Employee("NJ"), rates, 1000m));
        (string, bool) resident = (nj.Last.HomeState, nj.Last.IsResident);
        engine.Calculate(Input(Employee("NJ", ""), rates, 1000m));
        (string, bool) noAddress = (nj.Last.HomeState, nj.Last.IsResident);

        Assert.Equal(("PA", false), commuter);
        Assert.Equal(("NJ", true), resident);
        Assert.Equal(("NJ", true), noAddress);
    }

    [Fact]
    public void AResidentCreditWithholdsOnlyTheExcessForTheHomeStateWithOrWithoutASetupRow()
    {
        // Delaware withholds 1,000 x 2% = 20.00; Maryland's 1,000 x 5% = 50.00 less 20.00 leaves 30.00.
        UsStateRates md = State("MD");
        md.ResidentCredit = true;
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("DE", 0.02m), new FakeStateWithholding("MD", 0.05m)), new FakeLocals());
        UsPayrollRateTable rates = Edition(State("DE"), md);
        var registered = new UsPayrollSetup { States = [new UsStateAccount { State = "DE" }, new UsStateAccount { State = "MD" }] };

        UsPayResult withRow = engine.Calculate(Input(Employee("DE", "MD"), rates, 1000m, setup: registered));
        UsPayResult withoutRow = engine.Calculate(Input(Employee("DE", "MD"), rates, 1000m));

        Assert.Equal(20.00m, Tax(withRow, "state:DE").Employee);
        Assert.Equal(30.00m, Tax(withRow, "state:MD").Employee);
        Assert.Equal(20.00m, Tax(withoutRow, "state:DE").Employee);
        Assert.Equal(30.00m, Tax(withoutRow, "state:MD").Employee);
        Assert.Equal("MD", withoutRow.HomeWithholdingState);
    }

    [Fact]
    public void AMarylandResidentWorkingInDelawareKeepsTheMarylandLineAtZero()
    {
        // Delaware's 1,000 x 5% = 50.00 is more than Maryland's 1,000 x 2% = 20.00; the line keeps Maryland's W-2 row and wages.
        UsStateRates md = State("MD");
        md.ResidentCredit = true;
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("DE", 0.05m), new FakeStateWithholding("MD", 0.02m)), new FakeLocals());
        Employee withExtra = Employee("DE", "MD", new UsEmployee { HomeStateForm = new UsStateForm { AdditionalWithholding = 5m } });

        UsPayResult result = engine.Calculate(Input(Employee("DE", "MD"), Edition(State("DE"), md), 1000m));
        UsPayResult extra = engine.Calculate(Input(withExtra, Edition(State("DE"), md), 1000m));

        UsTaxLine maryland = Tax(result, "state:MD");
        Assert.Equal(0m, maryland.Employee);
        Assert.Equal(1000m, maryland.TaxableWages);
        Assert.Equal("MD", result.HomeWithholdingState);
        Assert.Equal(5.00m, Tax(extra, "state:MD").Employee);
        Assert.Equal("MD", extra.HomeWithholdingState);
    }

    [Fact]
    public void ThePayNamesNoHomeStateWhenOnlyTheWorkStateWithholds()
    {
        UsPayResult result = Engine().Calculate(Input(Employee("NJ", "TX"), Edition(State("NJ"), State("TX", hasIncomeTax: false)), 1000m));

        Assert.Null(result.HomeWithholdingState);
    }

    [Theory]
    [InlineData("PA", "NJ", true, UsHomeWithholding.Reciprocity)]
    [InlineData("PA", "NJ", false, UsHomeWithholding.ResidentCredit)]
    [InlineData("MD", "DE", false, UsHomeWithholding.ResidentCredit)]
    [InlineData("NM", "TX", false, UsHomeWithholding.ResidentCredit)]
    [InlineData("VA", "TN", false, UsHomeWithholding.ResidentCredit)]
    [InlineData("WI", "IA", false, UsHomeWithholding.ResidentCredit)]
    [InlineData("NY", "NJ", false, UsHomeWithholding.None)]
    [InlineData("TX", "NJ", true, UsHomeWithholding.None)]
    [InlineData("NJ", "NJ", true, UsHomeWithholding.None)]
    [InlineData("", "NJ", true, UsHomeWithholding.None)]
    public void TheHomeStateWithholdsByReciprocityWithTheCertificateOrElseByItsResidentCredit(string home, string work, bool certificate,
        UsHomeWithholding expected)
    {
        // PA lists NJ for reciprocity; PA, MD, NM (FYI-104), VA and WI (W-166) give a resident credit; NY gives none and Texas has no income tax.
        Assert.Equal(expected, UsPayrollEngine.HomeWithholding(UsTestEditions.Load("2026-07"), home, work, PayDate, certificate));
    }

    [Fact]
    public void TheCertificateIsTheHomeStatesFormOrTheWorkStatesOwnReciprocityBox()
    {
        var engine = new UsPayrollEngine();
        var ohioBox = new UsEmployee { StateForm = new UsStateForm { Fields = { ["reciprocityResident"] = "true" } } };

        Assert.True(engine.ClaimsReciprocity(new UsEmployee { HomeStateCertificateFiled = true }, "NJ"));
        Assert.True(engine.ClaimsReciprocity(ohioBox, "OH"));
        Assert.False(engine.ClaimsReciprocity(new UsEmployee(), "OH"));
    }

    [Theory]
    [InlineData(10, 100)]
    [InlineData(30, 0)]
    public void TheSimpleIraLimitFollowsTheCompanysEmployeeCount(int employees, double expected)
    {
        // 18,100 for 25 or fewer employees leaves 100 after 18,000; the usual 17,000 is already used up.
        Employee employee = Employee("TX", us: new UsEmployee { Deductions = [new UsDeduction { Kind = UsDeductionKind.SimpleIra, Amount = 500m }] });
        var ytd = new UsYearToDate { Deductions = new Dictionary<UsDeductionKind, decimal> { [UsDeductionKind.SimpleIra] = 18000m } };

        UsPayResult result = new UsPayrollEngine(new FakeStates()).Calculate(
            Input(employee, Edition(State("TX", hasIncomeTax: false)), 2000m, yearToDate: ytd, employeeCount: employees));

        Assert.Equal((decimal)expected, Assert.Single(result.Deductions).Amount);
    }

    [Fact]
    public void AResidentCreditFromAStateWithoutIncomeTaxWithholdsTheWholeHomeTax()
    {
        // Nevada takes no income tax, so California's 1,000 x 4% = 40.00 is withheld in full.
        UsStateRates ca = State("CA");
        ca.ResidentCredit = true;
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "CA" }] };

        UsPayResult result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("CA", 0.04m)))
            .Calculate(Input(Employee("NV", "CA"), Edition(State("NV", hasIncomeTax: false), ca), 1000m, setup: setup));

        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:NV");
        Assert.Equal(40.00m, Tax(result, "state:CA").Employee);
        Assert.Equal("sui:NV", Tax(result, "sui:NV").Code);
    }

    [Theory]
    [InlineData("NM", "TX")]
    [InlineData("VA", "TN")]
    public void A2027ResidentWorkingInAStateWithoutIncomeTaxHasTheHomeStatesFullTaxWithheld(string home, string work)
    {
        // Texas and Tennessee take no income tax, so the resident credit leaves the home state's own figure untouched.
        var payDate = new DateTime(2027, 1, 15);
        UsPayrollRateTable rates = UsTestEditions.Load("2027-01");
        UsPayResult result = new UsPayrollEngine().Calculate(Input(Employee(work, home), rates, 2000m) with { PayDate = payDate });

        decimal federal = Tax(result, "federal").Employee;
        IUsStateWithholding withholding = home == "NM" ? new NmWithholding() : new VaWithholding();
        decimal expected = withholding.Withhold(new UsStateWithholdingInput(rates.StateFor(home, payDate)!, 2000m, 0m, 26, payDate,
            new UsStateForm(), new UsW4(), federal, federal, 0m, 0m, true, home));

        Assert.True(expected > 0m);
        Assert.Equal(expected, Tax(result, UsTaxCodes.State(home)).Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code == UsTaxCodes.State(work));
    }

    [Fact]
    public void AStateWithoutIncomeTaxNeedsNoWithholdingClass()
    {
        UsPayResult result = new UsPayrollEngine(new FakeStates()).Calculate(Input(Employee("TX"), Edition(State("TX", hasIncomeTax: false)), 1000m));

        Assert.Equal(["federal", "social-security", "medicare", "futa", "sui:TX"], result.Taxes.Select(t => t.Code).ToArray());
    }

    #endregion

    #region Unsupported jurisdictions

    [Fact]
    public void AFakeStateMarkedUnimplementedRefusesTheRunNamingTheState()
    {
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("NJ", 0.02m, implemented: false)));

        var error = Assert.Throws<UsPayrollNotSupportedException>(() => engine.Calculate(Input(Employee(), Edition(State("NJ")), 1000m)));

        Assert.Contains("New Jersey", error.Message);
    }

    [Fact]
    public void APayDateOutsideTheEditionRefusesTheRun()
    {
        // The 2026-07 edition starts on 1 July 2026.
        UsPayInput input = Input(Employee(), Edition(State("NJ")), 1000m) with { PayDate = new DateTime(2026, 6, 30) };

        var error = Assert.Throws<UsPayrollNotSupportedException>(() => Engine().Calculate(input));

        Assert.Equal("The US payroll tables don't cover a pay date of 30 June 2026.", error.Message);
    }

    [Fact]
    public void AWorkStateMissingFromTheEditionRefusesTheRunNamingTheState()
    {
        var error = Assert.Throws<UsPayrollNotSupportedException>(() => Engine().Calculate(Input(Employee(), Edition(), 1000m)));

        Assert.Contains("New Jersey", error.Message);
    }

    [Fact]
    public void ANeededHomeStateMissingFromTheEditionRefusesTheRun()
    {
        Employee employee = Employee("NJ", "PA", new UsEmployee { HomeStateCertificateFiled = true });
        UsStateRates nj = State("NJ");
        nj.Reciprocity = ["PA"];

        var error = Assert.Throws<UsPayrollNotSupportedException>(() => Engine().Calculate(Input(employee, Edition(nj), 1000m)));

        Assert.Contains("Pennsylvania", error.Message);
    }

    #endregion

    #region Local taxes

    private static UsPayrollRateTable WithAreas(params UsLocalAreaRates[] areas)
    {
        UsPayrollRateTable rates = Edition(State("PA"));
        rates.LocalAreas.AddRange(areas);
        return rates;
    }

    private static UsLocalAreaRates Area(string id, bool retired = false) =>
        new() { Id = id, State = "PA", Name = id, CollectorId = "COL-" + id, Retired = retired };

    [Fact]
    public void LocalTaxesComeFromTheAreasStateClassWithItsWagesAndStateTax()
    {
        // A 10% 401(k) lowers state and local wages to 900: state 900 x 3% = 27.00, each area 900 x 1% = 9.00.
        var local = new FakeLocalTax("PA", 0.01m);
        Employee employee = Employee("PA", us: new UsEmployee
        {
            HomeLocalAreaIds = ["PA-HOME"],
            WorkLocalAreaIds = ["PA-WORK"],
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 10m, IsPercentOfGross = true }],
        });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.03m)), new FakeLocals(local));

        UsPayResult result = engine.Calculate(Input(employee, WithAreas(Area("PA-HOME"), Area("PA-WORK")), 1000m));

        Assert.Equal(9.00m, Tax(result, "local:PA-HOME").Employee);
        Assert.Equal("local:COL-PA-WORK", Tax(result, "local:PA-WORK").AgencyId);
        Assert.Equal("PA-HOME", Assert.Single(local.Last!.HomeAreas).Id);
        Assert.Equal("PA-WORK", Assert.Single(local.Last.WorkAreas).Id);
        Assert.Equal(900m, local.Last.Wages);
        Assert.Equal(27.00m, local.Last.StateWithholding);
        Assert.Equal(900m, local.Last.StateWages);

        // Federal on 900 is 28.08, Social Security 62.00, Medicare 14.50: net 1,000 - 100 - 28.08 - 62.00 - 14.50 - 27.00 - 9.00 - 9.00 = 750.42.
        Assert.Equal(750.42m, result.NetPay);
    }

    [Fact]
    public void AnAreaMissingFromTheEditionRefusesTheRun()
    {
        Employee employee = Employee("PA", us: new UsEmployee { WorkLocalAreaIds = ["PA-GONE"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.03m)), new FakeLocals(new FakeLocalTax("PA", 0.01m)));

        var error = Assert.Throws<UsPayrollNotSupportedException>(() => engine.Calculate(Input(employee, WithAreas(), 1000m)));

        Assert.Equal("The local tax area PA-GONE changed. Pick it again.", error.Message);
    }

    [Fact]
    public void ARetiredAreaRefusesTheRunNamingTheArea()
    {
        Employee employee = Employee("PA", us: new UsEmployee { HomeLocalAreaIds = ["PA-OLD"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.03m)), new FakeLocals(new FakeLocalTax("PA", 0.01m)));
        UsLocalAreaRates retired = Area("PA-OLD", retired: true);
        retired.Name = "Old Town";

        var error = Assert.Throws<UsPayrollNotSupportedException>(() => engine.Calculate(Input(employee, WithAreas(retired), 1000m)));

        Assert.Equal("The local tax area Old Town changed. Pick it again.", error.Message);
    }

    [Fact]
    public void AnAreaWhoseStateLocalClassIsNotImplementedRefusesTheRunNamingTheState()
    {
        Employee employee = Employee("PA", us: new UsEmployee { WorkLocalAreaIds = ["PA-WORK"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.03m)),
            new FakeLocals(new FakeLocalTax("PA", 0.01m, implemented: false)));

        var error = Assert.Throws<UsPayrollNotSupportedException>(() => engine.Calculate(Input(employee, WithAreas(Area("PA-WORK")), 1000m)));

        Assert.Contains("Pennsylvania", error.Message);
    }

    [Fact]
    public void TheLocalClassGetsTheStatesLocalCertificateAndTheSetup()
    {
        var local = new FakeLocalTax("PA", 0.01m);
        var form = new UsStateForm { Fields = { ["resident-psd"] = "510101" } };
        var other = new UsStateForm();
        Employee employee = Employee("PA", us: new UsEmployee
        {
            WorkLocalAreaIds = ["PA-WORK"],
            LocalForms = new Dictionary<string, UsStateForm> { ["OH"] = other, ["PA"] = form },
        });
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "PA" }] };
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.03m)), new FakeLocals(local));

        engine.Calculate(Input(employee, WithAreas(Area("PA-WORK")), 1000m, setup: setup));

        Assert.Same(form, local.Last!.Form);
        Assert.Same(setup, local.Last.Setup);
    }

    [Fact]
    public void TheWorkStatesLocalClassRunsWithNoAreaChosen()
    {
        // A statewide tax such as Oregon's transit tax: 1,000 x 0.1% = 1.00, with Oregon's 1,000 x 5% = 50.00 passed along.
        var oregon = new FakeLocalTax("OR", 0.001m, statewide: "OR-TRANSIT");
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("OR", 0.05m)), new FakeLocals(oregon));

        UsPayResult result = engine.Calculate(Input(Employee("OR"), Edition(State("OR")), 1000m));

        Assert.Equal(1.00m, Tax(result, "local:OR-TRANSIT").Employee);
        Assert.Equal(1, oregon.Calls);
        Assert.Empty(oregon.Last!.HomeAreas);
        Assert.Empty(oregon.Last.WorkAreas);
        Assert.Null(oregon.Last.Form);
        Assert.Equal(50.00m, oregon.Last.StateWithholding);
    }

    [Fact]
    public void TheHomeStatesLocalClassRunsWithNoAreaChosen()
    {
        // Lives in Oregon and works in Washington, which takes no income tax: the statewide line is still 1.00.
        var oregon = new FakeLocalTax("OR", 0.001m, statewide: "OR-TRANSIT");
        var engine = new UsPayrollEngine(new FakeStates(), new FakeLocals(oregon));

        UsPayResult result = engine.Calculate(Input(Employee("WA", "OR"), Edition(State("WA", hasIncomeTax: false)), 1000m));

        Assert.Equal(1.00m, Tax(result, "local:OR-TRANSIT").Employee);
        Assert.Equal(0m, oregon.Last!.StateWithholding);
    }

    [Fact]
    public void AnUnbuiltLocalClassIsSkippedWhenNoAreaOfItsStateIsChosen()
    {
        // The real registry's Pennsylvania local class is still a stub, and the fake below is marked unbuilt.
        var unbuilt = new FakeLocalTax("PA", 0.01m, implemented: false, statewide: "PA-STATEWIDE");
        var states = new FakeStates(new FakeStateWithholding("PA", 0.03m));

        UsPayResult real = new UsPayrollEngine(states).Calculate(Input(Employee("PA"), Edition(State("PA")), 1000m));
        UsPayResult faked = new UsPayrollEngine(states, new FakeLocals(unbuilt)).Calculate(Input(Employee("PA"), Edition(State("PA")), 1000m));

        Assert.DoesNotContain(real.Taxes, t => t.Code.StartsWith("local:", StringComparison.Ordinal));
        Assert.DoesNotContain(faked.Taxes, t => t.Code.StartsWith("local:", StringComparison.Ordinal));
        Assert.Equal(0, unbuilt.Calls);
    }

    #endregion
}
