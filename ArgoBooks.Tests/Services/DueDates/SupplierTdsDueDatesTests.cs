using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The monthly deposits of TDS taken from supplier bills, on the sample shop's contractor bills.</summary>
public class SupplierTdsDueDatesTests
{
    private static CompanyData Shop(params (DateTime Date, decimal Tds)[] bills)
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
                Tds = new SupplierTdsDeduction { Payment = TdsPayment.ContractWork, SectionCode = "1023", Rows = [new SupplierTdsRow { Base = tds * 100, Rate = 1m, Tds = tds }] }
            });
        }
        return data;
    }

    private static IReadOnlyList<DueDateItem> Items(CompanyData data, DateTime today) =>
        new SupplierTdsDueDates().DueDates(new DueDateQuery(data, today, today.AddDays(90))).ToList();

    [Fact]
    public void DecembersTds_IsDueOn7January_SharingTheMonthsDepositRow()
    {
        var data = Shop((new DateTime(2026, 10, 18), 450m), (new DateTime(2026, 12, 22), 630m));

        var item = Assert.Single(Items(data, new DateTime(2026, 12, 29)));

        Assert.Equal("tds:deposit:2026-12", item.Id);
        Assert.Equal(new DateTime(2027, 1, 7), item.Date);
        Assert.Equal(DueDateKind.Tds, item.Kind);
        Assert.Equal(DueDateTask.Pay, item.Task);
        Assert.Equal(630m, item.Amount);
        Assert.Equal("TDS deposit: supplier payments", item.What.English);
        Assert.Equal("December", item.For.English);
        Assert.Equal("tds-deposit:2026-12", item.SharedRow!.Key);
        Assert.Equal("TDS deposit: salaries and supplier payments", item.SharedRow.What.English);
        Assert.False(item.IsReady);
    }

    [Fact]
    public void TheMonthsBills_AddUp_AndTheDepositIsReadyOnceTheMonthEnds()
    {
        var data = Shop((new DateTime(2026, 12, 2), 300m), (new DateTime(2026, 12, 22), 630m), (new DateTime(2027, 1, 3), 100m));

        var items = Items(data, new DateTime(2027, 1, 2));

        Assert.Equal(["tds:deposit:2026-12", "tds:deposit:2027-01"], items.Select(i => i.Id));
        Assert.Equal(930m, items[0].Amount);
        Assert.True(items[0].IsReady);
        Assert.False(items[1].IsReady);
    }

    [Fact]
    public void MarchsTds_IsDueOn30April()
    {
        var data = Shop((new DateTime(2027, 3, 20), 5_500m));

        Assert.Equal(new DateTime(2027, 4, 30), Assert.Single(Items(data, new DateTime(2027, 4, 1))).Date);
    }

    [Fact]
    public void APassedDeposit_IsLeftOut_SinceNoDepositIsRecordedYet()
    {
        var data = Shop((new DateTime(2026, 10, 18), 450m));

        Assert.Empty(Items(data, new DateTime(2026, 11, 8)));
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
    }
}
