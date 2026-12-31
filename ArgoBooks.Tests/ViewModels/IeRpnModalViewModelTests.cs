using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Ie;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The RPN window (IE6) on Corrib Bakehouse as of Friday 29 January 2027: the two request files, the import and its undo, and the payroll plan.</summary>
public class IeRpnModalViewModelTests : IeFilingWindowTestBase
{
    private const string LookupFile = "RPN-lookup-response-1234567FA-2027-01-29.json";

    private IeRpnModalViewModel Window() => new(Sample.January29, Rates, () => HasPayroll, Files, Now);

    private IeRpnModalViewModel Opened()
    {
        IeRpnModalViewModel window = Window();
        window.Open();
        Assert.True(window.IsOpen);
        return window;
    }

    private static IeRpnTableRow Row(IeRpnModalViewModel window, string id) => window.Rows.Single(r => r.EmployeeId == id);

    [Fact]
    public void ItAsksFor2027_WithFiveExistingEmployeesAndNiamhAsNew()
    {
        IeRpnModalViewModel window = Opened();

        Assert.Equal(2027, window.TaxYear);
        Assert.Equal("Existing employees: 5", window.ExistingLine);
        Assert.Equal("New employees: 1, Niamh Kelly (started 11/01/2027)", window.NewLine);
        Assert.True(window.CanDownloadLookup);
        Assert.True(window.CanDownloadNew);
        Assert.False(window.HasProblems);
        Assert.Equal("Imported 29/01/2027 at 08:40", window.ImportedLine);
        Assert.False(window.ShowsLiveButton);
    }

    [Fact]
    public void TheTableMasksThePpsnAndShowsEachRpn()
    {
        IeRpnModalViewModel window = Opened();

        IeRpnTableRow siobhan = Row(window, Sample.SiobhanId);
        Assert.Equal("*****03F", siobhan.Ppsn);
        Assert.Equal(("2", "Cumulative", "Ordinary"), (siobhan.Rpn, siobhan.Basis, siobhan.Usc));
        Assert.Equal("Week 1", Row(window, Sample.DarraghId).Basis);
        Assert.Equal("540.00", Row(window, Sample.CianId).Lpt);
        Assert.DoesNotContain(window.Rows, r => r.Ppsn.Contains("0000003F", StringComparison.Ordinal));

        IeRpnTableRow niamh = Row(window, Sample.NiamhId);
        Assert.Equal(("–", "Not found"), (niamh.Rpn, niamh.Basis));
        IeRpnWarning warning = Assert.Single(window.Warnings);
        Assert.Equal("No RPN for Niamh Kelly", warning.Title);
    }

    [Fact]
    public async Task DownloadingSavesEachRequestFile_WithTheFullPpsn()
    {
        IeRpnModalViewModel window = Opened();

        await window.DownloadLookupCommand.ExecuteAsync(null);
        await window.DownloadNewCommand.ExecuteAsync(null);

        Assert.Equal(["Save the RPN request file", "Save the new employee file"], Files.Saved.Select(s => s.Title));
        Assert.StartsWith("RPN-request-1234567FA-", Files.Saved[0].FileName);
        Assert.Contains("0000003F", System.Text.Encoding.UTF8.GetString(Files.Saved[0].Bytes));
        Assert.Contains("0000009R", Files.LastText);
        Assert.Equal($"Saved {Files.Saved[1].FileName}.", window.StatusMessage);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public async Task AMissingEmployerNumberBlocksBothFiles()
    {
        Company.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;
        IeRpnModalViewModel window = Opened();

        Assert.False(window.CanDownloadLookup);
        Assert.False(window.CanDownloadNew);
        Assert.True(window.HasProblems);

        await window.DownloadLookupCommand.ExecuteAsync(null);
        Assert.Empty(Files.Saved);
    }

    [Fact]
    public async Task ImportingTheLookupResponse_PutsCiansNewLptOnHim_AndUndoes()
    {
        Sample.Employee(Company, Sample.CianId).Ie!.Rpn!.LptToDeduct = 0m;
        IeRpnModalViewModel window = Opened();
        int raised = 0;
        window.RpnsImported += (_, _) => raised++;
        IeRpn before = Sample.Employee(Company, Sample.CianId).Ie!.Rpn!;
        Files.Choose((LookupFile, IeFileFixtures.Text("corrib", LookupFile)));

        await window.ImportCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, window.Error);
        Assert.Equal("5 RPNs imported.", window.StatusMessage);
        Assert.Equal(["*.json", "*.csv"], Files.Opened.Single().Patterns);
        Assert.True(Files.Opened.Single().Many);
        Assert.Contains("New LPT", Row(window, Sample.CianId).Change);
        Assert.Equal(LookupFile, Sample.Employee(Company, Sample.CianId).Ie!.Rpn!.SourceFileName);
        Assert.Equal(1, raised);
        Assert.Equal("Import RPNs", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Same(before, Sample.Employee(Company, Sample.CianId).Ie!.Rpn);
        Assert.Equal(2, raised);

        Redo();
        Assert.Equal(LookupFile, Sample.Employee(Company, Sample.CianId).Ie!.Rpn!.SourceFileName);
        Assert.Equal(3, raised);
    }

    [Fact]
    public async Task AFileThatIsntAnRpnFile_StopsWithoutChangingAnything()
    {
        IeRpnModalViewModel window = Opened();
        IeRpn before = Sample.Employee(Company, Sample.CianId).Ie!.Rpn!;
        Files.Choose(("notes.json", "{ \"hello\": 1 }"));

        await window.ImportCommand.ExecuteAsync(null);

        Assert.True(window.HasError);
        Assert.Same(before, Sample.Employee(Company, Sample.CianId).Ie!.Rpn);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public async Task ASecondFileThatStops_TakesBackTheFirst()
    {
        IeRpnModalViewModel window = Opened();
        IeRpn before = Sample.Employee(Company, Sample.CianId).Ie!.Rpn!;
        Files.Choose((LookupFile, IeFileFixtures.Text("corrib", LookupFile)), ("notes.json", "{ \"hello\": 1 }"));

        await window.ImportCommand.ExecuteAsync(null);

        Assert.StartsWith("notes.json: ", window.Error);
        Assert.Same(before, Sample.Employee(Company, Sample.CianId).Ie!.Rpn);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public async Task WithoutThePayrollPlan_NothingOpensOrRuns()
    {
        HasPayroll = false;
        IeRpnModalViewModel window = Window();

        window.Open();
        Assert.False(window.IsOpen);

        Files.Choose((LookupFile, IeFileFixtures.Text("corrib", LookupFile)));
        await window.ImportCommand.ExecuteAsync(null);
        Assert.Empty(Files.Opened);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void InDecember_WhenTheNextPayDayIsInTheNewYear_ItAsksForNextYear()
    {
        IeRpnModalViewModel window = new(new DateTime(2027, 12, 20), Rates, () => true, Files, () => new DateTime(2027, 12, 20, 9, 0, 0));
        RunJanuary(weeks: 1, monthly: false);
        Company.PayRuns.Single().PayDate = new DateTime(2027, 12, 31);

        window.Open();

        Assert.Equal(2028, window.TaxYear);
    }
}
