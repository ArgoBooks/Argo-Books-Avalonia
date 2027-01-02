using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>What each US agency and plan is owed, on the repo's federal figures and holidays (the test editions cover July 2026 to 2027).</summary>
public class UsRemittancesTests
{
    private static readonly UsPayrollRateService Rates = UsTestPayroll.Rates();

    private static DateTime D(int year, int month, int day) => new(year, month, day);

    private static UsTaxLine Tax(string code, string agencyId, string agencyName, decimal employee, decimal employer, decimal wages = 0m) => new()
    {
        Code = code, Name = code, AgencyId = agencyId, AgencyName = agencyName, Employee = employee, Employer = employer, TaxableWages = wages,
    };

    private static UsTaxLine Irs(string code, decimal employee, decimal employer = 0m) => Tax(code, "irs", "IRS", employee, employer);

    private static UsTaxLine Futa(decimal employer, decimal wages = 0m) => Tax("futa", "irs", "IRS", 0m, employer, wages);

    private static PayRun Run(string id, DateTime payDate, params UsTaxLine[] taxes) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = PayRunStatus.Approved,
        RateEditionId = "US-2026-07",
        Lines = [new PayRunLine { EmployeeId = "E1", Province = "PA", Us = new UsPayLine { Taxes = [.. taxes] } }],
    };

    /// <summary>Voids a run the way the app does: the original is marked void and a reversal with every figure negated is added.</summary>
    private static PayRun Void(CompanyData data, PayRun run, string reversalId)
    {
        run.Status = PayRunStatus.Void;
        var reversal = Run(reversalId, run.PayDate, run.Lines[0].Us!.Taxes
            .Select(t => Tax(t.Code, t.AgencyId, t.AgencyName, -t.Employee, -t.Employer, -t.TaxableWages)).ToArray());
        reversal.VoidsPayRunId = run.Id;
        data.PayRuns.Add(reversal);
        return reversal;
    }

    private static CompanyData TwoRuns()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", D(2027, 3, 5),
            Irs("federal", 100m), Irs("medicare", 10m, 10m), Tax("state:PA", "state:PA", "Pennsylvania", 30m, 0m)));
        data.PayRuns.Add(Run("PR-2", D(2027, 3, 19),
            Irs("federal", 120m), Tax("state:PA", "state:PA", "Pennsylvania", 40m, 0m)));
        return data;
    }

    #region Owed and recorded

    [Fact]
    public void OwedGroupsByAgency()
    {
        var owed = UsRemittances.Owed(TwoRuns(), D(2027, 4, 1), Rates);

        Assert.Equal(2, owed.Count);
        var irs = Assert.Single(owed, o => o.AgencyId == "irs");
        Assert.Equal(240m, irs.Amount);
        Assert.Equal(2, irs.Runs.Count);
        Assert.Equal(70m, Assert.Single(owed, o => o.AgencyId == "state:PA").Amount);
    }

    [Fact(DisplayName = "A monthly depositor's March and April taxes are separate deposits, each due on its own date")]
    public void EachDepositPeriodIsItsOwnRow()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", D(2027, 3, 19), Irs("federal", 3_000m)));
        data.PayRuns.Add(Run("PR-2", D(2027, 4, 2), Irs("federal", 3_000m)));

        var irs = UsRemittances.Owed(data, D(2027, 4, 10), Rates).Where(o => o.AgencyId == "irs").ToList();

        Assert.Equal(2, irs.Count);
        Assert.Equal((D(2027, 4, 15), 3_000m, "PR-1"), (irs[0].DueDate, irs[0].Amount, Assert.Single(irs[0].Runs).Id));
        Assert.Equal((D(2027, 5, 17), 3_000m, "PR-2"), (irs[1].DueDate, irs[1].Amount, Assert.Single(irs[1].Runs).Id));

        // Paying March's deposit leaves April's owing.
        UsRemittances.Record(data, irs[0], D(2027, 4, 14));
        var left = Assert.Single(UsRemittances.Owed(data, D(2027, 4, 14), Rates));
        Assert.Equal(("PR-2", 3_000m), (Assert.Single(left.Runs).Id, left.Amount));
    }

    [Fact(DisplayName = "A semiweekly period that spans two quarters is two deposits on the same date, as Publication 15 asks")]
    public void ASemiweeklyPeriodAcrossQuartersIsTwoDeposits()
    {
        var data = new CompanyData();
        data.Settings.Company.UsPayroll = new UsPayrollSetup { IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly };

        // Wednesday September 30 and Thursday October 1, 2026 are in one semiweekly period, due Wednesday October 7.
        data.PayRuns.Add(Run("PR-1", D(2026, 9, 30), Irs("federal", 3_000m)));
        data.PayRuns.Add(Run("PR-2", D(2026, 10, 1), Irs("federal", 2_000m)));

        var irs = UsRemittances.Owed(data, D(2026, 10, 2), Rates).Where(o => o.AgencyId == "irs").ToList();

        Assert.Equal([("PR-1", 3_000m), ("PR-2", 2_000m)], irs.Select(o => (Assert.Single(o.Runs).Id, o.Amount)));
        Assert.All(irs, o => Assert.Equal(D(2026, 10, 7), o.DueDate));
    }

    [Fact(DisplayName = "A state's monthly deposits stay apart across months too")]
    public void StateDepositsByMonth()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", D(2026, 8, 14), Tax("state:PA", "state:PA", "Pennsylvania", 30m, 0m)));
        data.PayRuns.Add(Run("PR-2", D(2026, 9, 11), Tax("state:PA", "state:PA", "Pennsylvania", 40m, 0m)));

        var state = UsRemittances.Owed(data, D(2026, 9, 30), Rates).Where(o => o.AgencyId == "state:PA").ToList();

        Assert.Equal([30m, 40m], state.Select(o => o.Amount));
        Assert.True(state[0].DueDate < state[1].DueDate);
    }

    [Fact]
    public void RecordClearsAgency()
    {
        var data = TwoRuns();
        var asOf = D(2027, 4, 1);
        var irs = UsRemittances.Owed(data, asOf, Rates).Single(o => o.AgencyId == "irs");

        var expense = UsRemittances.Record(data, irs, asOf);

        Assert.Equal("Payroll remittance - IRS", expense.Description);
        Assert.Equal(240m, expense.Total);
        Assert.DoesNotContain(UsRemittances.Owed(data, asOf, Rates), o => o.AgencyId == "irs");
        Assert.Contains(UsRemittances.Owed(data, asOf, Rates), o => o.AgencyId == "state:PA");
        Assert.All(data.PayRuns, r => Assert.Equal(expense.Id, r.UsRemittanceExpenseIds!["irs"]));
    }

    [Fact]
    public void ADeletedRemittanceExpenseNoLongerCountsAsPaid()
    {
        var data = TwoRuns();
        var asOf = D(2027, 4, 1);
        var expense = UsRemittances.Record(data, UsRemittances.Owed(data, asOf, Rates).Single(o => o.AgencyId == "irs"), asOf);

        data.Expenses.RemoveRecord(expense);

        Assert.Equal(240m, UsRemittances.Owed(data, asOf, Rates).Single(o => o.AgencyId == "irs").Amount);
    }

    [Fact]
    public void AVoidBeforePayingCancelsAndFutureRunsAreLeftOut()
    {
        var data = new CompanyData();
        var voided = Run("PR-1", D(2027, 3, 5), Irs("federal", 100m));
        data.PayRuns.Add(voided);
        Void(data, voided, "PR-2");
        data.PayRuns.Add(Run("PR-3", D(2027, 9, 1), Irs("federal", 5m)));

        Assert.Empty(UsRemittances.Owed(data, D(2027, 4, 1), Rates));
    }

    [Fact(DisplayName = "A run voided after its taxes were paid nets its credit against the agency's next amount, due when that run is due")]
    public void AVoidAfterPayingNetsItsCredit()
    {
        var data = new CompanyData();
        var paid = Run("PR-1", D(2026, 8, 14), Irs("federal", 200m), Irs("social-security", 20m, 20m));
        data.PayRuns.Add(paid);
        UsRemittances.Record(data, UsRemittances.Owed(data, D(2026, 8, 31), Rates).Single(o => o.AgencyId == "irs"), D(2026, 8, 20));
        var reversal = Void(data, paid, "PR-2");
        var next = Run("PR-3", D(2026, 9, 11), Irs("federal", 300m));
        data.PayRuns.Add(next);

        var irs = UsRemittances.Owed(data, D(2026, 9, 30), Rates).Single(o => o.AgencyId == "irs");

        // 300 owed for September 11 less the 240 paid for the voided August run; due on the 15th of October, a Thursday.
        Assert.Equal(60m, irs.Amount);
        Assert.Equal(D(2026, 10, 15), irs.DueDate);
        Assert.Equal(new[] { "PR-2", "PR-3" }, irs.Runs.Select(r => r.Id).Order());

        var netted = UsRemittances.Record(data, irs, D(2026, 10, 1));
        Assert.Equal(60m, netted.Total);
        Assert.Equal(netted.Id, reversal.UsRemittanceExpenseIds!["irs"]);
        Assert.Empty(UsRemittances.Owed(data, D(2026, 10, 31), Rates));
    }

    [Fact(DisplayName = "A credit left by a void with nothing yet owed waits for the next amount")]
    public void ACreditAloneIsNotListed()
    {
        var data = new CompanyData();
        var paid = Run("PR-1", D(2026, 8, 14), Irs("federal", 200m));
        data.PayRuns.Add(paid);
        UsRemittances.Record(data, UsRemittances.Owed(data, D(2026, 8, 31), Rates).Single(), D(2026, 8, 20));
        Void(data, paid, "PR-2");

        Assert.Empty(UsRemittances.Owed(data, D(2026, 9, 30), Rates));
    }

    [Fact(DisplayName = "A credit larger than the next deposit carries into the one after, which keeps its own due date")]
    public void ACarriedCreditKeepsTheLaterDueDate()
    {
        var data = new CompanyData();
        var paid = Run("PR-1", D(2026, 8, 14), Irs("federal", 4000m));
        data.PayRuns.Add(paid);
        UsRemittances.Record(data, UsRemittances.Owed(data, D(2026, 8, 31), Rates).Single(), D(2026, 8, 20));
        Void(data, paid, "PR-2");
        data.PayRuns.Add(Run("PR-3", D(2026, 9, 11), Irs("federal", 3000m)));
        data.PayRuns.Add(Run("PR-4", D(2026, 10, 9), Irs("federal", 2600m)));

        var irs = UsRemittances.Owed(data, D(2026, 10, 31), Rates).Single();

        // The 4,000 credit takes all of September's 3,000, due October 15, and 1,000 of October's 2,600, due November 15, a Sunday.
        Assert.Equal(1600m, irs.Amount);
        Assert.Equal(D(2026, 11, 16), irs.DueDate);
        Assert.Equal(new[] { "PR-2", "PR-3", "PR-4" }, irs.Runs.Select(r => r.Id).Order());
    }

    #endregion

    #region IRS and FUTA dates

    [Fact(DisplayName = "IRS: a run whose taxes reach $100,000 is due the next business day, and says so")]
    public void NextDayRule()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", D(2026, 12, 24), Irs("federal", 60_000m), Irs("social-security", 20_000m, 20_000m)));

        var irs = UsRemittances.Owed(data, D(2026, 12, 24), Rates).Single(o => o.AgencyId == "irs");

        // Thursday December 24: the next business day is Monday December 28, past Christmas and the weekend.
        Assert.Equal(100_000m, irs.Amount);
        Assert.Equal(D(2026, 12, 28), irs.DueDate);
        Assert.Equal(100_000m, irs.NextDayThreshold);
    }

    [Fact(DisplayName = "IRS: a semiweekly depositor's Friday December 25 pay date is due Wednesday December 30")]
    public void SemiweeklyChristmasPayDate()
    {
        var data = new CompanyData();
        data.Settings.Company.UsPayroll = new UsPayrollSetup { IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly };
        data.PayRuns.Add(Run("PR-1", D(2026, 12, 25), Irs("federal", 3_000m)));

        var irs = UsRemittances.Owed(data, D(2026, 12, 25), Rates).Single(o => o.AgencyId == "irs");

        Assert.Equal(D(2026, 12, 30), irs.DueDate);
        Assert.Null(irs.NextDayThreshold);
    }

    [Fact(DisplayName = "IRS: a finished quarter under $2,500 is due with the Form 941, April 30")]
    public void QuarterUnderTheDeMinimis()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", D(2026, 1, 30), Irs("federal", 800m)));
        data.PayRuns.Add(Run("PR-2", D(2026, 2, 27), Irs("federal", 800m)));
        data.PayRuns.Add(Run("PR-3", D(2026, 3, 27), Irs("federal", 800m)));

        var irs = UsRemittances.Owed(data, D(2026, 4, 1), Rates).Single(o => o.AgencyId == "irs");

        Assert.Equal(2_400m, irs.Amount);
        Assert.Equal(D(2026, 4, 30), irs.DueDate);
    }

    [Fact(DisplayName = "FUTA: $300 carries; with the next quarter's $300 it passes $500 and is due July 31")]
    public void FutaCarry()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", D(2026, 3, 13), Irs("federal", 100m), Futa(300m)));

        var first = UsRemittances.Owed(data, D(2026, 3, 31), Rates).Single(o => o.AgencyId == "irs-futa");
        Assert.Equal("IRS (FUTA)", first.AgencyName);
        Assert.Equal(300m, first.Amount);

        // Nothing passes $500 yet, so it waits for the Form 940 date, January 31, 2027, a Sunday.
        Assert.Equal(D(2027, 2, 1), first.DueDate);

        data.PayRuns.Add(Run("PR-2", D(2026, 5, 15), Irs("federal", 100m), Futa(300m)));
        var both = UsRemittances.Owed(data, D(2026, 6, 30), Rates).Single(o => o.AgencyId == "irs-futa");
        Assert.Equal(600m, both.Amount);
        Assert.Equal(D(2026, 7, 31), both.DueDate);
    }

    [Fact(DisplayName = "FUTA: California's 1.5% credit reduction on $7,000 of the year's FUTA wages is owed from the fourth quarter, due January 31")]
    public void FutaCreditReduction()
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee
        {
            Id = "E1", Name = "Casey Jones", Province = "CA", Us = new UsEmployee(),
            EarlierThisYear = new EarlierThisYear { Year = 2026, PaidThrough = D(2026, 6, 30), GrossPay = 3_000m },
        });
        var run = Run("PR-1", D(2026, 8, 14), Irs("federal", 100m), Futa(24m, 4_000m), Tax("sui:CA", "sui:CA", "California EDD", 0m, 120m, 4_000m));
        run.Lines[0].Province = "CA";
        data.PayRuns.Add(run);

        Assert.DoesNotContain(UsRemittances.Owed(data, D(2026, 9, 30), Rates), o => o.AgencyId == UsRemittances.FutaCreditReductionId);

        // $3,000 earlier this year plus $4,000 on the run is $7,000; 1.5% of it is $105.00, due Monday February 1, 2027.
        var reduction = UsRemittances.Owed(data, D(2026, 10, 1), Rates).Single(o => o.AgencyId == UsRemittances.FutaCreditReductionId);
        Assert.Equal("IRS (FUTA credit reduction)", reduction.AgencyName);
        Assert.Equal(105m, reduction.Amount);
        Assert.Equal(D(2027, 2, 1), reduction.DueDate);

        var expense = UsRemittances.Record(data, reduction, D(2026, 12, 1));

        Assert.DoesNotContain(UsRemittances.Owed(data, D(2026, 12, 1), Rates), o => o.AgencyId == UsRemittances.FutaCreditReductionId);

        // No run's employer share carries the reduction, so its payment counts in the books as an ordinary expense.
        Assert.DoesNotContain(expense.Id, PayrollBooks.ExpenseIds(data));
    }

    [Fact(DisplayName = "FUTA: the credit reduction is owed when all of the year's California FUTA wages were paid before the first run")]
    public void FutaCreditReductionFromEarlierWagesAlone()
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee
        {
            Id = "E1", Name = "Casey Jones", Province = "CA", Us = new UsEmployee(),
            EarlierThisYear = new EarlierThisYear { Year = 2026, PaidThrough = D(2026, 6, 30), GrossPay = 20_000m },
        });
        var run = Run("PR-1", D(2026, 8, 14), Irs("federal", 100m), Futa(0m), Tax("sui:CA", "sui:CA", "California EDD", 0m, 0m));
        run.Lines[0].Province = "CA";
        data.PayRuns.Add(run);

        // The $7,000 FUTA base was all paid earlier this year; 1.5% of it is $105.00, due Monday February 1, 2027.
        var reduction = UsRemittances.Owed(data, D(2026, 10, 1), Rates).Single(o => o.AgencyId == UsRemittances.FutaCreditReductionId);
        Assert.Equal(105m, reduction.Amount);
        Assert.Equal(D(2027, 2, 1), reduction.DueDate);
        Assert.Equal(["PR-1"], reduction.Runs.Select(r => r.Id));

        UsRemittances.Record(data, reduction, D(2026, 12, 1));

        Assert.DoesNotContain(UsRemittances.Owed(data, D(2026, 12, 1), Rates), o => o.AgencyId == UsRemittances.FutaCreditReductionId);
    }

    [Fact(DisplayName = "FUTA: the credit reduction is the state's total FUTA wages times the rate, rounded once, as Schedule A works it out")]
    public void FutaCreditReductionRoundsEachStatesTotalOnce()
    {
        // Three California employees at $6,999.17: $20,997.51 x 1.5% = $314.96, where rounding each employee's $104.99 would give $314.97.
        var data = new CompanyData();
        var run = Run("PR-1", D(2026, 8, 14));
        run.Lines = new[] { "E1", "E2", "E3" }
            .Select(id => new PayRunLine
            {
                EmployeeId = id,
                Province = "CA",
                Us = new UsPayLine { Taxes = [Futa(41.99m, 6_999.17m), Tax("sui:CA", "sui:CA", "California EDD", 0m, 209.98m, 6_999.17m)] },
            })
            .ToList();
        data.PayRuns.Add(run);

        var reduction = UsRemittances.Owed(data, D(2026, 10, 1), Rates).Single(o => o.AgencyId == UsRemittances.FutaCreditReductionId);

        Assert.Equal(314.96m, reduction.Amount);
    }

    #endregion

    #region State, unemployment, program and local dates

    private static UsPayrollRateService RatesWithPennsylvaniaRules()
    {
        var pa = UsEngineTestData.State("PA");
        pa.WithholdingAgency = new UsAgencyRef("pa-revenue", "Pennsylvania Department of Revenue");
        pa.Deposits =
        [
            new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 20 } },
            new UsDepositOption { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
        ];
        pa.Unemployment.Due = new UsDueRule { Rule = "dayOfMonthAfterQuarter", Day = 25 };
        pa.Programs =
        [
            new UsProgramRates { Code = "WH", Name = "Paid with withholding", Agency = new UsAgencyRef("pa-revenue", "Pennsylvania Department of Revenue") },
            new UsProgramRates { Code = "PFL", Name = "Paid leave", Agency = new UsAgencyRef("pa-leave", "Pennsylvania Paid Leave") },
        ];
        var edition = UsTestPayroll.Edition("2026-07", pa);
        edition.Collectors.Single(c => c.Id == "PA-PHILA").Deposits =
            [new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } }];
        return UsTestPayroll.Rates(edition);
    }

    private static CompanyData PennsylvaniaRun(UsDepositFrequency? frequency)
    {
        var data = new CompanyData();
        if (frequency is { } chosen)
            data.Settings.Company.UsPayroll = new UsPayrollSetup { States = [new UsStateAccount { State = "PA", DepositFrequency = chosen }] };
        data.PayRuns.Add(Run("PR-1", D(2026, 8, 14),
            Tax("state:PA", "state:PA", "Pennsylvania", 30m, 0m),
            Tax("sui:PA", "sui:PA", "Pennsylvania UC", 0m, 20m),
            Tax("local:PA-510101", "local:PA-PHILA", "Philadelphia Department of Revenue", 15m, 0m),
            Tax("program:PA:WH", "pa-revenue", "Pennsylvania Department of Revenue", 5m, 0m),
            Tax("program:PA:PFL", "pa-leave", "Pennsylvania Paid Leave", 4m, 0m)));
        return data;
    }

    [Fact(DisplayName = "State, unemployment, program and local dates follow each due rule in the edition, rolled past weekends")]
    public void DueRules()
    {
        var owed = UsRemittances.Owed(PennsylvaniaRun(UsDepositFrequency.Monthly), D(2026, 8, 31), RatesWithPennsylvaniaRules())
            .ToDictionary(o => o.AgencyId);

        // Monthly by the 20th: September 20 is a Sunday.
        Assert.Equal(D(2026, 9, 21), owed["state:PA"].DueDate);

        // The 25th of the month after the quarter: October 25 is a Sunday.
        Assert.Equal(D(2026, 10, 26), owed["sui:PA"].DueDate);

        // Philadelphia's monthly 15th, a Tuesday.
        Assert.Equal(D(2026, 9, 15), owed["local:PA-PHILA"].DueDate);

        // A program paid to the withholding agency follows its deposit; one with its own agency is due after the quarter, October 31 being a Saturday.
        Assert.Equal(D(2026, 9, 21), owed["pa-revenue"].DueDate);
        Assert.Equal(D(2026, 11, 2), owed["pa-leave"].DueDate);
    }

    [Fact(DisplayName = "The state's due rule is the one for the frequency chosen in Payroll setup")]
    public void ChosenFrequency()
    {
        var owed = UsRemittances.Owed(PennsylvaniaRun(UsDepositFrequency.Quarterly), D(2026, 8, 31), RatesWithPennsylvaniaRules())
            .ToDictionary(o => o.AgencyId);

        Assert.Equal(D(2026, 11, 2), owed["state:PA"].DueDate);
        Assert.Equal(D(2026, 11, 2), owed["pa-revenue"].DueDate);
    }

    [Theory(DisplayName = "With no saved choice, or one the edition no longer offers, the due date follows the deposit option Payroll setup shows")]
    [InlineData(null)]
    [InlineData(UsDepositFrequency.Semiweekly)]
    public void UnsavedOrRetiredChoiceFollowsSetup(UsDepositFrequency? saved)
    {
        var rates = RatesWithPennsylvaniaRules();
        var data = PennsylvaniaRun(saved);
        var account = data.Settings.Company.UsPayroll?.States.Single();
        var row = new UsStateAccountRow("PA", account, () => { }, rates.GetEdition("US-2026-07")!.StateFor("PA", D(2026, 8, 14)));

        var owed = UsRemittances.Owed(data, D(2026, 8, 31), rates).Single(o => o.AgencyId == "state:PA");

        // Setup shows Monthly, whose rule is the 20th: September 20 is a Sunday.
        Assert.Equal(UsDepositFrequency.Monthly, row.DepositFrequency);
        Assert.Equal(D(2026, 9, 21), owed.DueDate);
    }

    [Fact(DisplayName = "A state's deposit choice is the saved one while offered, else Monthly, else the first, with four common choices for a state the edition gives none")]
    public void OneRuleChoosesTheStateDeposit()
    {
        var pa = RatesWithPennsylvaniaRules().GetEdition("US-2026-07")!.StateFor("PA", D(2026, 8, 14));
        var annualOnly = new UsStateRates { Deposits = [new UsDepositOption { Frequency = UsDepositFrequency.Annually }] };

        Assert.Equal([UsDepositFrequency.Monthly, UsDepositFrequency.Quarterly], UsStateDeposits.Choices(pa));
        Assert.Equal(UsDepositFrequency.Quarterly, UsStateDeposits.Choose(pa, new UsStateAccount { DepositFrequency = UsDepositFrequency.Quarterly }));
        Assert.Equal(UsDepositFrequency.Monthly, UsStateDeposits.Choose(pa, new UsStateAccount { DepositFrequency = UsDepositFrequency.Semiweekly }));
        Assert.Equal(UsDepositFrequency.Monthly, UsStateDeposits.Choose(pa, null));
        Assert.Equal(UsDepositFrequency.Annually, UsStateDeposits.Choose(annualOnly, null));
        Assert.Equal([UsDepositFrequency.Semiweekly, UsDepositFrequency.Monthly, UsDepositFrequency.Quarterly, UsDepositFrequency.Annually],
            UsStateDeposits.Choices(null));
        Assert.Equal(UsDepositFrequency.Annually, UsStateDeposits.Choose(null, new UsStateAccount { DepositFrequency = UsDepositFrequency.Annually }));
    }

    /// <summary>Indiana and Maryland as the edition has them: each county's collector is the state's own withholding department, with its own first option.</summary>
    private static UsPayrollRateService RatesWithStateCollectedCounties()
    {
        static UsDepositOption Option(UsDepositFrequency frequency, string rule, int? day = null, int? days = null) =>
            new() { Frequency = frequency, Due = new UsDueRule { Rule = rule, Day = day, Days = days } };

        var indiana = UsEngineTestData.State("IN");
        indiana.WithholdingAgency = new UsAgencyRef("state:IN", "Indiana Department of Revenue");
        indiana.Deposits = [Option(UsDepositFrequency.Monthly, "dayOfNextMonth", day: 30), Option(UsDepositFrequency.Monthly, "dayOfNextMonth", day: 20)];
        var maryland = UsEngineTestData.State("MD");
        maryland.WithholdingAgency = new UsAgencyRef("state:MD", "Comptroller of Maryland");
        maryland.Deposits = [Option(UsDepositFrequency.Semiweekly, "daysAfterPayDate", days: 3), Option(UsDepositFrequency.Monthly, "dayOfNextMonth", day: 15)];

        var edition = UsTestPayroll.Edition("2026-07", indiana, maryland);
        edition.Collectors.Add(new UsCollector { Id = "IN-DOR", Name = "Indiana Department of Revenue", Deposits = [Option(UsDepositFrequency.Monthly, "dayOfNextMonth", day: 20)] });
        edition.Collectors.Add(new UsCollector { Id = "MD-COMPTROLLER", Name = "Comptroller of Maryland", Deposits = [Option(UsDepositFrequency.Semiweekly, "daysAfterPayDate", days: 3)] });
        edition.LocalAreas.Add(new UsLocalAreaRates { Id = "IN-02", State = "IN", Name = "Allen County", CollectorId = "IN-DOR" });
        edition.LocalAreas.Add(new UsLocalAreaRates { Id = "MD-01", State = "MD", Name = "Allegany County", CollectorId = "MD-COMPTROLLER" });
        return UsTestPayroll.Rates(edition);
    }

    [Fact(DisplayName = "County tax filed on the state's own withholding return is due when the state's withholding is")]
    public void CountyTaxOnTheStateReturnFollowsTheStateDeposit()
    {
        var data = new CompanyData();
        data.Settings.Company.UsPayroll = new UsPayrollSetup
        {
            States = [new UsStateAccount { State = "IN", DepositFrequency = UsDepositFrequency.Monthly }],
        };
        data.PayRuns.Add(Run("PR-1", D(2026, 8, 14),
            Tax("state:IN", "state:IN", "Indiana Department of Revenue", 30m, 0m),
            Tax("local:IN-02", "local:IN-DOR", "Indiana Department of Revenue", 15m, 0m),
            Tax("state:MD", "state:MD", "Comptroller of Maryland", 40m, 0m),
            Tax("local:MD-01", "local:MD-COMPTROLLER", "Comptroller of Maryland", 12m, 0m)));

        var owed = UsRemittances.Owed(data, D(2026, 8, 31), RatesWithStateCollectedCounties()).ToDictionary(o => o.AgencyId);

        // Indiana's WH-1 on setup's Monthly is due the 30th, where the county collector's own first option is the 20th.
        Assert.Equal(D(2026, 9, 30), owed["state:IN"].DueDate);
        Assert.Equal(owed["state:IN"].DueDate, owed["local:IN-DOR"].DueDate);

        // Maryland's MW506 with no saved choice is Monthly by the 15th, where the county collector's own first option is semiweekly.
        Assert.Equal(D(2026, 9, 15), owed["state:MD"].DueDate);
        Assert.Equal(owed["state:MD"].DueDate, owed["local:MD-COMPTROLLER"].DueDate);
    }

    #endregion

    #region Plan payments

    private static CompanyData RunWithPlans(DateTime payDate)
    {
        var data = new CompanyData();
        var run = Run("PR-1", payDate, Irs("federal", 200m));
        var us = run.Lines[0].Us!;
        us.Deductions =
        [
            new UsDeductionLine { Kind = UsDeductionKind.Traditional401k, Amount = 100m },
            new UsDeductionLine { Kind = UsDeductionKind.SimpleIra, Amount = 50m },
            new UsDeductionLine { Kind = UsDeductionKind.Section125Health, Amount = 40m },
            new UsDeductionLine { Kind = UsDeductionKind.Hsa, Amount = 30m },
        ];
        us.EmployerHsa = 25m;
        data.PayRuns.Add(run);
        return data;
    }

    [Fact(DisplayName = "Each plan is owed its deductions, and the HSA provider the employer's HSA too, due on the pay date")]
    public void EachPlanAppears()
    {
        var data = RunWithPlans(D(2026, 8, 14));

        var plans = UsRemittances.PlansOwed(data, D(2026, 8, 14), Rates).ToDictionary(o => o.AgencyId);

        Assert.Equal(4, plans.Count);
        Assert.Equal(("401(k) plan", 100m), (plans["plan:Traditional401k"].AgencyName, plans["plan:Traditional401k"].Amount));
        Assert.Equal(("SIMPLE IRA plan", 50m), (plans["plan:SimpleIra"].AgencyName, plans["plan:SimpleIra"].Amount));
        Assert.Equal(("Health insurance (Section 125)", 40m), (plans["plan:Section125Health"].AgencyName, plans["plan:Section125Health"].Amount));

        // $30 from pay and $25 from the employer.
        Assert.Equal(("HSA provider", 55m), (plans["plan:Hsa"].AgencyName, plans["plan:Hsa"].Amount));
        Assert.All(plans.Values, p => Assert.Equal(D(2026, 8, 14), p.DueDate));

        // The plans are not tax agencies, so the taxes list keeps to the IRS.
        Assert.Equal("irs", Assert.Single(UsRemittances.Owed(data, D(2026, 8, 14), Rates)).AgencyId);
    }

    [Fact(DisplayName = "A plan payment due on Christmas Day is due the next business day")]
    public void PlanDueDateRolls() =>
        Assert.All(UsRemittances.PlansOwed(RunWithPlans(D(2026, 12, 25)), D(2026, 12, 25), Rates),
            p => Assert.Equal(D(2026, 12, 28), p.DueDate));

    [Fact(DisplayName = "Recording each plan payment clears it from what is owed and from Payroll Remittances Owing")]
    public void RecordingAPlanClearsIt()
    {
        var data = RunWithPlans(D(2026, 8, 14));
        var date = D(2026, 8, 31);

        // The IRS's 200 and the plans' 100 + 50 + 40 + 55.
        Assert.Equal(445m, PayrollBooks.OwingAsOf(data, date).Sum(o => o.Amount));

        foreach (var plan in UsRemittances.PlansOwed(data, date, Rates))
        {
            var expense = UsRemittances.Record(data, plan, D(2026, 8, 14));
            Assert.Equal($"Payroll remittance - {plan.AgencyName}", expense.Description);
            Assert.Equal(plan.Amount, expense.Total);
        }

        Assert.Empty(UsRemittances.PlansOwed(data, date, Rates));
        Assert.Equal(200m, PayrollBooks.OwingAsOf(data, date).Sum(o => o.Amount));
    }

    [Fact(DisplayName = "The employer's HSA contribution is part of the run's cost, but not of what is withheld")]
    public void EmployerHsaCountsInTotalCost()
    {
        var line = new PayRunLine
        {
            GrossPay = 2000m,
            Us = new UsPayLine
            {
                Taxes = [Irs("federal", 200m), Irs("social-security", 124m, 124m), Futa(12m)],
                EmployerHsa = 25m,
            },
        };
        var run = new PayRun { Lines = [line] };

        // Employer Social Security 124 + FUTA 12 + HSA 25 = 161 on 2,000 gross.
        Assert.Equal(161m, run.TotalEmployerShare);
        Assert.Equal(2161m, run.TotalCost);

        // The agencies get 200 + 124 + 124 + 12 = 460, of which 200 + 124 came out of pay.
        Assert.Equal(460m, run.TotalRemittance);
        Assert.Equal(324m, run.TotalWithheld);
    }

    #endregion
}
