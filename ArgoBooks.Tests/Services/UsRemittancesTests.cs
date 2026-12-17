using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class UsRemittancesTests
{
    private static UsTaxLine Tax(string code, string agencyId, string agencyName, decimal employee, decimal employer) => new()
    {
        Code = code, Name = code, AgencyId = agencyId, AgencyName = agencyName, Employee = employee, Employer = employer,
    };

    private static PayRun Run(string id, DateTime payDate, params UsTaxLine[] taxes) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = PayRunStatus.Approved,
        Lines = [new PayRunLine { EmployeeId = "E1", Us = new UsPayLine { Taxes = [.. taxes] } }],
    };

    private static CompanyData TwoRuns()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", new DateTime(2027, 3, 5),
            Tax("federal", "irs", "IRS", 100m, 0m), Tax("medicare", "irs", "IRS", 10m, 10m), Tax("state:PA", "state:PA", "Pennsylvania", 30m, 0m)));
        data.PayRuns.Add(Run("PR-2", new DateTime(2027, 3, 19),
            Tax("federal", "irs", "IRS", 120m, 0m), Tax("state:PA", "state:PA", "Pennsylvania", 40m, 0m)));
        return data;
    }

    [Fact]
    public void OwedGroupsByAgency()
    {
        var owed = UsRemittances.Owed(TwoRuns(), new DateTime(2027, 4, 1));

        Assert.Equal(2, owed.Count);
        var irs = Assert.Single(owed, o => o.AgencyId == "irs");
        Assert.Equal(240m, irs.Amount);
        Assert.Equal(2, irs.Runs.Count);
        Assert.Equal(70m, Assert.Single(owed, o => o.AgencyId == "state:PA").Amount);
    }

    [Fact]
    public void SemiweeklyThursdayDueNextWednesday()
    {
        var setup = new UsPayrollSetup { IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly };

        Assert.Equal(new DateTime(2027, 3, 10), UsRemittances.DueDate("irs", new DateTime(2027, 3, 4), setup));
        Assert.Equal(new DateTime(2027, 3, 12), UsRemittances.DueDate("irs", new DateTime(2027, 3, 9), setup));
    }

    [Fact]
    public void RecordClearsAgency()
    {
        var data = TwoRuns();
        var asOf = new DateTime(2027, 4, 1);
        var irs = UsRemittances.Owed(data, asOf).Single(o => o.AgencyId == "irs");

        var expense = UsRemittances.Record(data, irs, asOf);

        Assert.Equal("Payroll remittance - IRS", expense.Description);
        Assert.Equal(240m, expense.Total);
        Assert.DoesNotContain(UsRemittances.Owed(data, asOf), o => o.AgencyId == "irs");
        Assert.Contains(UsRemittances.Owed(data, asOf), o => o.AgencyId == "state:PA");
        Assert.All(data.PayRuns, r => Assert.Equal(expense.Id, r.UsRemittanceExpenseIds!["irs"]));
    }

    [Fact]
    public void FutaIsItsOwnRowDueAfterTheQuarter()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Run("PR-1", new DateTime(2027, 5, 7),
            Tax("federal", "irs", "IRS", 50m, 0m), Tax("futa", "irs", "IRS", 0m, 6m)));

        var owed = UsRemittances.Owed(data, new DateTime(2027, 6, 1));

        Assert.Equal(6m, owed.Single(o => o.AgencyId == "irs-futa").Amount);
        Assert.Equal("IRS (FUTA)", owed.Single(o => o.AgencyId == "irs-futa").AgencyName);
        Assert.Equal(new DateTime(2027, 7, 31), owed.Single(o => o.AgencyId == "irs-futa").DueDate);
        Assert.Equal(50m, owed.Single(o => o.AgencyId == "irs").Amount);
    }

    [Fact]
    public void VoidedRunsReversalsAndFutureRunsAreLeftOut()
    {
        var data = new CompanyData();
        var voided = Run("PR-1", new DateTime(2027, 3, 5), Tax("federal", "irs", "IRS", 100m, 0m));
        voided.Status = PayRunStatus.Void;
        var reversal = Run("PR-2", new DateTime(2027, 3, 6), Tax("federal", "irs", "IRS", -100m, 0m));
        reversal.VoidsPayRunId = "PR-1";
        data.PayRuns.Add(voided);
        data.PayRuns.Add(reversal);
        data.PayRuns.Add(Run("PR-3", new DateTime(2027, 9, 1), Tax("federal", "irs", "IRS", 5m, 0m)));

        Assert.Empty(UsRemittances.Owed(data, new DateTime(2027, 4, 1)));
    }

    [Fact]
    public void QuarterlyStateAndUnemploymentDueAfterTheQuarter()
    {
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "PA", DepositFrequency = UsDepositFrequency.Quarterly }] };
        var payDate = new DateTime(2027, 5, 7);

        Assert.Equal(new DateTime(2027, 7, 31), UsRemittances.DueDate("state:PA", payDate, setup));
        Assert.Equal(new DateTime(2027, 7, 31), UsRemittances.DueDate("sui:PA", payDate, null));
        Assert.Equal(new DateTime(2027, 6, 15), UsRemittances.DueDate("state:PA", payDate, null));
        Assert.Equal(new DateTime(2028, 1, 31), UsRemittances.DueDate("irs", payDate, new UsPayrollSetup { FilesForm944 = true }));
    }
}
