using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Renaming the expense for a South African, Singapore or Irish payroll payment, or for its interest, carries every record that points at it, so the payment still counts as paid.</summary>
public class PayrollExpenseIdCascadeTests
{
    private static CompanyData Company(out Expense payment, out Expense interest)
    {
        var data = new CompanyData();
        payment = new Expense { Id = "EXP-PAY", Total = 970m };
        interest = new Expense { Id = "EXP-INT", Total = 12m };
        data.Expenses.Add(payment);
        data.Expenses.Add(interest);
        return data;
    }

    private static PayrollPayment Payment(string agencyId) =>
        new() { Id = "PAY-1", AgencyId = agencyId, Amount = 970m, ExpenseId = "EXP-PAY", Interest = 12m, InterestExpenseId = "EXP-INT" };

    [Fact]
    public void RenamingSingaporePayments_CarriesTheRunAndThePaymentRecord()
    {
        var data = Company(out var payment, out var interest);
        data.PayRuns.Add(new PayRun { Id = "PR-0001", SgRemittanceExpenseIds = new() { ["cpf"] = "EXP-PAY", ["muis"] = "EXP-MUIS" } });
        data.SgPayrollFilings = new SgPayrollFilingRecords { Payments = [Payment("cpf")] };
        var manager = CompanyManager.CreateForTesting(data);

        manager.ChangeExpenseId(payment, "CPF-2026-12");
        manager.ChangeExpenseId(interest, "CPF-2026-12-INT");

        Assert.Equal(new Dictionary<string, string> { ["cpf"] = "CPF-2026-12", ["muis"] = "EXP-MUIS" }, data.PayRuns[0].SgRemittanceExpenseIds);
        Assert.Equal("CPF-2026-12", data.SgPayrollFilings.Payments[0].ExpenseId);
        Assert.Equal("CPF-2026-12-INT", data.SgPayrollFilings.Payments[0].InterestExpenseId);
    }

    [Fact]
    public void RenamingIrishPayments_CarriesTheRunAndThePaymentRecord()
    {
        var data = Company(out var payment, out var interest);
        data.PayRuns.Add(new PayRun { Id = "PR-0001", IeRemittanceExpenseIds = new() { ["revenue"] = "EXP-PAY", ["naersa"] = "EXP-NAERSA" } });
        data.IePayrollFilings = new IePayrollFilingRecords { Payments = [Payment("revenue")] };
        var manager = CompanyManager.CreateForTesting(data);

        manager.ChangeExpenseId(payment, "ROS-2027-01");
        manager.ChangeExpenseId(interest, "ROS-2027-01-INT");

        Assert.Equal(new Dictionary<string, string> { ["revenue"] = "ROS-2027-01", ["naersa"] = "EXP-NAERSA" }, data.PayRuns[0].IeRemittanceExpenseIds);
        Assert.Equal("ROS-2027-01", data.IePayrollFilings.Payments[0].ExpenseId);
        Assert.Equal("ROS-2027-01-INT", data.IePayrollFilings.Payments[0].InterestExpenseId);
    }

    [Fact]
    public void RenamingSouthAfricanPayments_CarriesTheRunAndThePaymentRecord()
    {
        var data = Company(out var payment, out var interest);
        data.PayRuns.Add(new PayRun { Id = "PR-0001", ZaRemittanceExpenseIds = new() { ["sars"] = "EXP-PAY", ["fund:pension"] = "EXP-FUND" } });
        data.ZaPayrollFilings = new ZaPayrollFilingRecords { Payments = [Payment("sars")] };
        var manager = CompanyManager.CreateForTesting(data);

        manager.ChangeExpenseId(payment, "EMP201-2026-12");
        manager.ChangeExpenseId(interest, "EMP201-2026-12-INT");

        Assert.Equal(new Dictionary<string, string> { ["sars"] = "EMP201-2026-12", ["fund:pension"] = "EXP-FUND" }, data.PayRuns[0].ZaRemittanceExpenseIds);
        Assert.Equal("EMP201-2026-12", data.ZaPayrollFilings.Payments[0].ExpenseId);
        Assert.Equal("EMP201-2026-12-INT", data.ZaPayrollFilings.Payments[0].InterestExpenseId);
    }
}
