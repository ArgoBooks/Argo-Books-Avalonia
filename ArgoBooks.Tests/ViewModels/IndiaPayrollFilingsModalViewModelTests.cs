using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Payroll filings window on the sample shop's pay runs to December 2026, as screen P9 shows it in January 2027.</summary>
public class IndiaPayrollFilingsModalViewModelTests : ModalViewModelTestBase
{
    public IndiaPayrollFilingsModalViewModelTests() => Company.Settings.Localization.DateFormat = "DD/MM/YYYY";

    private readonly IndiaPayrollFilingsTests _sample = new();

    private (IndiaPayrollFilingsModalViewModel Window, CompanyData Data) Open(bool challans = true, bool premium = true)
    {
        CompanyData data = _sample.Shop(challans);
        var window = new IndiaPayrollFilingsModalViewModel(() => data, () => IndiaPayrollFilingsTests.Today, () => premium, _sample.Rates());
        window.Open(1);
        return (window, data);
    }

    [Fact]
    public void Open_ShowsEachQuarterOfTheYear()
    {
        var (window, _) = Open();

        Assert.Equal("2026-27", window.PayrollTaxYear);
        Assert.Equal(["Overdue", "Overdue", "Ready", "Waiting for the format"], window.SalaryTdsQuarters.Select(q => q.Status));
        Assert.Equal(("7,51,505.00", "24,375.00", "24,375.00"), (window.SalaryTdsQuarters[2].Paid, window.SalaryTdsQuarters[2].Taken, window.SalaryTdsQuarters[2].Deposited));
        Assert.True(window.SalaryTdsQuarters[2].CanCreateFile);
        Assert.True(window.IsWaitingForFormat);
        Assert.Equal(["April 2026", "May 2026", "June 2026", "July 2026", "August 2026", "September 2026"], window.ChallanMonths.Select(m => m.Label));
    }

    [Fact]
    public void MarkFiled_NeedsTheFifteenDigitToken_ThenUndoes()
    {
        var (window, data) = Open();

        window.SalaryTdsQuarters[2].MarkFiledCommand.Execute(null);
        window.Token = "12345";
        window.SaveFiledCommand.Execute(null);
        Assert.Equal("The token number is the 15 digits the portal gives once it accepts the return.", window.FilingError);

        window.Token = "482915631204477";
        window.SaveFiledCommand.Execute(null);
        Assert.False(window.IsMarkingFiled);
        Assert.Equal(("Filed 12/01/2027", "Token 482915631204477"), (window.SalaryTdsQuarters[2].Status, window.SalaryTdsQuarters[2].StatusDetail));

        Undo();
        Assert.Null(IndiaSalaryTdsReturns.Filed(data, 2026, TdsQuarter.Q3));
        Assert.Equal("Ready", window.SalaryTdsQuarters[2].Status);
    }

    [Fact]
    public void AQuarterFiledOutsideArgoBooks_CanBeMarkedFiled_ThoughItsChallansAreMissing()
    {
        var (window, data) = Open(challans: false);

        IndiaSalaryTdsQuarterRow december = window.SalaryTdsQuarters[2];
        Assert.Equal(("Needs fixing", false, true), (december.Status, december.CanCreateFile, december.CanMarkFiled));

        december.MarkFiledCommand.Execute(null);
        window.Token = "482915631204477";
        window.SaveFiledCommand.Execute(null);
        Assert.NotNull(IndiaSalaryTdsReturns.Filed(data, 2026, TdsQuarter.Q3));
    }

    [Fact]
    public void SaveChallan_ChecksTheBsrCode_ThenKeepsIt()
    {
        var (window, data) = Open(challans: false);
        window.ChallanMonth = window.ChallanMonths.Single(m => m.Label == "October 2026");

        window.ChallanPaidOn = new DateTimeOffset(new DateTime(2026, 11, 6));
        window.ChallanBsrCode = "051030";
        window.ChallanSerial = "00296";
        window.SaveChallanCommand.Execute(null);
        Assert.Equal("The BSR code is the 7 digits on the challan.", window.ChallanError);

        window.ChallanBsrCode = "0510308";
        window.SaveChallanCommand.Execute(null);
        Assert.Null(window.ChallanError);
        AssertOctobersChallan(data);
        Assert.DoesNotContain(window.ChallanMonths, m => m.Label == "October 2026");
    }

    [Fact]
    public void Yearly_ShowsTheStatementsAndMaharashtrasReturns()
    {
        var (window, data) = Open();
        window.PayrollFilingsTab = 2;

        Assert.Equal(
            ["Salary and tax statements (Form 130 Part C)", "Professional Tax return, Maharashtra (Form III)", "Labour Welfare Fund return, Maharashtra (Form A-1)"],
            window.YearlyFilings.Select(f => f.Title));
        // The earliest period not yet filed comes first, so January to June shows until it is marked.
        Assert.Equal(("January–June 2026 · due 30/07/2026 · ₹500", "Overdue"), (window.YearlyFilings[2].Detail, window.YearlyFilings[2].Status));
        Assert.Equal("July–December 2026 · due 30/01/2027", window.YearlyFilings[2].Note.Split('\n')[0]);

        window.YearlyFilings[2].ViewWorksheetCommand.Execute(null);
        Assert.True(window.ShowsWorksheet);
        Assert.Equal("Labour Welfare Fund return, Maharashtra (Form A-1)", Assert.Single(window.Worksheets).Title);
        window.CloseWorksheetCommand.Execute(null);

        window.YearlyFilings[2].MarkFiledCommand.Execute(null);
        window.SaveReturnFiledCommand.Execute(null);
        Assert.Equal(("July–December 2026 · due 30/01/2027 · ₹500", "Ready"), (window.YearlyFilings[2].Detail, window.YearlyFilings[2].Status));
        Assert.Equal("January–June 2026 · filed 12/01/2027", window.YearlyFilings[2].Note.Split('\n')[0]);
        Assert.Single(data.IndiaPayrollFilings!.Returns);
    }

    private static void AssertOctobersChallan(CompanyData data)
    {
        var challan = IndiaSalaryTdsReturns.Challan(data, new DateTime(2026, 10, 1))!;
        Assert.Equal((new DateTime(2026, 11, 6), "0510308", "00296"), (challan.PaidOn, challan.BsrCode, challan.ChallanNumber));
    }
}
