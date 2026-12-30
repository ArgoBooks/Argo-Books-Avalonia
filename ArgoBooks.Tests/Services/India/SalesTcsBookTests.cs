using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Tests.Services.Tds;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>T3's TCS tab and the Form 143 file, on the scrap sale to Shivneri Scrap Traders dated 20-12-2026.</summary>
public class SalesTcsBookTests
{
    private static readonly DateTime Today = SupplierTdsBookTests.Today;

    /// <summary>The sale, with December's TCS paid on 6 January on challan 00414.</summary>
    internal static (CompanyData Data, Invoice Sale) Sample(bool paid = true, string? gstin = TcsSampleBooks.ShivneriGstin)
    {
        var data = TcsSampleBooks.Books(gstin, status: gstin == null ? GstStatus.Unregistered : GstStatus.Registered);
        var sale = TcsSampleBooks.Sale(data);
        data.Invoices.Add(sale);
        if (paid)
            SalesTcsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), Tax = sale.India!.TcsTotal, BsrCode = "0510308", ChallanNumber = "00414" });
        return (data, sale);
    }

    [Fact(DisplayName = "T3: the TCS tab lists 20-12-2026, Shivneri Scrap Traders, AAKFS2210G, scrap, 50,400.00, 1,008.00, paid 06-01-2027")]
    public void Collected_ListsTheSale()
    {
        var (data, sale) = Sample();

        var row = Assert.Single(SalesTcsBook.Collected(data, 2026, TdsQuarter.Q3));

        Assert.Equal(new DateTime(2026, 12, 20), row.Date);
        Assert.Equal("Shivneri Scrap Traders", row.Customer);
        Assert.Equal(TcsSampleBooks.ShivneriPan, row.Pan);
        Assert.Equal(TcsGoods.Scrap, row.Tcs.Goods);
        Assert.Equal(50_400m, row.Tcs.Base);
        Assert.Equal(1_008m, row.Tcs.Tcs);
        Assert.Equal(new DateTime(2027, 1, 6), row.PaidOn);
        Assert.Same(sale, row.Invoice);
        Assert.Empty(SalesTcsBook.Collected(data, 2026, TdsQuarter.Q2));
    }

    [Fact]
    public void DraftsAndCancelledSales_CollectNothing()
    {
        var (data, sale) = Sample(paid: false);
        sale.Status = Core.Enums.InvoiceStatus.Draft;
        Assert.Empty(SalesTcsBook.Collected(data, 2026, TdsQuarter.Q3));
        sale.Status = Core.Enums.InvoiceStatus.Cancelled;
        Assert.Empty(SalesTcsBook.Sales(data));
    }

    [Fact(DisplayName = "T3: December's TCS of 1,008.00 is due 07-01-2027 and paid on 06-01-2027")]
    public void Deposits_DecemberDueOnTheSeventh()
    {
        var (data, _) = Sample(paid: false);

        var december = SalesTcsBook.DepositsTab(data, 2026, new DateTime(2027, 1, 5))[0];
        Assert.Equal(new DateTime(2026, 12, 1), december.Month);
        Assert.Equal(1_008m, december.Tds);
        Assert.Equal(new DateTime(2027, 1, 7), december.Due);
        Assert.Equal(TdsDepositState.ToPay, december.State);
        Assert.Equal(TdsDepositState.Overdue, SalesTcsBook.DepositsTab(data, 2026, Today)[0].State);

        var deposit = SalesTcsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 20), PaidOn = new DateTime(2027, 1, 6), Tax = 1_008m });
        Assert.StartsWith("TCSD-", deposit.Id);
        Assert.Equal(TdsDepositState.Paid, SalesTcsBook.DepositsTab(data, 2026, Today)[0].State);
        Assert.Empty(SupplierTdsBook.DepositsTab(data, 2026, Today));

        SalesTcsBook.RemoveDeposit(data, deposit);
        Assert.Null(data.SupplierTds);
    }

    [Fact(DisplayName = "T3: Form 143 for Oct–Dec is due 31-01-2027 under rule 219 and is Ready once December is paid")]
    public void Return_DueOnTheLastDayOfJanuary()
    {
        var (data, _) = Sample();

        var quarters = SalesTcsBook.Returns(data, 2026, Today);

        Assert.Equal(new DateTime(2027, 1, 31), quarters[2].Due);
        Assert.Equal([TdsReturnState.NothingTaken, TdsReturnState.NothingTaken, TdsReturnState.Ready, TdsReturnState.Open], quarters.Select(q => q.State));
        Assert.Equal(1, quarters[2].Lines);
        Assert.Equal(1_008m, quarters[2].Tds);
        Assert.Empty(quarters[2].Problems);
    }

    [Fact(DisplayName = "T3: the Form 143 file built from the books is the writer's sample at 2%")]
    public void Build_MatchesTheWritersSample()
    {
        var (data, _) = Sample();

        var (statement, problems) = SalesTcsBook.Build(data, 2026, TdsQuarter.Q3);

        Assert.Empty(problems);
        var sample = TdsSampleCompany.Form143();
        var challan = sample.Challans[0];
        sample = sample with
        {
            ResponsiblePerson = TdsSampleCompany.Owner with { Email = TdsSampleCompany.Deductor.Email },
            Challans = [challan with { Tax = 1_008m, Deductees = [challan.Deductees[0] with { Tax = 1_008m, Rate = 2m }] }]
        };
        Assert.Equal(Text(sample), Text(statement!));
        Assert.Equal("PNED12345F_143_Q3_2026-27.txt", TdsStatementWriter.FileName(statement!));
        Assert.Empty(TdsStatementWriter.Check(statement!, TdsSampleCompany.Today));
    }

    private static string Text(TdsStatement statement) => Encoding.ASCII.GetString(TdsStatementWriter.Write(statement, TdsSampleCompany.Today));

    [Fact]
    public void BuyerWithoutAPan_IsReportedAtTheHigherRate_WithRemarkC()
    {
        var (data, _) = Sample(gstin: null);

        var (statement, problems) = SalesTcsBook.Build(data, 2026, TdsQuarter.Q3);

        var problem = Assert.Single(problems);
        Assert.Equal(TdsFilingIssue.SupplierWithoutPan, problem.Issue);
        Assert.Equal("Shivneri Scrap Traders", problem.Supplier);
        Assert.False(problem.Blocks);
        var buyer = Assert.Single(statement!.Challans.SelectMany(c => c.Deductees));
        Assert.Equal(SupplierTdsBook.NoPanText, buyer.Pan);
        Assert.Equal('C', buyer.Remark);
        Assert.Equal(5m, buyer.Rate);
        Assert.Equal(2_520m, buyer.Tax);
        Assert.Equal(TdsCollecteeCode.Individual, buyer.Collectee!.Code);
        Assert.Empty(TdsStatementWriter.Check(statement, TdsSampleCompany.Today));
    }

    [Fact]
    public void AnUnpaidMonth_StopsTheFile()
    {
        var (data, _) = Sample(paid: false);

        var (statement, problems) = SalesTcsBook.Build(data, 2026, TdsQuarter.Q3);

        Assert.Null(statement);
        Assert.Contains(problems, p => p.Issue == TdsFilingIssue.NotPaid && p.Month == new DateTime(2026, 12, 1));
        Assert.Equal(TdsReturnState.NotReady, SalesTcsBook.Return(data, 2026, TdsQuarter.Q3, Today).State);
    }

    [Fact]
    public void MarkFiled_KeepsTheToken_AndTheNextQuarterQuotesIt()
    {
        var (data, _) = Sample();

        var filed = SalesTcsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "4829 1563 0988 315");

        Assert.Equal("482915630988315", filed.Token);
        Assert.Equal(TdsReturnState.Filed, SalesTcsBook.Return(data, 2026, TdsQuarter.Q3, Today).State);
        Assert.Equal(TdsReturnState.Open, SupplierTdsBook.Return(data, 2026, TdsQuarter.Q4, Today).State);
        Assert.Null(SupplierTdsBook.Filed(data, 2026, TdsQuarter.Q3));

        data.Invoices.Add(TcsSampleBooks.Sale(data, "INV/26-27/0490", new DateTime(2027, 2, 10)));
        SalesTcsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2027, 2, 1), PaidOn = new DateTime(2027, 3, 5), Tax = 1_008m, BsrCode = "0510308", ChallanNumber = "00501" });
        Assert.Equal("482915630988315", SalesTcsBook.Build(data, 2026, TdsQuarter.Q4).Statement!.PreviousToken);

        SalesTcsBook.UnmarkFiled(data, filed);
        Assert.Equal(TdsReturnState.Ready, SalesTcsBook.Return(data, 2026, TdsQuarter.Q3, Today).State);
    }

    [Fact(DisplayName = "T3: Shivneri's Form 133 for Oct–Dec is due 15-02-2027, ready once Form 143 is filed")]
    public void Certificates_FollowTheFiledReturn()
    {
        var (data, _) = Sample();

        var certificate = Assert.Single(SalesTcsBook.Certificates(data, 2026, Today));
        Assert.Equal(TcsSampleBooks.Shivneri, certificate.CustomerId);
        Assert.Equal(new DateTime(2027, 2, 15), certificate.Due);
        Assert.Equal(1_008m, certificate.Tcs);
        Assert.Equal(TdsCertificateState.NotReady, certificate.State);

        SalesTcsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "482915630988315");
        Assert.Equal(TdsCertificateState.Ready, SalesTcsBook.Certificates(data, 2026, Today)[0].State);

        var sent = SalesTcsBook.MarkSent(data, 2026, TdsQuarter.Q3, TcsSampleBooks.Shivneri, new DateTime(2027, 2, 3));
        Assert.Equal(TdsCertificateState.Sent, SalesTcsBook.Certificates(data, 2026, Today)[0].State);
        SalesTcsBook.UnmarkSent(data, sent);
        Assert.Equal(TdsCertificateState.Ready, SalesTcsBook.Certificates(data, 2026, Today)[0].State);
    }

    [Fact]
    public void Records_CopyAndSaveTheTcsLists()
    {
        var (data, _) = Sample();
        SalesTcsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "482915630988315");
        SalesTcsBook.MarkSent(data, 2026, TdsQuarter.Q3, TcsSampleBooks.Shivneri, new DateTime(2027, 2, 3));

        var copy = data.SupplierTds!.Copy();
        copy.TcsDeposits[0].Tax = 1m;
        var json = System.Text.Json.JsonSerializer.Serialize(data.SupplierTds);
        var back = System.Text.Json.JsonSerializer.Deserialize<SupplierTdsRecords>(json)!;

        Assert.Equal(1_008m, data.SupplierTds.TcsDeposits[0].Tax);
        Assert.Single(back.TcsDeposits);
        Assert.Single(back.TcsReturns);
        Assert.Equal(TcsSampleBooks.Shivneri, Assert.Single(back.TcsCertificates).CustomerId);
    }

    [Fact(DisplayName = "T3: the due dates list December's TCS on 07-01-2027, Form 143 on 31-01-2027 and Form 133 on 15-02-2027")]
    public void DueDates_TcsRows()
    {
        var (data, _) = Sample(paid: false);

        var items = new SalesTcsDueDates().DueDates(new DueDateQuery(data, new DateTime(2026, 12, 29), new DateTime(2027, 3, 31))).ToList();

        var deposit = items.Single(i => i.Id == "tcs:deposit:2026-12");
        Assert.Equal(new DateTime(2027, 1, 7), deposit.Date);
        Assert.Equal(1_008m, deposit.Amount);
        Assert.Equal("TCS deposit: sales", deposit.What.English);
        Assert.Equal(DueDateKind.Tds, deposit.Kind);
        Assert.Equal(DueDateTask.Pay, deposit.Task);
        Assert.Null(deposit.SharedRow);
        Assert.Equal(SupplierTdsDueDates.Opens, deposit.Opens);

        var form143 = items.Single(i => i.Id == "tcs:form143:2026-Q3");
        Assert.Equal(new DateTime(2027, 1, 31), form143.Date);
        Assert.Equal("Form 143 (was 27EQ): TCS on sales", form143.What.English);
        Assert.Equal(DueDateTask.File, form143.Task);

        Assert.DoesNotContain(items, i => i.Id == "tcs:form133:2026-Q3");
        var afterQuarter = new SalesTcsDueDates().DueDates(new DueDateQuery(data, new DateTime(2027, 1, 2), new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 2, 15), afterQuarter.Single(i => i.Id == "tcs:form133:2026-Q3").Date);
        Assert.Contains(DueDatesService.Shared.Providers, p => p is SalesTcsDueDates);
    }

    [Fact]
    public void DueDates_NothingForACompanyWithoutTcs()
    {
        var data = IndiaSampleBooks.Books();

        Assert.Empty(new SalesTcsDueDates().DueDates(new DueDateQuery(data, Today, Today.AddDays(90))));
        Assert.False(SalesTcsBook.IsUsed(data));
        Assert.True(SalesTcsBook.IsUsed(TcsSampleBooks.Books()));
    }
}
