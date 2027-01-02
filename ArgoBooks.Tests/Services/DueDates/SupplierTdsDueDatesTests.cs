using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The deposits, statements and certificates for TDS taken from supplier bills, on the sample shop's contractor bills.</summary>
public class SupplierTdsDueDatesTests
{
    private static CompanyData Shop(params (DateTime Date, decimal Tds)[] bills) => Shop(false, bills);

    private static CompanyData Shop(bool form141, params (DateTime Date, decimal Tds)[] bills)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        var n = 0;
        foreach (var (date, tds) in bills)
        {
            data.Expenses.Add(new Expense
            {
                Id = $"PUR-{++n:000}",
                Date = date,
                SupplierId = "SUP-006",
                Total = 1m,
                Tds = new SupplierTdsDeduction { Payment = TdsPayment.ContractWork, SectionCode = form141 ? "" : "1023", Form141 = form141, Rows = tds > 0 ? [new SupplierTdsRow { Base = tds * 100, Rate = 1m, Tds = tds }] : [] }
            });
        }
        return data;
    }

    private static IReadOnlyList<DueDateItem> Items(CompanyData data, DateTime today) =>
        new SupplierTdsDueDates().DueDates(new DueDateQuery(data, today, today.AddDays(90))).ToList();

    private static IReadOnlyList<DueDateItem> Deposits(CompanyData data, DateTime today) =>
        Items(data, today).Where(i => i.Id.StartsWith("tds:deposit:")).ToList();

    [Fact]
    public void DecembersTds_IsDueOn7January_SharingTheMonthsDepositRow()
    {
        var data = Shop((new DateTime(2026, 10, 18), 450m), (new DateTime(2026, 12, 22), 630m));

        var item = Items(data, new DateTime(2026, 12, 29)).Single(i => i.Id == "tds:deposit:2026-12");

        Assert.Equal(new DateTime(2027, 1, 7), item.Date);
        Assert.Equal(DueDateKind.Tds, item.Kind);
        Assert.Equal(DueDateTask.Pay, item.Task);
        Assert.Equal(630m, item.Amount);
        Assert.Equal("TDS deposit: supplier payments", item.What.English);
        Assert.Equal("December", item.For.English);
        Assert.Equal("tds-deposit:2026-12", item.SharedRow!.Key);
        Assert.Equal("TDS deposit: salaries and supplier payments", item.SharedRow.What.English);
        Assert.Equal(SupplierTdsDueDates.Opens, item.Opens);
        Assert.False(item.IsReady);
        Assert.Null(item.DoneOn);
    }

    [Fact]
    public void TheMonthsBills_AddUp_AndTheDepositIsReadyOnceTheMonthEnds()
    {
        var data = Shop((new DateTime(2026, 12, 2), 300m), (new DateTime(2026, 12, 22), 630m), (new DateTime(2027, 1, 3), 100m));

        var items = Deposits(data, new DateTime(2027, 1, 2));

        Assert.Equal(["tds:deposit:2026-12", "tds:deposit:2027-01"], items.Select(i => i.Id));
        Assert.Equal(930m, items[0].Amount);
        Assert.True(items[0].IsReady);
        Assert.False(items[1].IsReady);
    }

    [Fact]
    public void MarchsTds_IsDueOn30April()
    {
        var data = Shop((new DateTime(2027, 3, 20), 5_500m));

        Assert.Equal(new DateTime(2027, 4, 30), Assert.Single(Deposits(data, new DateTime(2027, 4, 1))).Date);
    }

    [Fact]
    public void AnUnpaidDeposit_StaysListedAfterItsDay_AndARecordedOneIsDone()
    {
        var data = Shop((new DateTime(2026, 10, 18), 450m));

        var overdue = Assert.Single(Deposits(data, new DateTime(2026, 11, 8)));
        Assert.Equal(new DateTime(2026, 11, 7), overdue.Date);
        Assert.Null(overdue.DoneOn);
        Assert.Equal(DueDateStatus.Overdue, Assert.Single(new DueDatesService(new SupplierTdsDueDates()).Between(data, new DateTime(2026, 11, 8), new DateTime(2026, 11, 30))).Status);

        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 450m, BsrCode = "0510308", ChallanNumber = "00287" });

        Assert.Equal(new DateTime(2026, 11, 6), Assert.Single(Deposits(data, new DateTime(2026, 11, 2))).DoneOn);
        Assert.Empty(new DueDatesService(new SupplierTdsDueDates()).Between(data, new DateTime(2026, 11, 8), new DateTime(2026, 11, 30)));
    }

    [Fact]
    public void APartPayment_LeavesTheDepositToDo()
    {
        var data = Shop((new DateTime(2026, 12, 22), 630m));
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), Tax = 600m });

        Assert.Null(Assert.Single(Deposits(data, new DateTime(2027, 1, 6))).DoneOn);
    }

    [Fact]
    public void TheQuartersStatement_IsDueOn31January_AndItsCertificatesOn15February()
    {
        var data = Shop((new DateTime(2026, 10, 18), 450m), (new DateTime(2026, 12, 22), 630m));

        var items = Items(data, new DateTime(2027, 1, 2));
        var statement = items.Single(i => i.Id == "tds:form140:2026-Q3");
        var certificates = items.Single(i => i.Id == "tds:form131:2026-Q3");

        Assert.Equal(new DateTime(2027, 1, 31), statement.Date);
        Assert.Equal(DueDateTask.File, statement.Task);
        Assert.Equal("Form 140 (was 26Q): TDS on supplier payments", statement.What.English);
        Assert.Equal("Oct–Dec", statement.For.English);
        Assert.Null(statement.Amount);
        Assert.Null(statement.SharedRow);
        Assert.Equal(SupplierTdsDueDates.Opens, statement.Opens);
        Assert.Null(statement.DoneOn);
        Assert.Equal(new DateTime(2027, 2, 15), certificates.Date);
        Assert.Equal("Form 131: TDS certificates to suppliers", certificates.What.English);
        Assert.False(certificates.IsReady);

        SupplierTdsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "123456789012345");
        items = Items(data, new DateTime(2027, 1, 2));
        Assert.Equal(new DateTime(2027, 1, 20), items.Single(i => i.Id == "tds:form140:2026-Q3").DoneOn);
        Assert.True(items.Single(i => i.Id == "tds:form131:2026-Q3").IsReady);

        SupplierTdsBook.MarkSent(data, 2026, TdsQuarter.Q3, "SUP-006", new DateTime(2027, 1, 25));
        Assert.Equal(new DateTime(2027, 1, 25), Items(data, new DateTime(2027, 1, 2)).Single(i => i.Id == "tds:form131:2026-Q3").DoneOn);
    }

    [Fact]
    public void JanuaryToMarchsStatement_IsDueOn31May()
    {
        var data = Shop((new DateTime(2027, 2, 10), 200m));

        Assert.Equal(new DateTime(2027, 5, 31), Items(data, new DateTime(2027, 4, 2)).Single(i => i.Id == "tds:form140:2026-Q4").Date);
    }

    [Fact]
    public void AQuarterStillUnderway_HasItsStatementButNoCertificatesYet()
    {
        var data = Shop((new DateTime(2026, 12, 22), 630m));

        var items = Items(data, new DateTime(2026, 12, 29));

        Assert.False(items.Single(i => i.Id == "tds:form140:2026-Q3").IsReady);
        Assert.DoesNotContain(items, i => i.Id.StartsWith("tds:form131:"));
    }

    [Fact]
    public void APayerWithoutATan_PaysEachSuppliersTdsWithForm141_ThirtyDaysAfterTheMonth()
    {
        var data = Shop(true, (new DateTime(2026, 11, 20), 50_000m));
        data.Suppliers.Add(new ArgoBooks.Core.Models.Entities.Supplier { Id = "SUP-006", Name = "Shree Ganesh Fabricators" });

        var item = Assert.Single(Items(data, new DateTime(2026, 12, 29)));

        Assert.Equal("tds:form141:2026-11:SUP-006", item.Id);
        Assert.Equal(new DateTime(2026, 12, 30), item.Date);
        Assert.Equal("Form 141: TDS on {0}", item.What.English);
        Assert.Equal("Shree Ganesh Fabricators", Assert.Single(item.What.Args));
        Assert.Equal(50_000m, item.Amount);
        Assert.Null(item.SharedRow);
    }

    [Fact]
    public void BillsUnderTheLimit_OrOutsideIndia_HaveNoDeposit()
    {
        var under = Shop((new DateTime(2026, 11, 25), 0m));
        var canada = Shop((new DateTime(2026, 12, 22), 630m));
        canada.Settings.Company.Country = "Canada";

        Assert.Empty(Items(under, new DateTime(2026, 11, 30)));
        Assert.Empty(Items(canada, new DateTime(2026, 12, 29)));
    }

    [Fact]
    public void SalaryAndSupplierTds_ShowAsOneRow_InTheSharedList()
    {
        var data = Shop((new DateTime(2027, 1, 12), 100m));
        var salary = new FixedProvider(new DueDateItem
        {
            Id = "payroll:tds:2027-01",
            Date = new DateTime(2027, 2, 7),
            Kind = DueDateKind.Payroll,
            What = new DueText("TDS deposit: salaries"),
            For = DueText.Month(new DateTime(2027, 1, 1)),
            Amount = 8_125m,
            SharedRow = SupplierTdsDueDates.Deposit(new DateTime(2027, 1, 1))
        });

        var row = Assert.Single(new DueDatesService(salary, new SupplierTdsDueDates()).Between(data, new DateTime(2027, 1, 15), new DateTime(2027, 3, 1)));

        Assert.Equal("tds-deposit:2027-01", row.Id);
        Assert.Equal("TDS deposit: salaries and supplier payments", row.What.English);
        Assert.Equal(8_225m, row.Amount);
    }

    [Fact]
    public void TheSharedList_IncludesSupplierTds()
    {
        Assert.Contains(DueDatesService.Shared.Providers, p => p is SupplierTdsDueDates);
    }

    private sealed class FixedProvider(params DueDateItem[] items) : IDueDateProvider
    {
        public string Id => "fixed";

        public IEnumerable<DueDateItem> DueDates(DueDateQuery query) => items;

        public IEnumerable<DueDateKind> KindsFor(CompanyData data) => items.Select(i => i.Kind);
    }
}
