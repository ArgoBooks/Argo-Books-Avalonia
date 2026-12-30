using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Fynbos Bakery's Employees and Pay Runs pages on Monday 4 January 2027, with South African payroll switched on.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public sealed class ZaPayrollPagesTests : IDisposable
{
    private static readonly DateTime Today = new(2027, 1, 4);

    private readonly PayrollReleaseScope _release = new(southAfrica: true, singapore: false);

    private static void Use(CompanyData data)
    {
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        App.UndoRedoManager.Clear();
    }

    public void Dispose()
    {
        App.UndoRedoManager.Clear();
        App.SetCompanyManagerForTesting(null);
        _release.Dispose();
    }

    [Fact]
    public void PayRuns_ShowTheTaxYearAndWhatIsOwed()
    {
        Use(ZaSampleYear.Build(Today));

        var page = new PayRunsPageViewModel { ZaAsOf = Today, ZaEditionFor = ZaSampleYear.EditionFor, HasPayroll = true };

        Assert.True(page.IsSouthAfrica);
        Assert.Equal(37, page.ApprovedCount);
        Assert.Equal("R1,398,212.31", page.YearToDateGross);
        Assert.Equal("Since 1 March 2026", page.ZaGrossSince);
        Assert.Equal("Owed to SARS and funds", page.RemittanceYearLabel);
        Assert.Equal("R50,942.98", page.YearToDateRemittance);
        Assert.Equal("PAYE, UIF, SDL and funds", page.OwedToGovernmentFor);
        Assert.Equal("Due next", page.RemittanceDueLabel);
        Assert.Equal("EMP201 and SARS", page.RemittanceDue);
        Assert.Equal("Thu 7 Jan", page.DueNextFor);
    }

    [Fact]
    public void PayRuns_ListTheNewestRunsWithHowOftenTheyPay()
    {
        Use(ZaSampleYear.Build(Today));

        var page = new PayRunsPageViewModel { ZaAsOf = Today, ZaEditionFor = ZaSampleYear.EditionFor, HasPayroll = true };

        Assert.Equal(
            [("2026-12-31", "Weekly", "26 Dec 2026 to 1 Jan 2027", "1", "1,280.00", "1,267.20", "Approved"),
             ("2026-12-24", "Monthly", "1 to 31 Dec 2026", "5", "156,432.31", "114,516.92", "Approved"),
             ("2026-12-24", "Weekly", "19 to 25 Dec 2026", "1", "1,280.00", "1,267.20", "Approved"),
             ("2026-12-18", "Weekly", "12 to 18 Dec 2026", "1", "1,600.00", "1,584.00", "Approved")],
            page.PayRuns.Take(4).Select(r => (r.PayDate, r.ZaPaid, r.Period, r.Employees, r.Gross, r.Net, r.Status)));
    }

    [Fact]
    public void Employees_ShowSixPeopleWithTheirPayAndTax()
    {
        Use(ZaSampleYear.Build(Today));

        var page = new EmployeesPageViewModel { HasPayroll = true };

        Assert.True(page.IsSouthAfrica);
        Assert.Equal("Paid", page.ProvinceLabel);
        Assert.Equal(6, page.ActiveCount);
        Assert.Equal(0, page.ArchivedCount);
        Assert.Equal("R139,646.67", page.MonthlyPayroll);
        Assert.Equal(
            [("Ayesha Patel", "Café manager", "Monthly", "R22,000.00 a month", "SARS tables", "Active"),
             ("Lerato Khumalo", "Barista", "Weekly", "R32.00 an hour", "SARS tables", "Active"),
             ("Naledi Mokoena", "Director", "Monthly", "R65,000.00 a month", "SARS tables", "Active"),
             ("Pieter van der Merwe", "Head baker", "Monthly", "R28,000.00 a month", "SARS tables", "Active"),
             ("Sipho Dlamini", "Baker's assistant", "Monthly", "R5,400.00 a month", "SARS tables", "Active"),
             ("Thabo Nkosi", "Delivery driver", "Monthly", "R7,200.00 a month", "SARS tables", "Active")],
            page.Employees.Select(e => (e.Name, e.Job, e.Province, e.PayRate, e.TaxRegime, e.Status)));
    }

    [Fact]
    public void WithoutThePayrollPlan_PayRunsShowTheTeaserRows()
    {
        Use(ZaSampleStaff.Company());

        var page = new PayRunsPageViewModel { HasPayroll = false };

        Assert.True(page.ShowTeaser);
        Assert.Equal(37, page.ApprovedCount);
        Assert.Equal("R1,398,212.31", page.YearToDateGross);
        Assert.Equal("R50,942.98", page.YearToDateRemittance);
        Assert.Equal("EMP201 and SARS", page.RemittanceDue);
        Assert.Equal(
            [("2026-12-31", "Weekly", "26 Dec 2026 to 1 Jan 2027", "1", "1,280.00", "1,267.20", "Sample"),
             ("2026-12-24", "Monthly", "1 to 31 Dec 2026", "5", "156,432.31", "114,516.92", "Sample"),
             ("2026-12-24", "Weekly", "19 to 25 Dec 2026", "1", "1,280.00", "1,267.20", "Sample"),
             ("2026-12-18", "Weekly", "12 to 18 Dec 2026", "1", "1,600.00", "1,584.00", "Sample")],
            page.PayRuns.Select(r => (r.PayDate, r.ZaPaid, r.Period, r.Employees, r.Gross, r.Net, r.Status)));
        Assert.All(page.PayRuns, r => Assert.False(r.IsApproved));
    }

    [Fact]
    public void PayRuns_AfterPayingDecemberAndVoidingARun_OweNothing()
    {
        CompanyData data = ZaSampleYear.Build(Today);
        foreach (ZaAgencyOwed owed in ZaRemittances.Owed(data, Today, ZaSampleYear.EditionFor).Where(o => !o.IsPaid).ToList())
            ZaRemittances.Record(data, owed, new ZaPaymentDetails(Today, "7230767891L26120043", 0m));
        Assert.NotNull(ZaPayrollService.Shared.Void(data, data.PayRuns.Single(r => r.PayDate == new DateTime(2026, 12, 31) && r.Status == PayRunStatus.Approved)));
        Use(data);

        var page = new PayRunsPageViewModel { ZaAsOf = Today, ZaEditionFor = ZaSampleYear.EditionFor, HasPayroll = true };

        Assert.Equal("R0.00", page.YearToDateRemittance);
        Assert.False(page.HasRemittanceOwing);
        Assert.Equal("Nothing due", page.RemittanceDue);
    }

    [Fact]
    public async Task VoidingAFinalPay_TakesTheLeavingBackAndUndoPutsItBack()
    {
        CompanyData data = ZaSampleYear.Build(ZaSampleYear.AyeshasLastDay);
        Employee ayesha = ZaSampleYear.Find(data, "Ayesha");
        ZaLeaving leaving = ayesha.Za!.Leaving!;
        PayRun finalPay = data.PayRuns.Single(r => r.Status == PayRunStatus.Approved && r.Lines is [{ } line] && line.EmployeeId == ayesha.Id);
        Use(data);
        var page = new PayRunsPageViewModel { ZaAsOf = ZaSampleYear.AyeshasLastDay, ZaEditionFor = ZaSampleYear.EditionFor, HasPayroll = true };
        PropertyInfo dialog = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        object? priorDialog = dialog.GetValue(null);
        Func<bool> hasPayroll = ZaPayrollWindows.HasPayroll;
        dialog.SetValue(null, null);
        ZaPayrollWindows.HasPayroll = () => true;
        try
        {
            await page.VoidRunCommand.ExecuteAsync(page.PayRuns.Single(r => r.Id == finalPay.Id));

            Assert.Equal(PayRunStatus.Void, finalPay.Status);
            Assert.Null(ayesha.EndDate);
            Assert.Null(ayesha.Za.Leaving);

            App.UndoRedoManager.Undo();

            Assert.Equal(PayRunStatus.Approved, finalPay.Status);
            Assert.Equal(ZaSampleYear.AyeshasLastDay, ayesha.EndDate);
            Assert.Same(leaving, ayesha.Za.Leaving);

            App.UndoRedoManager.Redo();

            Assert.Null(ayesha.EndDate);
            Assert.Null(ayesha.Za.Leaving);
        }
        finally
        {
            dialog.SetValue(null, priorDialog);
            ZaPayrollWindows.HasPayroll = hasPayroll;
            page.Cleanup();
        }
    }

    [Fact]
    public void WithoutThePayrollPlan_PayslipsAndVoidOfferThePlanAndDoNothing()
    {
        CompanyData data = ZaSampleYear.Build(Today);
        PayRun run = data.PayRuns.Single(r => r.PayDate == new DateTime(2026, 12, 31) && r.Status == PayRunStatus.Approved);
        int runs = data.PayRuns.Count;
        int upgrades = 0;
        Func<bool> hasPayroll = ZaPayrollWindows.HasPayroll;
        Action openUpgrade = ZaPayrollWindows.OpenUpgrade;
        ZaPayrollWindows.HasPayroll = () => false;
        ZaPayrollWindows.OpenUpgrade = () => upgrades++;
        try
        {
            Assert.Empty(ZaPayrollWindows.PayslipPdf(data, run, run.Lines[0]));
            Assert.Null(ZaPayrollWindows.VoidRun(data, run));

            Assert.Equal(2, upgrades);
            Assert.Equal(PayRunStatus.Approved, run.Status);
            Assert.Equal(runs, data.PayRuns.Count);
        }
        finally
        {
            ZaPayrollWindows.HasPayroll = hasPayroll;
            ZaPayrollWindows.OpenUpgrade = openUpgrade;
        }
    }
}
