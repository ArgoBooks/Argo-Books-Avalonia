using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The final pay window for Ayesha on 28 January 2027, the day before she leaves, with the sample year through December recorded (design Z15 and 3.5).</summary>
[Collection("ModalViewModels")]
public class ZaFinalPayWindowTests : ModalViewModelTestBase
{
    private static readonly DateTime Today = new(2027, 1, 28);
    private static readonly DateTime LastDay = ZaSampleYear.AyeshasLastDay;

    private readonly CompanyData _bakery = ZaSampleYear.Build(Today);
    private readonly List<string> _printed = [];

    private Employee Ayesha => ZaSampleYear.Find(_bakery, "Ayesha");

    private ZaFinalPayModalViewModel Open()
    {
        var window = new ZaFinalPayModalViewModel(() => _bakery, () => Today, null)
        {
            PrintIrp5 = e => Print("IRP5 " + e.Name),
            PrintUi19 = e => Print("UI-19 " + e.Name),
            PrintServiceCertificate = (e, withReason) => Print($"Certificate of service {e.Name} {withReason}"),
        };
        window.Open(Ayesha);
        window.LastDay = new DateTimeOffset(LastDay);
        window.PayDate = new DateTimeOffset(LastDay);
        window.Reason = window.Reasons.Single(r => r.Name == "Resigned");
        return window;
    }

    private Task Print(string what)
    {
        _printed.Add(what);
        return Task.CompletedTask;
    }

    [Fact]
    public void AyeshasFinalPayIsDesignZ15()
    {
        var window = Open();

        Assert.True(window.IsOpen);
        Assert.Equal("Final pay: Ayesha Patel", window.Title);
        Assert.Equal(ZaSampleYear.ResignedStatus, window.Reason.Code);
        Assert.Equal(
            [("Unused annual leave, 6.50 days at R1,015.38", "6,600.00"), ("Salary to the last day (January in full)", "22,000.00"),
             ("Cell phone allowance", "500.00"), ("Gross", "29,100.00")],
            window.Earnings.Select(r => (r.Name, r.Amount)));
        Assert.True(window.Earnings[^1].IsTotal);
        Assert.Equal([("PAYE (final tax-period calculation)", "-4,447.00"), ("UIF", "-177.12")], window.Deductions.Select(r => (r.Name, r.Amount)));
        Assert.Equal("24,475.88", window.NetPay);
        Assert.Equal("After approval: IRP5, UI-19 and certificate of service, due by 2027-02-12.", window.PapersNote);
        Assert.False(window.HasLoan);
        Assert.False(window.HasError);
        Assert.True(window.ApproveCommand.CanExecute(null));
    }

    [Fact]
    public void TheReasonsAreDesignZ15sElevenWithTheirUifCodes()
    {
        var window = Open();

        Assert.Equal(
            ["06", "04", "05", "11", "03", "02", "07", "08", "14", "16", "13"],
            window.Reasons.Select(r => r.Code));
        Assert.Equal("Voluntary severance package", window.Reasons[9].Name);
    }

    [Fact]
    public void TickingSeveranceNeedsEveryFieldBeforeApproveIsEnabled()
    {
        var window = Open();
        window.Reason = window.Reasons.Single(r => r.Code == "11");

        window.HasSeverance = true;
        Assert.False(window.ApproveCommand.CanExecute(null));
        Assert.True(window.HasError);

        window.SeveranceAmount = 30_000m;
        Assert.False(window.ApproveCommand.CanExecute(null));
        window.DirectiveNumber = "7012345";
        Assert.False(window.ApproveCommand.CanExecute(null));
        window.DirectiveIssuedOn = new DateTimeOffset(new DateTime(2027, 1, 20));
        Assert.False(window.ApproveCommand.CanExecute(null));
        window.SeveranceTax = 2_500m;

        Assert.True(window.ApproveCommand.CanExecute(null));
        Assert.False(window.HasError);
        ZaSeverance severance = window.Draft!.Line.Za!.Severance!;
        Assert.Equal(("7012345", new DateTime(2027, 1, 20), 30_000m, 2_500m), (severance.DirectiveNumber, severance.DirectiveIssuedOn, severance.Amount, severance.Tax));
        Assert.Contains(("Severance pay", "30,000.00"), window.Earnings.Select(r => (r.Name, r.Amount)));
        Assert.Contains(("PAYE (final tax-period calculation)", "-4,447.00"), window.Deductions.Select(r => (r.Name, r.Amount)));
        Assert.Contains(("Tax on severance benefits", "-2,500.00"), window.Deductions.Select(r => (r.Name, r.Amount)));
    }

