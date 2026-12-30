using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

// The modal collection also keeps these apart from the release switch tests, because a collection that turns parallel runs off runs on its own.
public class SgPayrollPagesTests : ModalViewModelTestBase
{
    private static readonly DateTime LastDayOf2026 = new(2026, 12, 31);

    private static PayrollReleaseScope SingaporeOn() => new(southAfrica: ZaPayrollRelease.Ready, singapore: true);

    // October to December run through the engine and approved, with October's and November's payments recorded, as design 3.2 and 3.3 have them.
    private static CompanyData Sample(bool withRuns = true)
    {
        CompanyData data = SgSampleStaff.Company();
        if (withRuns)
        {
            var service = new SgPayrollService(rates: SgSampleRuns.Rates);
            Approve(service, data, SgSampleStaff.October, SgSampleStaff.OctoberPayDate, null);
            Approve(service, data, SgSampleStaff.November, SgSampleStaff.NovemberPayDate, null);
            Approve(service, data, SgSampleStaff.December, SgSampleStaff.DecemberPayDate, SgSampleStaff.EnterDecember);
            SgSampleRuns.PayOctoberAndNovember(data);
        }

        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return data;
    }

    private static void Approve(SgPayrollService service, CompanyData data, DateTime month, DateTime payDate, Action<PayRunLine>? enter)
    {
        PayRun run = service.CreateDraft(data, month, payDate)!;
        foreach (PayRunLine line in run.Lines)
        {
            if (line.EmployeeId == SgSampleStaff.DanielId)
            {
                line.Sg!.Hours = 96m;
            }

            enter?.Invoke(line);
        }

        service.Recalculate(data, run);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
    }

    private static EmployeeDisplayItem Row(EmployeesPageViewModel page, string id) => page.Employees.Single(e => e.Id == id);

