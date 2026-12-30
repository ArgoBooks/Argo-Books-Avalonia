using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The payroll service on Fynbos Bakery after its November runs: the next period, the December monthly draft, approving it with the incentive, and voiding it.</summary>
public class ZaPayrollServiceTests
{
    private static readonly DateTime ChristmasEve = new(2026, 12, 24);

    private readonly ZaPayrollService _service = ZaPayrollService.Shared;

    // The day before the 24 December runs, where the weekly run is approved before the monthly one.
    private readonly CompanyData _data = ZaSampleYear.Build(new DateTime(2026, 12, 23));

    private PayRun ApproveChristmasWeek()
    {
        (DateTime start, DateTime end, DateTime payDate) = _service.NextPeriod(_data, PayFrequency.Weekly);
        PayRun week = _service.CreateDraft(_data, PayFrequency.Weekly, start, end, payDate);
        _service.ApproveAndRecord(_data, week);
        return week;
    }

    private PayRun DecemberDraft()
    {
        (DateTime start, DateTime end, DateTime payDate) = _service.NextPeriod(_data, PayFrequency.Monthly);
        PayRun run = _service.CreateDraft(_data, PayFrequency.Monthly, start, end, payDate);
        ZaPayEntries ayesha = Line(run, "Ayesha").Za!.Entries;
        ayesha.LeaveDays = 2m;
        ayesha.OneOffs.Add(new ZaOneOff { Kind = ZaOneOffKind.Bonus, Amount = 22_000m });
        Line(run, "Thabo").Za!.Entries.OvertimeHours = 6m;
        _service.Recalculate(_data, run);
        return run;
    }

    private PayRunLine Line(PayRun run, string firstNames) => run.Lines.Single(l => l.EmployeeId == ZaSampleYear.Find(_data, firstNames).Id);

    private static decimal Paye(PayRun run) => run.Lines.SelectMany(l => l.Za!.Statutory).Where(s => s.Code == ZaStatutoryCodes.Paye).Sum(s => s.Employee);

    [Fact]
    public void OnlyFrequenciesWithStaffAreOffered()
    {
        Assert.Equal([PayFrequency.Monthly, PayFrequency.Weekly], _service.FrequenciesWithStaff(ZaSampleStaff.Company()));
    }

