using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Singapore filings window on the bakery: the Monthly CPF tab on 31 December 2026 and the Year end tab on Friday 8 January 2027, with Rizal's notice given.</summary>
public class SgPayrollFilingsModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime LastDayOf2026 = new(2026, 12, 31);
    private static readonly DateTime January8 = new(2027, 1, 8);

    private static PayrollReleaseScope Singapore() => new(ZaPayrollRelease.Ready, singapore: true);

    private static SgPayrollFilingsModalViewModel Open(DateTime asOf, int tab = 0, HttpMessageHandler? handler = null)
    {
        var window = new SgPayrollFilingsModalViewModel(SgSampleRuns.Rates, asOf, handler ?? new TemplateHandler());
        window.Open(tab);
        return window;
    }

    [Fact]
    public void TheMonthlyTabOffersDecembersFileAndShowsTheEarlierMonthsSubmitted()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(LastDayOf2026);

        Assert.True(window.IsOpen);
        Assert.Equal(["2026"], window.Years);
        Assert.Equal(
        [
            ("December 2026", "File ready · due 14 Jan", true),
            ("November 2026", "Submitted 14-12-2026 · advice code 01", false),
            ("October 2026", "Submitted 13-11-2026 · advice code 01", false),
        ], window.Months.Select(m => (m.Month, m.Text, m.IsReady)));
        Assert.True(window.Months[1].IsSubmitted);

        Assert.Equal("Preview December's file", window.PreviewTitle);
        Assert.Equal(21, window.Preview.Count);
        Assert.Equal("F 201912345KPTE01 0120261231170000FTP.DTL", window.Preview[0]);
        Assert.Equal("F0201912345KPTE01 01202612010000014103000000000", window.Preview[1]);
        Assert.Equal("F9201912345KPTE01 010000021000000001423150", window.Preview[^1]);
    }

    [Fact]
    public void TypedFiguresListSixPeopleAndRizalsSdl()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(LastDayOf2026);

        window.Months[0].TypedFiguresCommand.Execute(null);

        Assert.True(window.ShowsTypedFigures);
        Assert.False(window.ShowsMonthly);
        Assert.Equal("Typed figures for December 2026", window.TypedFiguresTitle);
        Assert.Equal(6, window.TypedFigures.Count);
        SgTypedFiguresLine farah = window.TypedFigures[0];
        Assert.Equal(("S****345A", "FARAH RAHMAN", "9,000.00", "9,000.00", "MBMF", "26.00", "5,180.00"),
            (farah.Account, farah.Name, farah.Ow, farah.Aw, farah.Fund, farah.FundAmount, farah.Cpf));
        Assert.Equal("SDL for your foreign employees: S$5.55", window.ForeignSdlLine);
        Assert.Equal("Community Chest: S$0.00", window.CommunityChestLine);

        window.CloseTypedFiguresCommand.Execute(null);
        Assert.True(window.ShowsMonthly);
    }

    [Fact]
    public void MarkingDecemberSubmittedStoresItsAdviceCode()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(LastDayOf2026);

        window.Months[0].MarkSubmittedCommand.Execute(null);
        Assert.True(window.IsMarkingMonthSubmitted);
        Assert.Equal("01", window.AdviceCode);
        window.SaveMonthSubmittedCommand.Execute(null);

        PayrollFiledReturn filed = Assert.Single(data.SgPayrollFilings!.Returns, r => r.Kind == SgFilingKinds.EzPay && r.Key == "2026-12|01");
        Assert.Equal(LastDayOf2026, filed.FiledOn);
        Assert.False(window.IsMarkingMonthSubmitted);
        Assert.Equal("Submitted 31-12-2026 · advice code 01", window.Months[0].Text);
        Assert.False(window.HasPreview);

        Undo();
        Assert.DoesNotContain(data.SgPayrollFilings!.Returns, r => r.Key == "2026-12|01");
        Assert.Equal("File ready · due 14 Jan", window.Months[0].Text);
    }

    [Fact]
    public void AnAdviceCodeThatIsNotTwoDigitsIsRefused()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(LastDayOf2026);

        window.Months[0].MarkSubmittedCommand.Execute(null);
        window.AdviceCode = "1";
        window.SaveMonthSubmittedCommand.Execute(null);

        Assert.Equal("The advice code is the two digits EZPay shows, such as 01.", window.MonthSubmittedError);
        Assert.True(window.IsMarkingMonthSubmitted);
    }

    [Fact]
    public void TheYearEndTabShowsSectionThreeFivesTable()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load(withRizalLeaving: true);
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        Assert.Equal(["2027", "2026"], window.Years);
        Assert.Equal("2026", window.SelectedYear);
        Assert.True(window.ShowsYearEnd);
        Assert.Equal("IR8A for 2026 · due Monday 1 March 2027 · Auto-Inclusion Scheme", window.Ir8aHeading);
        Assert.Equal(
        [
            ("Farah Rahman", "S****345A", "108,000", "9,000", "0", "20,400", "97", "194"),
            ("Tan Wei Ming", "S****456B", "62,400", "5,200", "0", "13,520", "25", "0"),
            ("Nurul Huda binte Ismail", "S****567C", "38,400", "3,200", "1,800", "8,680", "52", "136"),
            ("Arjun s/o Ramasamy", "S****345F", "28,988", "2,400", "0", "5,375", "64", "0"),
            ("Chen Mei Ling", "T****345Z", "24,000", "0", "0", "2,800", "9", "0"),
            ("Daniel Pereira", "T****345F", "14,400", "0", "0", "2,880", "48", "0"),
            ("Rizal bin Hamzah", "G****456T", "22,021", "0", "0", "0", "18", "38"),
        ], window.Ir8aRows.Select(r => (r.Name, r.Id, r.Salary, r.Bonus, r.Other, r.EmployeeCpf, r.Donations, r.MosqueBuildingFund)));
        Assert.Equal(
            "Leaving 26 Feb 2027. If his IR21 is filed before you submit this, put 2026 on the IR21 and Argo Books leaves him out here.",
            window.Ir8aRows[6].Note);
        Assert.All(window.Ir8aRows.Take(6), r => Assert.False(r.HasNote));
        Assert.Equal("Pay in 2026: S$319,810.56 · in IR8A boxes: S$319,810.56 · not taxable: S$0.00", window.Ir8aTotals);
        Assert.False(window.HasIr8aProblems);
        Assert.True(window.CreateImportFileCommand.CanExecute(null));
        Assert.StartsWith("On myTax Portal, open Submit Employment Income Records", window.Ir8aHowToSubmit);
    }

    [Fact]
    public void AnEmployeeWithoutADateOfBirthBlocksCreate()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        data.Employees.Single(e => e.Id == SgSampleStaff.TanId).Sg!.DateOfBirth = null;
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        Assert.Equal(["Tan Wei Ming has no date of birth. Add it in their employee details."], window.Ir8aProblems);
        Assert.False(window.CanCreateImportFile);
        Assert.False(window.CreateImportFileCommand.CanExecute(null));
    }

    [Fact]
    public void RizalOnAnIr21ThatReportsTheYearIsLeftOut()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load(withRizalLeaving: true);
        data.Employees.Single(e => e.Id == SgSampleStaff.RizalId).Sg!.Leaving!.Ir21 = new SgIr21 { FiledOn = January8, IncludesYears = [2027, 2026] };
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        Assert.Equal(6, window.Ir8aRows.Count);
        Assert.Contains("Rizal bin Hamzah is left out: the IR21 already reports their pay for 2026.", window.Ir8aNotes);
    }

    [Fact]
    public async Task CreatingTheImportFileFillsIrasTemplate()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        (IReadOnlyList<(string Name, byte[] Bytes)>? files, string? message) = await window.BuildImportFilesAsync();

        Assert.Null(message);
        (string name, byte[] bytes) = Assert.Single(files!);
        Assert.Equal("IR8A 2026.xlsx", name);
        Assert.Null(SgIr8aTemplate.LayoutProblem(bytes, SgSampleStaff.Rates(2026).Ir8a));
    }

    [Fact]
    public async Task WithoutTheTemplateTheWindowSaysToTypeTheFiguresIn()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        var rates = new SgPayrollRateService(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-sg-filings-" + Guid.NewGuid().ToString("N"))));
        var offline = new SgPayrollFilingsModalViewModel(rates, January8, new TemplateHandler(HttpStatusCode.NotFound));
        offline.Open(1);

        (IReadOnlyList<(string Name, byte[] Bytes)>? files, string? message) = await offline.BuildImportFilesAsync();

        Assert.Null(files);
        Assert.Equal("IRAS has changed its import file. Argo Books will be updated for it soon; until then, type the figures in on myTax Portal from the printed IR8A forms.", message);
    }

    [Fact]
    public void MarkingTheIr8aSubmittedStoresTheYear()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        window.StartIr8aSubmittedCommand.Execute(null);
        window.Ir8aReference = "IR8A-2026-001";
        window.SaveIr8aSubmittedCommand.Execute(null);

        PayrollFiledReturn filed = Assert.Single(data.SgPayrollFilings!.Returns, r => r.Kind == SgFilingKinds.Ir8a);
        Assert.Equal(("2026", January8, "IR8A-2026-001"), (filed.Key, filed.FiledOn, filed.Reference));
        Assert.True(window.IsIr8aSubmitted);
        Assert.Equal("Submitted 08-01-2027", window.Ir8aSubmittedText);

        window.UnmarkIr8aSubmittedCommand.Execute(null);
        Assert.DoesNotContain(data.SgPayrollFilings!.Returns, r => r.Kind == SgFilingKinds.Ir8a);
    }

    [Fact]
    public void AppendixEightAEditsTheEmployeesBenefitsAndGoesIntoDEight()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        window.OpenBenefitsCommand.Execute(null);
        Assert.True(window.ShowsBenefits);
        Assert.True(window.HasNoBenefits);
        Assert.Equal(7, window.BenefitsPeople.Count);

        window.BenefitsPeople.Single(p => p.EmployeeId == SgSampleStaff.TanId).EditCommand.Execute(null);
        SgBenefitsEditor editor = window.BenefitsEditor!;
        editor.AddAccommodationCommand.Execute(null);
        SgAccommodationRow place = editor.Accommodations[0];
        place.Address = "Blk 88 Tiong Bahru Road, #10-21";
        place.From = new DateTimeOffset(new DateTime(2026, 1, 1));
        place.To = new DateTimeOffset(new DateTime(2026, 12, 31));
        place.RentPaidByEmployer = "24000";
        place.RentPaidByEmployee = "6000";
        place.Utilities = "1200";
        editor.ClubFees = "1500";
        window.SaveBenefitsCommand.Execute(null);

        SgYearBenefits saved = Assert.Single(data.Employees.Single(e => e.Id == SgSampleStaff.TanId).Sg!.Benefits);
        Assert.Equal((2026, 20_700m, 365), (saved.Year, saved.Total, saved.Accommodation[0].Days));
        Assert.False(window.HasNoBenefits);
        Assert.Equal("20,700.00", window.BenefitsPeople.Single(p => p.EmployeeId == SgSampleStaff.TanId).Total);
        Assert.Equal("20,700", window.Ir8aRows.Single(r => r.Name == "Tan Wei Ming").Other);

        Undo();
        Assert.Empty(data.Employees.Single(e => e.Id == SgSampleStaff.TanId).Sg!.Benefits);
    }

    [Fact]
    public void UndoingAppendixEightAStillReachesTanAfterTheEmployeeWindowSavesHim()
    {
        using PayrollReleaseScope release = Singapore();
        CompanyData data = SgWindowSample.Load();
        Employee tan = data.Employees.Single(e => e.Id == SgSampleStaff.TanId);
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);
        window.OpenBenefitsCommand.Execute(null);
        window.BenefitsPeople.Single(p => p.EmployeeId == SgSampleStaff.TanId).EditCommand.Execute(null);
        window.BenefitsEditor!.ClubFees = "1500";
        window.SaveBenefitsCommand.Execute(null);

        var employeeWindow = new SgEmployeeModalViewModel(SgSampleRuns.Rates, January8);
        employeeWindow.OpenEdit(tan);
        employeeWindow.JobTitle = "Head baker";
        employeeWindow.SaveCommand.Execute(null);
        Assert.Equal("Head baker", tan.Sg!.JobTitle);

        Undo();
        Assert.Equal(1_500m, Assert.Single(tan.Sg!.Benefits).Total);
        Undo();
        Assert.Empty(tan.Sg!.Benefits);
    }

    [Fact]
    public void ChangingTheYearClosesTheAppendixEightAEditorAndTheIr8aForm()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        SgPayrollFilingsModalViewModel window = Open(January8, tab: 1);

        window.StartIr8aSubmittedCommand.Execute(null);
        window.SelectedYear = "2027";
        Assert.False(window.IsMarkingIr8aSubmitted);

        window.SelectedYear = "2026";
        window.OpenBenefitsCommand.Execute(null);
        window.BenefitsPeople.Single(p => p.EmployeeId == SgSampleStaff.TanId).EditCommand.Execute(null);
        window.SelectedYear = "2027";
        Assert.False(window.IsEditingBenefits);
        Assert.Equal("Appendix 8A for 2027: benefits in kind", window.BenefitsTitle);
    }

    [Fact]
    public void ADueDatesIr8aRowOpensTheYearEndTab()
    {
        using PayrollReleaseScope release = Singapore();
        SgWindowSample.Load();
        var window = new SgPayrollFilingsModalViewModel(SgSampleRuns.Rates, January8, new TemplateHandler());

        window.Open(1, 2026);
        Assert.True(window.IsYearEndTab);
        Assert.Equal("2026", window.SelectedYear);

        window.CloseCommand.Execute(null);
        Assert.False(window.IsOpen);
    }

    /// <summary>Serves the real IRAS template saved with the tests, or an error page, so no test reaches the internet.</summary>
    private sealed class TemplateHandler(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(status == HttpStatusCode.OK
                ? new HttpResponseMessage(status)
                {
                    Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "SgPayroll", SgIr8aTemplate.FileName))),
                }
                : new HttpResponseMessage(status) { Content = new StringContent("<html>Not found</html>") });
    }
}
