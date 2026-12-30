using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Tests.Services.Tds;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The TDS window's tabs and the Form 140 file, on the design's sample shop and its contractor Shree Ganesh Interiors.</summary>
public class SupplierTdsBookTests
{
    private const string Ganesh = "SUP-006";
    internal static readonly DateTime Today = new(2027, 1, 15);
    private int _next;

    private static CompanyData Deshmukh()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Deshmukh Home Furnishings";
        company.Country = "India";
        company.Address = "Shop 4, Prabhat Road, Erandwane";
        company.City = "Pune";
        company.ProvinceState = "MH";
        company.PostalCode = "411004";
        company.Email = "deshmukhhome@gmail.com";
        company.Phone = "+91 98220 41876";
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = 2_40_00_000m };
        company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "in", Country = "IN", AgencyId = IndiaCompany.GstAgencyId, Number = "27AKXPD4821M1ZM", YearStartMonth = 4, IsHome = true,
            India = new GstRegistrationDetails { LegalName = "Anil Deshmukh" }
        });
        return data;
    }

    private static void AddGanesh(CompanyData data, string? pan = "AWZPS7711K")
    {
        data.Suppliers.Add(new Supplier
        {
            Id = Ganesh,
            Name = "Shree Ganesh Interiors",
            India = new SupplierIndia { Pan = pan, DeductTds = true, TdsPayment = TdsPayment.ContractWork }
        });
        data.InvalidateLookupCaches();
    }

    private Expense Enter(CompanyData data, DateTime date, decimal amount, string supplierId = Ganesh)
    {
        _next++;
        var expense = new Expense
        {
            Id = $"PUR-{_next:000}", Date = date, SupplierId = supplierId, Amount = amount, Total = amount, OriginalCurrency = "INR", CreatedAt = date.AddHours(_next)
        };
        expense.Tds = SupplierTds.DeductionFor(data, expense);
        data.Expenses.Add(expense);
        return expense;
    }

    /// <summary>Section 3's three bills, with October's and December's TDS paid on the challans the design shows.</summary>
    internal CompanyData Sample(bool paid = true, string? pan = "AWZPS7711K")
    {
        var data = Deshmukh();
        AddGanesh(data, pan);
        Enter(data, new DateTime(2026, 10, 18), 45_000m);
        Enter(data, new DateTime(2026, 11, 25), 25_000m);
        Enter(data, new DateTime(2026, 12, 22), 38_000m);
        if (paid)
        {
            SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 450m, BsrCode = "0510308", ChallanNumber = "00287" });
            SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), Tax = 630m, BsrCode = "0510308", ChallanNumber = "00413" });
        }
        return data;
    }

    [Fact(DisplayName = "Deducted, Oct–Dec: 450.00, 0.00 with ₹250 taken on 22-12, and 630.00, totalling 1,08,000.00 billed and 1,080.00 TDS")]
    public void Deducted()
    {
        var rows = SupplierTdsBook.Deducted(Sample(), 2026, TdsQuarter.Q3);

        Assert.Equal([new DateTime(2026, 10, 18), new DateTime(2026, 11, 25), new DateTime(2026, 12, 22)], rows.Select(r => r.Date));
        Assert.All(rows, r => Assert.Equal("Shree Ganesh Interiors", r.Supplier));
        Assert.All(rows, r => Assert.Equal("AWZPS7711K", r.Pan));
        Assert.All(rows, r => Assert.Equal(1m, r.Rate));
        Assert.Equal([45_000m, 25_000m, 38_000m], rows.Select(r => r.Base));
        Assert.Equal([450m, 0m, 630m], rows.Select(r => r.Tds));
        Assert.Equal([new DateTime(2026, 11, 6), (DateTime?)null, new DateTime(2027, 1, 6)], rows.Select(r => r.PaidOn));
        Assert.Equal(250m, rows[1].TakenLater);
        Assert.Equal(new DateTime(2026, 12, 22), rows[1].LaterBillDate);
        Assert.Equal(1_08_000m, rows.Sum(r => r.Base));
        Assert.Equal(1_080m, rows.Sum(r => r.Tds));
    }

    [Fact(DisplayName = "Deposits: December 630.00 due 07-01-2027 paid 06-01-2027 on challan 00413, November nothing taken, October 450.00 paid 06-11-2026 on challan 00287")]
    public void Deposits()
    {
        var rows = SupplierTdsBook.DepositsTab(Sample(), 2026, Today);

        Assert.Equal([new DateTime(2026, 12, 1), new DateTime(2026, 11, 1), new DateTime(2026, 10, 1)], rows.Select(r => r.Month));
        Assert.Equal([630m, 0m, 450m], rows.Select(r => r.Tds));
        Assert.Equal([new DateTime(2027, 1, 7), (DateTime?)null, new DateTime(2026, 11, 7)], rows.Select(r => r.Due));
        Assert.Equal([new DateTime(2027, 1, 6), (DateTime?)null, new DateTime(2026, 11, 6)], rows.Select(r => r.PaidOn));
        Assert.Equal([TdsDepositState.Paid, TdsDepositState.NothingTaken, TdsDepositState.Paid], rows.Select(r => r.State));
        Assert.Equal("00413", Assert.Single(rows[0].Deposits).ChallanNumber);
        Assert.Equal("0510308", rows[2].Deposits[0].BsrCode);
    }

    [Fact]
    public void ADepositNotYetPaid_IsDueThenOverdue_AndOnePaidAfterItsDayIsLate()
    {
        var data = Sample(paid: false);

        Assert.Equal(TdsDepositState.ToPay, SupplierTdsBook.DepositsTab(data, 2026, new DateTime(2027, 1, 5))[0].State);
        Assert.Equal(TdsDepositState.Overdue, SupplierTdsBook.DepositsTab(data, 2026, Today)[0].State);

        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 9), Tax = 600m });
        Assert.Equal(TdsDepositState.Short, SupplierTdsBook.DepositsTab(data, 2026, Today)[0].State);

        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 10), Tax = 30m });
        var december = SupplierTdsBook.DepositsTab(data, 2026, Today)[0];
        Assert.Equal(TdsDepositState.PaidLate, december.State);
        Assert.Equal(630m, december.Paid);
        Assert.Equal(new DateTime(2027, 1, 10), december.PaidOn);
    }

    [Fact]
    public void RemovingTheOnlyDeposit_LeavesNoRecordsBehind()
    {
        var data = Deshmukh();
        var deposit = SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 18), PaidOn = new DateTime(2026, 11, 6), Tax = 450m });

        Assert.Equal(new DateTime(2026, 10, 1), deposit.Month);
        Assert.StartsWith("TDSD-", deposit.Id);

        SupplierTdsBook.RemoveDeposit(data, deposit);
        Assert.Null(data.SupplierTds);
    }

    [Fact(DisplayName = "Quarterly returns: Apr–Jun and Jul–Sep took nothing, Oct–Dec is due 31-01-2027 with 3 payments of 1,080.00 and Ready, Jan–Mar is due 31-05-2027 and Open")]
    public void QuarterlyReturns()
    {
        var quarters = SupplierTdsBook.Returns(Sample(), 2026, Today);

        Assert.Equal([new DateTime(2026, 7, 31), new DateTime(2026, 10, 31), new DateTime(2027, 1, 31), new DateTime(2027, 5, 31)], quarters.Select(q => q.Due));
        Assert.Equal([TdsReturnState.NothingTaken, TdsReturnState.NothingTaken, TdsReturnState.Ready, TdsReturnState.Open], quarters.Select(q => q.State));
        Assert.Equal(3, quarters[2].Lines);
        Assert.Equal(1_080m, quarters[2].Tds);
        Assert.Empty(quarters[2].Problems);
        Assert.False(quarters[2].IsLate);
    }

    [Fact(DisplayName = "The Oct–Dec statement built from the books is the Form 140 file the writer's own sample makes")]
    public void Build_MatchesTheWritersSample()
    {
        var (statement, problems) = SupplierTdsBook.Build(Sample(), 2026, TdsQuarter.Q3);

        Assert.Empty(problems);
        var sample = TdsSampleCompany.Form140() with { ResponsiblePerson = TdsSampleCompany.Owner with { Email = TdsSampleCompany.Deductor.Email } };
        Assert.Equal(Text(sample), Text(statement!));
        Assert.Equal("PNED12345F_140_Q3_2026-27.txt", TdsStatementWriter.FileName(statement!));
    }

    private static string Text(TdsStatement statement) => Encoding.ASCII.GetString(TdsStatementWriter.Write(statement, TdsSampleCompany.Today));

    [Fact]
    public void AnUnpaidMonth_OrAChallanWithoutItsBsrCode_StopsTheFile()
    {
        var unpaid = Sample(paid: false);
        SupplierTdsBook.AddDeposit(unpaid, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 450m, ChallanNumber = "00287" });

        var quarter = SupplierTdsBook.Return(unpaid, 2026, TdsQuarter.Q3, Today);

        Assert.Equal(TdsReturnState.NotReady, quarter.State);
        Assert.Contains(new TdsFilingProblem(TdsFilingIssue.NotPaid, Month: new DateTime(2026, 12, 1)), quarter.Problems);
        Assert.Contains(new TdsFilingProblem(TdsFilingIssue.NoBsrCode, Month: new DateTime(2026, 10, 1)), quarter.Problems);
        Assert.Null(SupplierTdsBook.Build(unpaid, 2026, TdsQuarter.Q3).Statement);
    }

    [Fact]
    public void WithoutATan_OrSomeoneToNameAsResponsible_TheFileCantBeMade()
    {
        var data = Sample();
        data.Settings.Company.India!.Tan = null;
        data.Settings.Company.BusinessType = CompanyInfo.Partnership;

        var problems = SupplierTdsBook.Return(data, 2026, TdsQuarter.Q3, Today).Problems.Select(p => p.Issue);

        Assert.Equal([TdsFilingIssue.NoTan, TdsFilingIssue.NoResponsiblePerson], problems);

        data.Settings.Company.India.Tan = "PNED12345F";
        data.Settings.Company.India.TdsResponsible = new TdsResponsibleDetails { Name = "Anil Deshmukh", Designation = "Partner", Pan = "AKXPD4821M" };
        var (statement, _) = SupplierTdsBook.Build(data, 2026, TdsQuarter.Q3);
        Assert.Equal("Partner", statement!.ResponsiblePerson.Designation);
        Assert.Equal(TdsDeductorType.Firm, statement.Deductor.Type);
    }

    [Fact]
    public void ASoleProprietor_IsResponsibleThemselves_UnderTheNameOnTheirGstRegistration()
    {
        var responsible = SupplierTdsBook.Responsible(Deshmukh())!;

        Assert.Equal("Anil Deshmukh", responsible.Name);
        Assert.Equal("Proprietor", responsible.Designation);
        Assert.Equal("AKXPD4821M", responsible.Pan);
    }

    [Fact]
    public void ASupplierWithoutAPan_IsWorthKnowing_AndTheFileMarksTheirTdsAsTakenAtTheHigherRate()
    {
        var data = Deshmukh();
        AddGanesh(data, pan: null);
        Enter(data, new DateTime(2026, 10, 18), 45_000m);
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 9_000m, BsrCode = "0510308", ChallanNumber = "00287" });

        var quarter = SupplierTdsBook.Return(data, 2026, TdsQuarter.Q3, Today);
        var deductee = SupplierTdsBook.Build(data, 2026, TdsQuarter.Q3).Statement!.Challans[0].Deductees[0];

        Assert.Equal(TdsReturnState.Ready, quarter.State);
        Assert.Equal([new TdsFilingProblem(TdsFilingIssue.SupplierWithoutPan, "Shree Ganesh Interiors")], quarter.Problems);
        Assert.Equal(SupplierTdsBook.NoPanText, deductee.Pan);
        Assert.Equal('C', deductee.Remark);
        Assert.Equal(20m, deductee.Rate);
        Assert.Equal(9_000m, deductee.Tax);
    }

    [Fact]
    public void ASupplierWhosePanIsRemovedAfterTheirTdsAtTheUsualRate_StopsTheFile_RatherThanReportingTheHigherRate()
    {
        var data = Sample();
        data.GetSupplier(Ganesh)!.India!.Pan = null;

        var (statement, problems) = SupplierTdsBook.Build(data, 2026, TdsQuarter.Q3);

        Assert.Null(statement);
        Assert.Contains(new TdsFilingProblem(TdsFilingIssue.SupplierPanMissing, "Shree Ganesh Interiors"), problems);
        Assert.DoesNotContain(problems, p => p.Issue == TdsFilingIssue.SupplierWithoutPan);
        Assert.Equal(TdsReturnState.NotReady, SupplierTdsBook.Return(data, 2026, TdsQuarter.Q3, Today).State);
    }

    [Fact]
    public void AMonthPaidOnOneChallanPerKindOfPayment_PutsEachKindOnItsOwnChallan()
    {
        var data = Sample(paid: false);
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-020", Name = "Kale Associates",
            India = new SupplierIndia { Pan = "AAFFK5521Q", DeductTds = true, TdsPayment = TdsPayment.ProfessionalFees }
        });
        data.InvalidateLookupCaches();
        Enter(data, new DateTime(2026, 12, 28), 60_000m, "SUP-020");
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 450m, BsrCode = "0510308", ChallanNumber = "00287" });
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 5), Tax = 6_000m, BsrCode = "0510308", ChallanNumber = "00412" });
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), Tax = 630m, BsrCode = "0510308", ChallanNumber = "00413" });

        var (statement, problems) = SupplierTdsBook.Build(data, 2026, TdsQuarter.Q3);

        Assert.Empty(TdsStatementWriter.Check(statement!, TdsSampleCompany.Today));
        var december = statement!.Challans.Where(c => c.SerialNumber is "00412" or "00413").ToList();
        Assert.Equal([["1027"], ["1023", "1023"]], december.Select(c => c.Deductees.Select(d => d.SectionCode).ToList()));
        Assert.Equal([250m, 380m], december[1].Deductees.Select(d => d.Tax));
        Assert.DoesNotContain(problems, p => p.Blocks);
    }

    [Fact]
    public void RenamingASupplier_KeepsTheirCertificatesSent_AndTheirForm141Payments()
    {
        var data = Sample();
        SupplierTdsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "123456789012345");
        SupplierTdsBook.MarkSent(data, 2026, TdsQuarter.Q3, Ganesh, new DateTime(2027, 2, 1));
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 9, 1), PaidOn = new DateTime(2026, 10, 20), Tax = 1_000m, Form141Supplier = Ganesh });

        ArgoBooks.Core.Services.CompanyManager.CreateForTesting(data).ChangeSupplierId(data.GetSupplier(Ganesh)!, "SUP-900");

        Assert.Equal(TdsCertificateState.Sent, Assert.Single(SupplierTdsBook.Certificates(data, 2026, Today)).State);
        Assert.Equal("SUP-900", Assert.Single(data.SupplierTds!.Deposits, d => d.IsForm141).Form141Supplier);
    }

    [Fact]
    public void AMonthWhoseBillsTookNothing_GoesInAsANilChallan()
    {
        var data = Deshmukh();
        AddGanesh(data);
        Enter(data, new DateTime(2026, 11, 25), 25_000m);
        var bill = data.Expenses[0];
        bill.Tds = bill.Tds! with { Rows = [new SupplierTdsRow { Base = 25_000m, Rate = 0m, Tds = 0m, Certificate = "LDC1234567" }] };

        var challan = Assert.Single(SupplierTdsBook.Build(data, 2026, TdsQuarter.Q3).Statement!.Challans);

        Assert.True(challan.IsNil);
        Assert.Equal('A', Assert.Single(challan.Deductees).Remark);
    }

    [Fact]
    public void MarkingAQuarterFiled_KeepsItsToken_ForTheNextQuartersStatement()
    {
        var data = Sample();
        Enter(data, new DateTime(2027, 1, 12), 20_000m);
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2027, 1, 1), PaidOn = new DateTime(2027, 2, 5), Tax = 200m, BsrCode = "0510308", ChallanNumber = "00501" });

        var filed = SupplierTdsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "1234 5678 9012 345");

        Assert.Equal("123456789012345", filed.Token);
        Assert.Equal(TdsReturnState.Filed, SupplierTdsBook.Return(data, 2026, TdsQuarter.Q3, Today).State);
        Assert.Equal("123456789012345", SupplierTdsBook.Build(data, 2026, TdsQuarter.Q4).Statement!.PreviousToken);

        SupplierTdsBook.UnmarkFiled(data, filed);
        Assert.Equal(TdsReturnState.Ready, SupplierTdsBook.Return(data, 2026, TdsQuarter.Q3, Today).State);
    }

    [Theory]
    [InlineData("123456789012345", true)]
    [InlineData("12345678901234", false)]
    [InlineData("12345678901234X", false)]
    public void ATokenNumber_Is15Digits(string token, bool valid) => Assert.Equal(valid, SupplierTdsBook.IsToken(token));

    [Fact(DisplayName = "Certificates: Oct–Dec for Shree Ganesh Interiors, 1,080.00, to give by 15-02-2027, not ready until the statement is filed")]
    public void Certificates()
    {
        var data = Sample();

        var certificate = Assert.Single(SupplierTdsBook.Certificates(data, 2026, Today));

        Assert.Equal(TdsQuarter.Q3, certificate.Quarter);
        Assert.Equal("Shree Ganesh Interiors", certificate.Supplier);
        Assert.Equal(1_080m, certificate.Tds);
        Assert.Equal(new DateTime(2027, 2, 15), certificate.Due);
        Assert.Equal(TdsCertificateState.NotReady, certificate.State);

        SupplierTdsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "123456789012345");
        Assert.Equal(TdsCertificateState.Ready, Assert.Single(SupplierTdsBook.Certificates(data, 2026, Today)).State);

        var sent = SupplierTdsBook.MarkSent(data, 2026, TdsQuarter.Q3, Ganesh, new DateTime(2027, 2, 1));
        Assert.Equal(TdsCertificateState.Sent, Assert.Single(SupplierTdsBook.Certificates(data, 2026, Today)).State);

        SupplierTdsBook.UnmarkSent(data, sent);
        Assert.Equal(TdsCertificateState.Ready, Assert.Single(SupplierTdsBook.Certificates(data, 2026, Today)).State);
    }

    [Fact]
    public void Form141Tds_HasItsOwnDepositRow_AndStaysOutOfTheStatement()
    {
        var data = Deshmukh();
        data.Settings.Company.India!.TurnoverLastYear = 80_00_000m;
        data.Settings.Company.India.Tan = null;
        AddGanesh(data);
        Enter(data, new DateTime(2026, 9, 10), 55_00_000m);

        var rows = SupplierTdsBook.DepositsTab(data, 2026, new DateTime(2026, 10, 20));
        var form141 = Assert.Single(rows, r => r.IsForm141);

        Assert.Equal(Ganesh, form141.Form141Supplier);
        Assert.Equal(1_10_000m, form141.Tds);
        Assert.Equal(new DateTime(2026, 10, 30), form141.Due);
        Assert.Equal(TdsDepositState.ToPay, form141.State);
        Assert.Equal(TdsReturnState.NothingTaken, SupplierTdsBook.Return(data, 2026, TdsQuarter.Q2, new DateTime(2026, 10, 20)).State);
    }

    [Fact]
    public void ABillsTds_IsTheShareOfItsTotalKeptBack_InAnyCurrency()
    {
        var bill = new Expense { Total = 45_000m, Tds = new SupplierTdsDeduction { Rows = [new SupplierTdsRow { Tds = 450m }] } };

        Assert.Equal(450m, SupplierTdsBook.Withheld(bill, 45_000m));
        Assert.Equal(5.40m, SupplierTdsBook.Withheld(bill, 540m));
        Assert.Equal(0m, SupplierTdsBook.Withheld(new Expense { Total = 25_000m, Tds = new SupplierTdsDeduction() }, 25_000m));
    }
}