    [Fact]
    public void AfterNovemberTheMonthlyPeriodIsDecemberPaidOnChristmasEve()
    {
        Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), ChristmasEve), _service.NextPeriod(_data, PayFrequency.Monthly));
    }

    [Fact]
    public void TheChristmasWeekEndsOnFridayAndIsPaidOnThursday()
    {
        Assert.Equal((new DateTime(2026, 12, 19), new DateTime(2026, 12, 25), ChristmasEve), _service.NextPeriod(_data, PayFrequency.Weekly));
    }

    [Fact]
    public void TheDecemberDraftHasAMonthlyLineForEachMonthlyEmployee()
    {
        (DateTime start, DateTime end, DateTime payDate) = _service.NextPeriod(_data, PayFrequency.Monthly);

        PayRun run = _service.CreateDraft(_data, PayFrequency.Monthly, start, end, payDate);

        Assert.Equal(5, run.Lines.Count);
        Assert.DoesNotContain(run.Lines, l => l.EmployeeName == "Lerato Khumalo");
        Assert.All(run.Lines, l => Assert.Equal((PayFrequency.Monthly, 12), (l.Za!.Frequency, l.Za.PeriodsInYear)));
        Assert.Equal(PayRunStatus.Draft, run.Status);
        Assert.Equal("ZA-2027", run.RateEditionId);
        Assert.DoesNotContain(run, _data.PayRuns);
    }

    [Fact]
    public void TheDecemberDraftAddsUpToDesignThreePointOne()
    {
        PayRun run = DecemberDraft();

        Assert.Equal(156_432.31m, run.TotalGross);
        Assert.Equal(27_429.71m, Paye(run));
        Assert.Equal(114_516.92m, run.Lines.Sum(l => l.NetPay));
        Assert.Equal(18_000m, ZaPayrollService.LoanBalances(_data, ZaSampleYear.Find(_data, "Pieter"), run)["LOAN-001"]);
        Assert.Equal(123.75m, Line(run, "Pieter").Za!.Items.Single(i => i.Kind == ZaPayItemKind.LoanBenefit).Amount);
    }

    [Fact]
    public void TheDraftKeepsItsWorthKnowingLines()
    {
        PayRun run = DecemberDraft();

        Assert.Contains(
            "Ayesha Patel: her R22,000.00 bonus is taxed as a once-a-year payment, R5,720.00 of tax.",
            ZaPayrollService.NotesFor(Line(run, "Ayesha")).Select(n => string.Format(CultureInfo.InvariantCulture, n.Format, [.. n.Args])));
    }

    [Fact]
    public void ApprovingRecordsTheWagesAndTheIncentive()
    {
        ApproveChristmasWeek();
        PayRun run = DecemberDraft();

        IReadOnlyList<Expense> expenses = _service.ApproveAndRecord(_data, run);

        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Contains(run, _data.PayRuns);
        Assert.Equal(5, expenses.Count);
        Assert.Equal(114_516.92m, expenses.Sum(e => e.Total));
        PayrollStatutoryLine eti = Line(run, "Naledi").Za!.Statutory.Single(s => s.Code == ZaStatutoryCodes.Eti);
        Assert.Equal((ZaStatutoryCodes.SarsAgency, 0.00m, -3_000.00m), (eti.AgencyId, eti.Employee, eti.Employer));
        Assert.Single(run.Lines.SelectMany(l => l.Za!.Statutory), s => s.Code == ZaStatutoryCodes.Eti);
        Assert.Equal(27_276.38m, run.Lines.SelectMany(l => l.Za!.Statutory).Where(s => s.AgencyId == ZaStatutoryCodes.SarsAgency).Sum(s => s.Employee + s.Employer));
        Assert.Equal(8_910.99m, run.TotalEmployerShare);
    }

    [Fact]
    public void ApprovingTwiceRecordsNothingMore()
    {
        PayRun run = DecemberDraft();
        _service.ApproveAndRecord(_data, run);

        Assert.Empty(_service.ApproveAndRecord(_data, run));
    }

    [Fact]
    public void AVoidAndItsReversalAddUpToNothing()
    {
        ApproveChristmasWeek();
        PayRun run = DecemberDraft();
        IReadOnlyList<Expense> expenses = _service.ApproveAndRecord(_data, run);

        PayRun reversal = _service.Void(_data, run) ?? throw new Xunit.Sdk.XunitException("The run wasn't voided.");

        Assert.Equal(PayRunStatus.Void, run.Status);
        Assert.Equal(run.Id, reversal.VoidsPayRunId);
        Assert.DoesNotContain(_data.Expenses, e => expenses.Contains(e));
        PayRunLine[] both = [.. run.Lines, .. reversal.Lines];
        Assert.Equal(0.00m, both.Sum(l => l.GrossPay));
        Assert.Equal(0.00m, both.Sum(l => l.NetPay));
        Assert.Equal(0.00m, both.Sum(l => l.TotalRemittance));
        Assert.Equal(0.00m, both.Sum(l => l.EmployerShare));
        Assert.Equal(0.00m, both.Sum(l => l.TotalCost));
        Assert.Equal(0.00m, both.Sum(l => l.Za!.TotalStatutory));
        Assert.Equal(0.00m, both.Sum(l => l.Za!.EmployeeShare));
        Assert.Equal(0.00m, both.Sum(l => l.Za!.TotalRecovered));
        Assert.Equal(0.00m, both.SelectMany(l => l.Za!.Items).Sum(i => i.Amount));
        Assert.Equal(0.00m, both.SelectMany(l => l.Za!.Items).Sum(i => i.Taxable));
        Assert.Equal(0.00m, both.Sum(l => l.Za!.Tax.Paye + l.Za.Tax.Remuneration + l.Za.Tax.Balance + l.Za.Tax.TaxBeforeCredits));
        Assert.Equal(0.00m, both.Sum(l => l.Za!.Tax.MedicalCreditUsed + l.Za.Tax.AdditionalMedicalCreditUsed + l.Za.Tax.Irregular));
        Assert.Equal(0.00m, both.Sum(l => l.Za!.UifCapped + l.Za.SdlBase + l.Za.CoidaEarnings));
        Assert.Equal(0m, both.Sum(l => l.Za!.LeaveBuilt - l.Za.LeaveTaken + l.Za.OrdinaryHours + l.Za.OvertimeHours));
        Assert.All(reversal.Lines.Zip(run.Lines), p => Assert.Equal(
            p.Second.Za!.Statutory.Select(s => (s.Code, s.Name, s.AgencyId)),
            p.First.Za!.Statutory.Select(s => (s.Code, s.Name, s.AgencyId))));
    }

    [Fact]
    public void TheMonthsIncentiveSettlesOnTheNextRunAfterAVoid()
    {
        ApproveChristmasWeek();
        PayRun run = DecemberDraft();
        _service.ApproveAndRecord(_data, run);
        _service.Void(_data, run);

        PayRun again = DecemberDraft();
        _service.ApproveAndRecord(_data, again);

        Assert.Equal(-3_000.00m, again.Lines.SelectMany(l => l.Za!.Statutory).Where(s => s.Code == ZaStatutoryCodes.Eti).Sum(s => s.Employer));
        Assert.Equal(3_000.00m, ZaEti.UtilisedOnLines(_data, new DateTime(2026, 12, 1)));
        Assert.Equal(18_000m, ZaPayrollService.LoanBalances(_data, ZaSampleYear.Find(_data, "Pieter"), again)["LOAN-001"]);
        Assert.Equal(27_429.71m, Paye(again));
    }

    [Fact]
    public void AVoidNobodyRedoesLeavesTheMonthsIncentiveSettled()
    {
        ApproveChristmasWeek();
        PayRun run = DecemberDraft();
        _service.ApproveAndRecord(_data, run);
        ApproveChristmasWeek();

        _service.Void(_data, run);

        Assert.Equal(0.00m, ZaEti.UtilisedOnLines(_data, new DateTime(2026, 12, 1)));
    }

    [Fact]
    public void APayDateNoEditionCoversIsRefused()
    {
        var refused = Assert.Throws<ZaPayrollNotSupportedException>(() =>
            _service.CreateDraft(_data, PayFrequency.Monthly, new DateTime(2020, 3, 1), new DateTime(2020, 3, 31), new DateTime(2020, 3, 25)));

        Assert.Equal(ZaPayRefusals.NoRates, refused.Message);
    }

    [Fact]
    public void ARefusalNamesTheEmployee()
    {
        Employee naledi = ZaSampleYear.Find(_data, "Naledi");
        naledi.Za!.Funds.Add(new ZaFundMembership { FundId = "gone", Basis = ZaFundBasis.PercentOfSalary, Employee = 1m, Employer = 1m });
        (DateTime start, DateTime end, DateTime payDate) = _service.NextPeriod(_data, PayFrequency.Monthly);

        var refused = Assert.Throws<ZaEmployeePayRefusedException>(() => _service.CreateDraft(_data, PayFrequency.Monthly, start, end, payDate));

        Assert.Equal(("Naledi Mokoena", ZaPayRefusals.MissingFund), (refused.EmployeeName, refused.Refusal));
    }
}
