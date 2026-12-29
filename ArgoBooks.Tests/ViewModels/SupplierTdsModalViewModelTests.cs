using ArgoBooks.Core.Data;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The TDS window on the design's sample shop, as screen T2 shows it on 15 January 2027.</summary>
public class SupplierTdsModalViewModelTests : ModalViewModelTestBase
{
    private static (SupplierTdsModalViewModel Window, CompanyData Data) Open(bool paid = true)
    {
        var data = new SupplierTdsBookTests().Sample(paid);
        var window = new SupplierTdsModalViewModel(() => data, () => SupplierTdsBookTests.Today, () => true);
        window.Open();
        return (window, data);
    }

    [Fact]
    public void Open_ShowsTheDesignsQuarter()
    {
        var (window, _) = Open();

        Assert.Equal(("2026-27", "Oct–Dec"), (window.TaxYears[window.TaxYearIndex], window.Quarters[window.QuarterIndex]));
        Assert.Equal("TAN PNED12345F", window.TanText);
        Assert.Equal(["450.00", "0.00", "630.00"], window.Bills.Select(b => b.Tds));
        Assert.Equal(["06-11-2026", "Under the limit", "06-01-2027"], window.Bills.Select(b => b.PaidToGovernment));
        Assert.Equal(("1,08,000.00", "1,080.00"), (window.BillsTotal, window.TdsTotal));
        Assert.Equal(["Paid", "Nothing taken", "Paid"], window.Months.Select(m => m.Status));
        Assert.Equal(["Nothing taken: no return needed", "Nothing taken: no return needed", "Ready", "Open"], window.Returns.Select(r => r.Status));
        Assert.Equal(("15-02-2027", "Not ready"), (window.Certificates.Single().GiveBy, window.Certificates.Single().Status));
    }

    [Fact]
    public void RecordPayment_ChecksTheChallan_ThenKeepsItWithOneUndo()
    {
        var (window, data) = Open(paid: false);
        window.Tab = 1;

        Assert.Equal(["Overdue", "Nothing taken", "Overdue"], window.Months.Select(m => m.Status));
        Assert.Equal("October 2026", window.DepositChoice?.Label);
        Assert.Equal("450.00", window.PaymentTax);
        window.PaymentDate = new DateTimeOffset(new DateTime(2026, 11, 6));
        window.BsrCode = "051030";
        window.ChallanNumber = "00287";
        window.RecordPaymentCommand.Execute(null);
        Assert.Equal("The BSR code is the 7 digits on the challan.", window.PaymentError);
        Assert.Null(data.SupplierTds);

        window.BsrCode = "0510308";
        window.RecordPaymentCommand.Execute(null);
        Assert.Null(window.PaymentError);
        var deposit = Assert.Single(data.SupplierTds!.Deposits);
        Assert.Equal((new DateTime(2026, 10, 1), 450m, "0510308", "00287"), (deposit.Month, deposit.Tax, deposit.BsrCode, deposit.ChallanNumber));
        Assert.Equal(["Overdue", "Nothing taken", "Paid"], window.Months.Select(m => m.Status));

        Undo();
        Assert.Empty(data.SupplierTds?.Deposits ?? []);
        Assert.Equal("Overdue", window.Months[^1].Status);
        Redo();
        Assert.Single(data.SupplierTds!.Deposits);
    }

    [Fact]
    public void MarkFiled_NeedsTheFifteenDigitToken()
    {
        var (window, data) = Open();
        window.Tab = 2;

        window.Returns[2].MarkFiledCommand.Execute(null);
        Assert.True(window.IsMarkingFiled);
        window.Token = "12345";
        window.SaveFiledCommand.Execute(null);
        Assert.Equal("The token number is the 15 digits the portal gives once it accepts the return.", window.FilingError);

        window.Token = "123456789012345";
        window.SaveFiledCommand.Execute(null);
        Assert.False(window.IsMarkingFiled);
        Assert.Equal(("Filed", "Filed 15-01-2027 · token 123456789012345"), (window.Returns[2].Status, window.Returns[2].Detail));
        Assert.Single(data.SupplierTds!.Returns);

        Undo();
        Assert.Equal("Ready", window.Returns[2].Status);
    }
}