/// <summary>A bill's TDS rows and the TDS window's records survive a save and a reopen, and a company with no records writes no file for them.</summary>
public class SupplierTdsPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-tds-{Guid.NewGuid():N}.argo");
    private readonly List<string> _temps = [];

    private static ArgoBooks.Core.Services.FileService Service() =>
        new(new ArgoBooks.Core.Services.CompressionService(), new ArgoBooks.Core.Services.FooterService(), new ArgoBooks.Core.Services.EncryptionService());

    [Fact]
    public async Task TdsRowsAndRecords_SurviveASaveAndReopen()
    {
        var service = Service();
        await service.CreateCompanyAsync(_file, "TDS Co");
        var temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        var path = Path.Combine(temp, "supplierTds.json");
        var data = new SupplierTdsBookTests().Sample();
        SupplierTdsBook.MarkFiled(data, 2026, TdsQuarter.Q3, new DateTime(2027, 1, 20), "123456789012345");
        SupplierTdsBook.MarkSent(data, 2026, TdsQuarter.Q3, "SUP-006", new DateTime(2027, 2, 1));
        data.Settings.Company.India!.TdsResponsible = new TdsResponsibleDetails { Name = "Anil Deshmukh", Designation = "Proprietor", Pan = "AKXPD4821M" };

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);
        var reopened = Service();
        var temp2 = await reopened.OpenCompanyAsync(_file);
        _temps.Add(temp2);
        var loaded = await reopened.LoadCompanyDataAsync(temp2);

        Assert.Equal(data.Expenses.SelectMany(e => e.Tds!.Rows), loaded.Expenses.SelectMany(e => e.Tds!.Rows));
        Assert.Equal(data.Expenses.Select(e => (e.Tds!.Payment, e.Tds.SectionCode, e.Tds.Base)), loaded.Expenses.Select(e => (e.Tds!.Payment, e.Tds.SectionCode, e.Tds.Base)));
        Assert.Equal(data.SupplierTds!.Deposits, loaded.SupplierTds!.Deposits);
        Assert.Equal(data.SupplierTds.Returns, loaded.SupplierTds.Returns);
        Assert.Equal(data.SupplierTds.Certificates, loaded.SupplierTds.Certificates);
        Assert.Equal(data.Settings.Company.India.TdsResponsible, loaded.Settings.Company.India!.TdsResponsible);
        Assert.Equal(TdsReturnState.Filed, SupplierTdsBook.Return(loaded, 2026, TdsQuarter.Q3, SupplierTdsBookTests.Today).State);

        data.SupplierTds = null;
        await service.SaveCompanyDataAsync(temp, data);
        Assert.False(File.Exists(path));
    }

    public void Dispose()
    {
        foreach (var temp in _temps)
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }

        try { File.Delete(_file); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }
}