    [Fact]
    public void TheEmployeesPageShowsEachPersonsCpfTableFundAndMonthlyPay()
    {
        using var release = SingaporeOn();
        Sample();
        var page = new EmployeesPageViewModel { HasPayroll = true };
        try
        {
            page.Load();

            Assert.True(page.IsSingapore);
            Assert.Equal(7, page.Employees.Count);

            EmployeeDisplayItem arjun = Row(page, SgSampleStaff.ArjunId);
            Assert.Equal("Delivery driver", arjun.Job);
            Assert.Equal("Citizen", arjun.Citizenship);
            Assert.Equal("Table 1, above 60 to 65", arjun.Cpf);
            Assert.Equal("S$2,400.00", arjun.MonthlyPay);
            Assert.Equal("SINDA", arjun.Fund);
            Assert.Equal("Active", arjun.Status);

            EmployeeDisplayItem rizal = Row(page, SgSampleStaff.RizalId);
            Assert.Equal("Work Permit", rizal.Citizenship);
            Assert.Equal("None", rizal.Cpf);
            Assert.Equal("MBMF", rizal.Fund);

            Assert.Equal("Table 1, 55 and below", Row(page, SgSampleStaff.TanId).Cpf);
            Assert.Equal("CDAC", Row(page, SgSampleStaff.TanId).Fund);
            Assert.Equal("Permanent resident", Row(page, SgSampleStaff.ChenId).Citizenship);
            Assert.Equal("S$3,350.00", Row(page, SgSampleStaff.NurulId).MonthlyPay);
            Assert.Equal("S$12.50 an hour", Row(page, SgSampleStaff.DanielId).MonthlyPay);
            Assert.Equal("ECF", Row(page, SgSampleStaff.DanielId).Fund);

            Assert.Equal(7, page.ActiveCount);
            Assert.Equal("S$26,950.00", page.MonthlyPayroll);
            Assert.Equal(0, page.ArchivedCount);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void SomeoneLeavingShowsTheirLastDay()
    {
        using var release = SingaporeOn();
        CompanyData data = Sample(withRuns: false);
        Employee rizal = data.Employees.Single(e => e.Id == SgSampleStaff.RizalId);
        SgSampleStaff.SetRizalLeaving(rizal);
        DateTime lastDay = DateTime.Today.AddDays(30);
        rizal.EndDate = lastDay;
        rizal.Sg!.Leaving!.LastDay = lastDay;
        var page = new EmployeesPageViewModel { HasPayroll = true };
        try
        {
            page.Load();

            Assert.Equal($"Leaving {lastDay:dd-MM-yyyy}", Row(page, SgSampleStaff.RizalId).Status);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void ThePayRunsPageOnTheLastDayOf2026ShowsTheThreeRunsAndWhatIsOwed()
    {
        using var release = SingaporeOn();
        Sample();
        var page = new PayRunsPageViewModel { SgRates = SgSampleRuns.Rates, SgAsOf = LastDayOf2026, HasPayroll = true };
        try
        {
            page.Load();

            Assert.False(page.ShowTeaser);
            Assert.Equal(3, page.PayRuns.Count);
            PayRunDisplayItem december = page.PayRuns[0];
            Assert.Equal("31-12-2026", december.PayDate);
            Assert.Equal("December 2026", december.Period);
            Assert.Equal("7", december.Employees);
            Assert.Equal("47,360.56", december.Gross);
            Assert.Equal("39,635.56", december.Net);
            Assert.Equal("Paid", december.Status);
            Assert.True(december.IsApproved);
            Assert.Equal(new[] { "31-12-2026", "30-11-2026", "30-10-2026" }, page.PayRuns.Select(r => r.PayDate));
            Assert.Equal("26,950.00", page.PayRuns[1].Gross);
            Assert.Equal("22,312.00", page.PayRuns[1].Net);

            Assert.Equal(3, page.ApprovedCount);
            Assert.Equal("S$101,260.56", page.YearToDateGross);
            Assert.Equal("S$14,238.00", page.YearToDateRemittance);
            Assert.Equal("CPF Board, MUIS", page.OwedToGovernmentFor);
            Assert.Equal("CPF and funds", page.RemittanceDue);
            Assert.Equal("14 Jan", page.DueNextFor);
            Assert.True(page.HasRemittanceOwing);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void OnceDecemberIsPaidNothingIsOwedAndTheNewYearStartsAtNothing()
    {
        using var release = SingaporeOn();
        CompanyData data = Sample();
        var paidOn = new DateTime(2027, 1, 12);
        SgRemittances.Record(data, SgAgencies.Cpf, SgSampleStaff.December, paidOn, null, 0m);
        SgRemittances.Record(data, SgAgencies.Muis, SgSampleStaff.December, paidOn, null, 0m);
        var page = new PayRunsPageViewModel { SgRates = SgSampleRuns.Rates, SgAsOf = new DateTime(2027, 1, 15), HasPayroll = true };
        try
        {
            page.Load();

            Assert.Equal(3, page.PayRuns.Count);
            Assert.Equal(0, page.ApprovedCount);
            Assert.Equal("S$0.00", page.YearToDateGross);
            Assert.Equal("S$0.00", page.YearToDateRemittance);
            Assert.Equal(string.Empty, page.OwedToGovernmentFor);
            Assert.Equal("Nothing due", page.RemittanceDue);
            Assert.Equal(string.Empty, page.DueNextFor);
            Assert.False(page.HasRemittanceOwing);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void WithoutThePayrollPlanTheTeaserShowsOctoberToDecember()
    {
        using var release = SingaporeOn();
        Sample(withRuns: false);
        var page = new PayRunsPageViewModel { SgRates = SgSampleRuns.Rates, SgAsOf = LastDayOf2026 };
        try
        {
            page.Load();

            Assert.True(page.ShowTeaser);
            Assert.Equal(new[] { "December 2026", "November 2026", "October 2026" }, page.PayRuns.Select(r => r.Period));
            Assert.Equal(new[] { "31-12-2026", "30-11-2026", "30-10-2026" }, page.PayRuns.Select(r => r.PayDate));
            Assert.All(page.PayRuns, r => Assert.Equal("Sample", r.Status));
            Assert.All(page.PayRuns, r => Assert.False(r.IsApproved));
            Assert.Equal(("47,360.56", "39,635.56"), (page.PayRuns[0].Gross, page.PayRuns[0].Net));
            Assert.Equal(("26,950.00", "22,312.00"), (page.PayRuns[2].Gross, page.PayRuns[2].Net));
            Assert.Equal(3, page.ApprovedCount);
            Assert.Equal("S$101,260.56", page.YearToDateGross);
            Assert.Equal("S$14,238.00", page.YearToDateRemittance);
            Assert.Equal("CPF Board, MUIS", page.OwedToGovernmentFor);
            Assert.Equal("CPF and funds", page.RemittanceDue);
            Assert.Equal("14 Jan", page.DueNextFor);
        }
        finally
        {
            page.Cleanup();
        }
    }
}
