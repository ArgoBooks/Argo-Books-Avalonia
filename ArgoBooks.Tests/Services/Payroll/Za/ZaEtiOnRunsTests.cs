using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The Employment Tax Incentive line each of Fynbos Bakery's December 2026 runs gets when it is approved.</summary>
public class ZaEtiOnRunsTests
{
    private readonly CompanyData _bakery = ZaSampleStaff.Company();

    private static PayrollStatutoryLine? EtiOn(PayRunLine line) => line.Za!.Statutory.SingleOrDefault(s => s.Code == ZaStatutoryCodes.Eti);

    /// <summary>Approves each draft in order, giving each its ETI line first, and returns the amount each was given.</summary>
    private List<(PayRun Run, decimal Amount)> ApproveDecember()
    {
        var given = new List<(PayRun, decimal)>();
        foreach (PayRun run in ZaOwedTestRuns.DecemberDrafts(_bakery))
        {
            decimal amount = ZaEtiOnRuns.AmountFor(_bakery, run, ZaOwedTestRuns.EditionFor);
            ZaEtiOnRuns.Apply(_bakery, run, ZaOwedTestRuns.EditionFor);
            ZaOwedTestRuns.Approve(_bakery, run);
            given.Add((run, amount));
        }

        return given;
    }

    [Fact]
    public void DecembersRunsGetTheEtiLinesOfDesignThreePointOne()
    {
        List<(PayRun Run, decimal Amount)> given = ApproveDecember();

        Assert.Equal([0.00m, 0.00m, 0.00m, 0.00m, -3_000.00m, 915.00m], given.Select(g => g.Amount));
        Assert.All(given.Take(4), g => Assert.Null(EtiOn(g.Run.Lines.Single())));

        PayRun monthly = given[4].Run;
        PayRunLine naledi = monthly.Lines.Single(l => l.EmployeeId == ZaOwedTestRuns.Find(_bakery, "Naledi").Id);
        PayrollStatutoryLine eti = EtiOn(naledi)!;
        Assert.Equal((0m, -3_000.00m, ZaStatutoryCodes.SarsAgency, ZaStatutoryCodes.SarsName, ZaStatutoryCodes.EtiName),
            (eti.Employee, eti.Employer, eti.AgencyId, eti.AgencyName, eti.Name));
        Assert.Single(monthly.Lines, l => EtiOn(l) != null);

        Assert.Equal(915.00m, EtiOn(given[5].Run.Lines.Single())!.Employer);
        Assert.Equal(2_085.00m, ZaEti.UtilisedOnLines(_bakery, ZaOwedTestRuns.December));
    }

    [Fact]
    public void TheEtiLineSitsAfterSdlAndBeforeTheFunds()
    {
        ApproveDecember();

        PayRun monthly = _bakery.PayRuns.Single(ZaOwedTestRuns.IsMonthly);
        PayRunLine naledi = monthly.Lines.Single(l => l.EmployeeId == ZaOwedTestRuns.Find(_bakery, "Naledi").Id);
        Assert.Equal(
            [ZaStatutoryCodes.Paye, ZaStatutoryCodes.Uif, ZaStatutoryCodes.Sdl, ZaStatutoryCodes.Eti, ZaStatutoryCodes.Pension, ZaStatutoryCodes.Medical],
            naledi.Za!.Statutory.Select(s => s.Code));
    }

    [Fact]
    public void ApplyingAgainReplacesTheLine()
    {
        List<PayRun> drafts = ZaOwedTestRuns.DecemberDrafts(_bakery);
        foreach (PayRun weekly in drafts.Take(4))
        {
            ZaOwedTestRuns.Approve(_bakery, weekly);
        }

        PayRun monthly = drafts[4];
        ZaEtiOnRuns.Apply(_bakery, monthly, ZaOwedTestRuns.EditionFor);
        ZaEtiOnRuns.Apply(_bakery, monthly, ZaOwedTestRuns.EditionFor);

        PayrollStatutoryLine eti = Assert.Single(monthly.Lines.SelectMany(l => l.Za!.Statutory), s => s.Code == ZaStatutoryCodes.Eti);
        Assert.Equal(-3_000.00m, eti.Employer);
    }

    [Fact]
    public void ABusinessThatDoesNotClaimEtiGetsNoLine()
    {
        _bakery.Settings.Company.ZaPayroll!.ClaimEti = false;

        List<(PayRun Run, decimal Amount)> given = ApproveDecember();

        Assert.All(given, g => Assert.Equal(0.00m, g.Amount));
        Assert.DoesNotContain(_bakery.PayRuns.SelectMany(r => r.Lines).SelectMany(l => l.Za!.Statutory), s => s.Code == ZaStatutoryCodes.Eti);
    }

    [Fact]
    public void EtiNeverTakesMoreThanTheMonthsPaye()
    {
        List<PayRun> drafts = ZaOwedTestRuns.DecemberDrafts(_bakery);
        PayRun monthly = drafts[4];
        foreach (PayRunLine line in monthly.Lines)
        {
            line.Za!.Statutory.RemoveAll(s => s.Code == ZaStatutoryCodes.Paye);
        }

        monthly.Lines[0].Za!.Statutory.Insert(0, ZaOwedTestRuns.Sars(ZaStatutoryCodes.Paye, 900.00m, 0m, 0m));
        foreach (PayRun weekly in drafts.Take(4))
        {
            ZaOwedTestRuns.Approve(_bakery, weekly);
        }

        Assert.Equal(-900.00m, ZaEtiOnRuns.AmountFor(_bakery, monthly, ZaOwedTestRuns.EditionFor));
    }
}
