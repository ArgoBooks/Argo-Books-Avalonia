using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Fynbos Bakery's filings window on Monday 4 January 2027, with November's UIF declaration sent as file 9.</summary>
[Collection("ModalViewModels")]
public class ZaPayrollFilingsModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime Today = new(2027, 1, 4);

    private readonly CompanyData _bakery = SentThroughNovember();

    private static CompanyData SentThroughNovember()
    {
        CompanyData data = ZaSampleYear.Build(Today);
        ZaPayrollFilingRecords records = data.ZaPayrollFilings!;
        records.Returns.Add(new PayrollFiledReturn { Kind = ZaReturnKinds.Uif, Key = "2026-10", FiledOn = new DateTime(2026, 11, 4), Reference = "02648757.008" });
        records.Returns.Add(new PayrollFiledReturn { Kind = ZaReturnKinds.Uif, Key = "2026-11", FiledOn = new DateTime(2026, 12, 4), Reference = "02648757.009" });
        records.NextUifFile = 10;
        return data;
    }

    private ZaPayrollFilingsModalViewModel Open(int tab = 0)
    {
        var window = new ZaPayrollFilingsModalViewModel(() => _bakery, () => Today, ZaSampleYear.EditionFor);
        window.Open(tab);
        return window;
    }

    [Fact]
    public void Monthly_ShowsDecemberDueAndNovemberDone()
    {
        var window = Open();

        Assert.True(window.IsOpen);
        Assert.True(window.IsMonthlyTab);
        Assert.Equal("2026/27", window.TaxYear);
        Assert.Equal(10, window.Months.Count);

        ZaFilingMonthRow december = window.Months[0];
        Assert.Equal("December 2026", december.Month);
        Assert.Equal("R28,392.98 due 7 Jan", december.Emp201Text);
        Assert.False(december.Emp201Submitted);
        Assert.Equal("Due 7 Jan", december.UifText);
        Assert.Equal("Save file", december.UifAction);
        Assert.Equal("Not yet", december.PaidText);

        ZaFilingMonthRow november = window.Months[1];
        Assert.Equal("November 2026", november.Month);
        Assert.Equal("Submitted 2026-12-04", november.Emp201Text);
        Assert.True(november.Emp201Submitted);
        Assert.Equal("Sent 02648757.009", november.UifText);
        Assert.Equal("Save again", november.UifAction);
        Assert.Equal("R21,369.37", november.PaidText);
    }

    [Fact]
    public void OpeningDecembersReturns_GivesTheFirstOfTheMonth()
    {
        var window = Open();
        var emp201 = new List<DateTime>();
        var uif = new List<DateTime>();
        window.OpenEmp201 = emp201.Add;
        window.OpenUifDeclaration = uif.Add;

        window.Months[0].OpenEmp201Command.Execute(null);
        window.Months[1].OpenUifCommand.Execute(null);

        Assert.Equal([new DateTime(2026, 12, 1)], emp201);
        Assert.Equal([new DateTime(2026, 11, 1)], uif);
    }

    [Fact]
    public void Reconciliation_ShowsTheAnnualToComeAndTheInterimSubmitted()
    {
        var window = Open(1);
        var opened = new List<(int, string)>();
        window.OpenEmp501 = (year, period) => opened.Add((year, period));

        Assert.True(window.IsReconciliationTab);
        Assert.Equal(
            [("2026/27 annual (March 2026 to February 2027)", "Opens 1 April 2027, due 31 May 2027", false),
             ("2026/27 interim (March to August 2026)", "Submitted 2026-10-20 · 6 certificates", true)],
            window.Reconciliations.Select(r => (r.Title, r.Status, r.IsSubmitted)));
        Assert.True(window.HasNoLeavers);

        window.Reconciliations[0].OpenCommand.Execute(null);
        window.Reconciliations[1].OpenCommand.Execute(null);
        Assert.Equal([(2027, "02"), (2027, "08")], opened);
    }

    [Fact]
    public void Coida_ShowsTheYearSoFar()
    {
        var window = Open(2);

        Assert.True(window.IsCoidaTab);
        Assert.Equal("Return of Earnings 2026/27 (1 March 2026 to 28 February 2027)", window.CoidaTitle);
        Assert.Equal("Due 31 May 2027", window.CoidaDue);
        Assert.Equal("5 people", window.CoidaEmployeesCount);
        Assert.Equal("R683,212.31 so far", window.CoidaEmployeesEarnings);
        Assert.Equal("1 person", window.CoidaDirectorsCount);
        Assert.Equal("R650,000.00 so far (each person counts up to R668,000)", window.CoidaDirectorsEarnings);
    }

    [Fact]
    public void AfterAyeshaLeaves_ReconciliationListsHerCertificate()
    {
        CompanyData data = ZaSampleYear.Build(ZaSampleYear.AyeshasLastDay);
        var window = new ZaPayrollFilingsModalViewModel(() => data, () => new DateTime(2027, 2, 1), ZaSampleYear.EditionFor);
        window.Open(1);

        Assert.False(window.HasNoLeavers);
        Assert.Equal([("Ayesha Patel", "Last day 2027-01-29 · certificate due by 2027-02-12")], window.Leavers.Select(l => (l.Name, l.Detail)));
    }

    [Fact]
    public async Task WithoutThePayrollPlan_EveryFileOpensTheUpgradeAndWritesNothing()
    {
        int upgrades = 0;
        var saved = new List<ZaFileToSave>();
        Func<bool> hasPayroll = ZaPayrollFiles.HasPayroll;
        Action openUpgrade = ZaPayrollFiles.OpenUpgrade;
        Func<ZaFileToSave, Task<string?>> save = ZaPayrollFiles.Save;
        ZaPayrollFiles.HasPayroll = () => false;
        ZaPayrollFiles.OpenUpgrade = () => upgrades++;
        ZaPayrollFiles.Save = request =>
        {
            saved.Add(request);
            return Task.FromResult<string?>("saved");
        };
        try
        {
            Employee pieter = ZaSampleYear.Find(_bakery, "Pieter");
            IReadOnlyList<ZaCertificate> certificates = ZaPayrollFiles.Certificates(_bakery, 2027, ZaCertificates.InterimPeriod)!;
            int nextUif = _bakery.ZaPayrollFilings!.NextUifFile;

            Assert.Null(await ZaPayrollFiles.SaveUifFileAsync(_bakery, new DateTime(2026, 12, 1), test: false, replace: false));
            Assert.Null(await ZaPayrollFiles.SaveEasyFileAsync(_bakery, 2027, ZaCertificates.InterimPeriod, test: false));
            Assert.Null(await ZaPayrollFiles.SaveCertificatesPdfAsync(_bakery, certificates, copy: true));
            Assert.Null(await ZaPayrollFiles.SaveCoidaPdfAsync(_bakery, 2027));
            Assert.Null(await ZaPayrollFiles.SaveUi19Async(_bakery, pieter));
            Assert.Null(await ZaPayrollFiles.SaveServiceCertificateAsync(_bakery, pieter, withReason: false));

            Assert.Equal(6, upgrades);
            Assert.Empty(saved);
            Assert.Equal(nextUif, _bakery.ZaPayrollFilings.NextUifFile);
        }
        finally
        {
            ZaPayrollFiles.HasPayroll = hasPayroll;
            ZaPayrollFiles.OpenUpgrade = openUpgrade;
            ZaPayrollFiles.Save = save;
        }
    }

    [Fact]
    public async Task WithThePayrollPlan_FilesKeepTheNamesTheyNeed()
    {
        var saved = new List<ZaFileToSave>();
        Func<bool> hasPayroll = ZaPayrollFiles.HasPayroll;
        Func<ZaFileToSave, Task<string?>> save = ZaPayrollFiles.Save;
        ZaPayrollFiles.HasPayroll = () => true;
        ZaPayrollFiles.Save = request =>
        {
            saved.Add(request);
            return Task.FromResult<string?>(request.Saved);
        };
        try
        {
            await ZaPayrollFiles.SaveUifFileAsync(_bakery, new DateTime(2026, 12, 1), test: false, replace: false);
            await ZaPayrollFiles.SaveUifFileAsync(_bakery, new DateTime(2026, 11, 1), test: false, replace: true);
            await ZaPayrollFiles.SaveEasyFileAsync(_bakery, 2027, ZaCertificates.InterimPeriod, test: false);

            Assert.Equal(
                [("02648757.010", true), ("02648757.009", true), ("Fynbos Bakery (Pty) Ltd EMP501 2027 interim.csv", false)],
                saved.Select(s => (s.FileName, s.InFolder)));
            Assert.All(saved, s => Assert.NotEmpty(s.Bytes()));
        }
        finally
        {
            ZaPayrollFiles.HasPayroll = hasPayroll;
            ZaPayrollFiles.Save = save;
        }
    }

    [Fact]
    public async Task PrintingALeaversCertificate_IssuesItsNumberSoTheYearEndKeepsIt()
    {
        var saved = new List<ZaFileToSave>();
        Func<bool> hasPayroll = ZaPayrollFiles.HasPayroll;
        Func<ZaFileToSave, Task<string?>> save = ZaPayrollFiles.Save;
        ZaPayrollFiles.HasPayroll = () => true;
        ZaPayrollFiles.Save = request =>
        {
            saved.Add(request);
            return Task.FromResult<string?>(request.Saved);
        };
        try
        {
            CompanyData data = ZaSampleYear.Build(ZaSampleYear.AyeshasLastDay);
            Employee ayesha = ZaSampleYear.Find(data, "Ayesha");
            int issuedBefore = data.ZaPayrollFilings!.Certificates.Count;
            await ZaPayrollFiles.SaveLeaverCertificateAsync(data, ayesha, ZaSampleYear.EditionFor(ZaSampleYear.AyeshasLastDay)!);

            Assert.Equal(issuedBefore + 1, data.ZaPayrollFilings.Certificates.Count);
            ZaIssuedCertificate issued = Assert.Single(data.ZaPayrollFilings.Certificates, c => c.EmployeeId == ayesha.Id && c.Period == ZaCertificates.AnnualPeriod);
            Assert.Single(saved);
            IReadOnlyList<ZaCertificate> yearEnd = ZaCertificates.Build(data, 2027, ZaCertificates.AnnualPeriod, ZaSampleYear.EditionFor(new DateTime(2027, 2, 28))!);
            Assert.Equal(issued.Number, yearEnd.Single(c => c.EmployeeId == ayesha.Id).Number);
            Assert.Single(yearEnd, c => c.Number == issued.Number);
        }
        finally
        {
            ZaPayrollFiles.HasPayroll = hasPayroll;
            ZaPayrollFiles.Save = save;
        }
    }
}
