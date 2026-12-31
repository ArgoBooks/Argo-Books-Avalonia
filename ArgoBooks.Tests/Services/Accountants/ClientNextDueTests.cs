using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.DueDates;
using Xunit;

namespace ArgoBooks.Tests.Services.Accountants;

/// <summary>The next due date the client list shows for a client, taken from the due dates the app already tracks.</summary>
public class ClientNextDueTests
{
    private static readonly DueDatesService NoDueDates = new();
    private static readonly SalesTaxRulesService Rules = SalesTaxRulesService.BuiltInOnly();
    private static readonly DateTime PayDate = new(2024, 6, 14);

    // A Texas shop that sells with tax in February and buys with tax in March, so the first quarter owes 8.
    private static CompanyData TexasShop(decimal saleTax = 13m, decimal purchaseTax = 5m)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "Texas";
        data.Settings.Company.SalesTaxFrequency = SalesTaxFrequency.Quarterly;
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-1", Date = new DateTime(2024, 2, 10), OriginalCurrency = "USD",
            Amount = 100m, TaxAmount = saleTax, Total = 100m + saleTax, TotalUSD = 100m + saleTax, PaymentStatus = RevenuePaymentStatus.Paid,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 100m }]
        });
        data.Expenses.Add(new Expense
        {
            Id = "PUR-1", Date = new DateTime(2024, 3, 5), OriginalCurrency = "USD",
            Amount = 50m, TaxAmount = purchaseTax, Total = 50m + purchaseTax, TotalUSD = 50m + purchaseTax,
            LineItems = [new LineItem { Description = "Paper", Quantity = 1, UnitPrice = 50m }]
        });
        return data;
    }

    // One approved Ontario pay run, with its CRA remittance still to pay.
    private static CompanyData PaidRun()
    {
        var data = new CompanyData();
        var wages = new Expense
        {
            Id = "EXP-W", Date = PayDate, Description = "Wages", OriginalCurrency = "USD", Total = 814m, Amount = 814m,
            LineItems = [new LineItem { Description = "Wages", Quantity = 1, UnitPrice = 814m }]
        };
        data.Expenses.Add(wages);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = PayDate, Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeName = "Pat", Province = "ON", GrossPay = 1000m, CppEmployee = 50m, CppEmployer = 50m,
                    EiEmployee = 16m, EiEmployer = 22.4m, FederalTax = 80m, ProvincialTax = 40m, NetPay = 814m,
                    ExpenseId = wages.Id
                }
            ]
        });
        return data;
    }

    private static DueDatesService OneDueDate(DateTime date, DateTime? doneOn = null) => new(new S23DueDates.Provider("test",
        S23DueDates.Item("test:return", date, DueDateKind.Gst, new DueText("GSTR-1"), DueText.Month(date), task: DueDateTask.File, doneOn: doneOn)));

    [Fact]
    public void NothingTracked_HasNoNextDue()
    {
        Assert.Null(ClientNextDue.For(new CompanyData(), new DateTime(2024, 6, 20), NoDueDates, Rules));
    }

    [Fact]
    public void DueDatesList_GivesItsEarliestDateNotYetDone()
    {
        var due = ClientNextDue.For(new CompanyData(), S23DueDates.Today, S23DueDates.Service(), Rules);

        Assert.NotNull(due);
        Assert.Equal(new DateTime(2027, 1, 15), due.Date);
        Assert.Equal("PF (EPFO): upload ECR and pay", due.What.English);
    }

    [Fact]
    public void DueDatesList_SkipsWhatIsAlreadyDone()
    {
        var today = new DateTime(2027, 1, 15);

        Assert.Null(ClientNextDue.For(new CompanyData(), today, OneDueDate(new DateTime(2027, 1, 20), doneOn: today), Rules));
    }

    [Fact]
    public void SalesTax_AnEndedQuarterThatOwes_IsDueBeforeTheQuarterRunningNow()
    {
        var due = ClientNextDue.For(TexasShop(), new DateTime(2024, 4, 10), NoDueDates, Rules);

        Assert.NotNull(due);
        Assert.Equal(new DateTime(2024, 4, 20), due.Date);
        Assert.Equal("Sales tax return", due.What.English);
        Assert.Equal("Q1 2024", Assert.Single(due.For.Args));
    }

    [Fact]
    public void SalesTax_AFiledQuarter_LeavesTheQuarterRunningNow()
    {
        var data = TexasShop();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly,
            PeriodStart = new DateTime(2024, 1, 1), PeriodEnd = new DateTime(2024, 3, 31), DueDate = new DateTime(2024, 4, 20),
            PaidDate = new DateTime(2024, 4, 5), Currency = "USD", Collected = 13m, ClaimedBack = 5m
        });

        var due = ClientNextDue.For(data, new DateTime(2024, 4, 10), NoDueDates, Rules);

        Assert.NotNull(due);
        Assert.Equal("Q2 2024", Assert.Single(due.For.Args));
        Assert.True(due.Date > new DateTime(2024, 6, 30));
    }

    [Fact]
    public void SalesTax_AnEndedQuarterThatOwesNothing_IsSkipped()
    {
        var due = ClientNextDue.For(TexasShop(saleTax: 0m, purchaseTax: 0m), new DateTime(2024, 4, 10), NoDueDates, Rules);

        Assert.NotNull(due);
        Assert.Equal("Q2 2024", Assert.Single(due.For.Args));
    }

    [Fact]
    public void SalesTax_ABusinessThatDoesNotCollectIt_HasNoReturn()
    {
        var data = TexasShop();
        data.Settings.Company.SalesTaxFrequency = null;

        Assert.Null(ClientNextDue.For(data, new DateTime(2024, 4, 10), NoDueDates, Rules));
    }

    [Fact]
    public void Payroll_AnUnpaidCraRemittance_IsDueOnItsRemittanceDate()
    {
        var data = PaidRun();

        var due = ClientNextDue.For(data, new DateTime(2024, 6, 20), NoDueDates, Rules);

        Assert.NotNull(due);
        Assert.Equal(PayrollService.RemittanceDueFor(PayDate, data.Settings.Company.RemitterType), due.Date);
        Assert.Equal("Payroll remittance", due.What.English);
        Assert.Equal("June", due.For.English);
    }

    [Fact]
    public void Payroll_ARecordedRemittance_IsNoLongerDue()
    {
        var data = PaidRun();
        PayrollBooks.RecordRemittance(data, new DateTime(2024, 6, 30));

        Assert.Null(ClientNextDue.For(data, new DateTime(2024, 7, 1), NoDueDates, Rules));
    }

    [Theory]
    [InlineData("2024-07-01", "GSTR-1")]
    [InlineData("2024-08-01", "Payroll remittance")]
    public void TheEarliestOfEverySource_IsShown(string listedDate, string expected)
    {
        var due = ClientNextDue.For(PaidRun(), new DateTime(2024, 6, 20), OneDueDate(DateTime.Parse(listedDate)), Rules);

        Assert.NotNull(due);
        Assert.Equal(expected, due.What.English);
    }
}