    [Fact]
    public void ThePrintButtonsWaitForApproval()
    {
        var window = Open();

        Assert.False(window.PrintIrp5Command.CanExecute(null));
        Assert.False(window.PrintUi19Command.CanExecute(null));
        Assert.False(window.PrintServiceCertificateCommand.CanExecute(null));
    }

    [Fact]
    public async Task ApprovingSetsHerLastDayEnablesThePrintsAndUndoTakesItBack()
    {
        var window = Open();
        window.PrintReason = true;
        int runsBefore = _bakery.PayRuns.Count;

        window.ApproveCommand.Execute(null);

        PayRun run = window.Draft!.Run;
        Assert.True(window.IsApproved);
        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Contains(run, _bakery.PayRuns);
        Assert.Equal(LastDay, Ayesha.EndDate);
        Assert.Equal((LastDay, ZaSampleYear.ResignedStatus), (Ayesha.Za!.Leaving!.LastDay, Ayesha.Za.Leaving.Status));
        Assert.False(window.ApproveCommand.CanExecute(null));
        Assert.True(window.PrintIrp5Command.CanExecute(null));
        Assert.True(window.PrintUi19Command.CanExecute(null));
        Assert.True(window.PrintServiceCertificateCommand.CanExecute(null));

        await window.PrintIrp5Command.ExecuteAsync(null);
        await window.PrintUi19Command.ExecuteAsync(null);
        await window.PrintServiceCertificateCommand.ExecuteAsync(null);
        Assert.Equal(["IRP5 Ayesha Patel", "UI-19 Ayesha Patel", "Certificate of service Ayesha Patel True"], _printed);

        Undo();

        Assert.Null(Ayesha.EndDate);
        Assert.Null(Ayesha.Za.Leaving);
        Assert.DoesNotContain(run, _bakery.PayRuns);
        Assert.Equal(runsBefore, _bakery.PayRuns.Count);
        Assert.False(window.IsApproved);
        Assert.False(window.PrintIrp5Command.CanExecute(null));

        Redo();

        Assert.Equal(LastDay, Ayesha.EndDate);
        Assert.Contains(run, _bakery.PayRuns);
        Assert.True(window.IsApproved);
    }

    [Fact]
    public void AnApprovedFinalPayCantBeApprovedTwice()
    {
        Open().ApproveCommand.Execute(null);

        var again = Open();

        Assert.False(again.ApproveCommand.CanExecute(null));
        Assert.Equal("Ayesha's final pay is already approved. Void that pay run first to pay it again.", again.Error);
    }

    [Fact]
    public async Task AFinalPayApprovedEarlierStillPrintsItsPapers()
    {
        var again = Open();
        again.ApproveCommand.Execute(null);
        again.Open(Ayesha);
        again.PrintReason = true;

        Assert.True(again.IsRecorded);
        Assert.True(again.ShowsPapers);
        Assert.True(again.ShowsPrintReason);
        Assert.False(again.IsEditable);
        Assert.False(again.ApproveCommand.CanExecute(null));
        await again.PrintIrp5Command.ExecuteAsync(null);
        await again.PrintUi19Command.ExecuteAsync(null);
        await again.PrintServiceCertificateCommand.ExecuteAsync(null);
        Assert.Equal(["IRP5 Ayesha Patel", "UI-19 Ayesha Patel", "Certificate of service Ayesha Patel True"], _printed);

        Undo();

        Assert.False(again.IsRecorded);
        Assert.True(again.IsEditable);
        Assert.False(again.PrintIrp5Command.CanExecute(null));
        Assert.True(again.ApproveCommand.CanExecute(null));
    }

    [Fact]
    public void ClosingForACompanyChangeDropsTheDraft()
    {
        var window = Open();

        window.CloseForCompanyChange();

        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Null(window.Employee);
        Assert.Empty(window.Earnings);
        Assert.False(window.ApproveCommand.CanExecute(null));
    }
}
