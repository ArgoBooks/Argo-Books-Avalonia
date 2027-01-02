using ArgoBooks.Core.Data;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The TDS window on the design's sample shop, as screen T2 shows it on 15 January 2027.</summary>
public class SupplierTdsModalViewModelTests : ModalViewModelTestBase
{
    public SupplierTdsModalViewModelTests() => Company.Settings.Localization.DateFormat = "DD/MM/YYYY";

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
        Assert.Equal(["06/11/2026", "Under the limit", "06/01/2027"], window.Bills.Select(b => b.PaidToGovernment));
        Assert.Equal(("1,08,000.00", "1,080.00"), (window.BillsTotal, window.TdsTotal));
        Assert.Equal(["Paid", "Nothing taken", "Paid"], window.Months.Select(m => m.Status));
        Assert.Equal(["Nothing taken: no return needed", "Nothing taken: no return needed", "Ready", "Open"], window.Returns.Select(r => r.Status));
        Assert.Equal(("15/02/2027", "Not ready"), (window.Certificates.Single().GiveBy, window.Certificates.Single().Status));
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
        Assert.Equal(("Filed", "Filed 15/01/2027 · token 123456789012345"), (window.Returns[2].Status, window.Returns[2].Detail));
        Assert.Single(data.SupplierTds!.Returns);

        Undo();
        Assert.Equal("Ready", window.Returns[2].Status);
    }

    private static (SupplierTdsModalViewModel Window, CompanyData Data) OpenTcs(bool paid = true)
    {
        var (data, _) = SalesTcsBookTests.Sample(paid);
        var window = new SupplierTdsModalViewModel(() => data, () => SupplierTdsBookTests.Today, () => true);
        window.Open();
        window.Tab = 4;
        return (window, data);
    }

    [Fact(DisplayName = "T3: the TCS tab shows the scrap sale, Form 143 ready, the invoice's totals and the certificate")]
    public void TcsTab_ShowsTheScrapSale()
    {
        var (window, _) = OpenTcs();

        Assert.True(window.ShowsTcsTab);
        var sale = Assert.Single(window.TcsSales);
        Assert.Equal(("20/12/2026", "Shivneri Scrap Traders", "AAKFS2210G", "Scrap", "50,400.00", "1,008.00", "06/01/2027"),
            (sale.Date, sale.Customer, sale.Pan, sale.Goods, sale.Sale, sale.Tcs, sale.PaidToGovernment));
        Assert.Equal("Ready", window.TcsReturnStatus);
        Assert.EndsWith("due 31/01/2027.", window.TcsFormLine);
        Assert.True(window.CanCreateTcsFile);
        Assert.Empty(window.TcsProblems);
        Assert.Equal(["Taxable value", "CGST 2.5%", "SGST 2.5%", "TCS 2% (scrap)", "Total"], window.TcsInvoiceTotals.Select(l => l.Name));
        Assert.Equal(["48,000.00", "1,200.00", "1,200.00", "1,008.00", "51,408.00"], window.TcsInvoiceTotals.Select(l => l.Amount));
        Assert.Equal(("Paid", "0510308", "00414"), (window.TcsMonths[^1].Status, window.TcsMonths[^1].Bsr, window.TcsMonths[^1].Challan));
        var certificate = Assert.Single(window.TcsCertificates);
        Assert.Equal(("Shivneri Scrap Traders", "1,008.00", "15/02/2027", "Not ready"), (certificate.Supplier, certificate.Tds, certificate.GiveBy, certificate.Status));
    }

    [Fact]
    public void TcsTab_IsHiddenWithoutTcsSales()
    {
        var (window, _) = Open();

        Assert.False(window.ShowsTcsTab);
    }

    [Fact]
    public void RecordTcsPayment_ThenMarkForm143Filed_WithOneUndoEach()
    {
        var (window, data) = OpenTcs(paid: false);

        Assert.Equal("Overdue", window.TcsMonths[^1].Status);
        Assert.Equal("1,008.00", window.TcsPaymentTax);
        Assert.Equal("Needs fixing", window.TcsReturnStatus);
        Assert.Equal(["TCS for December 2026 isn't recorded as paid."], window.TcsProblems);
        window.TcsPaymentDate = new DateTimeOffset(new DateTime(2027, 1, 6));
        window.TcsBsrCode = "0510308";
        window.TcsChallanNumber = "00414";
        window.TcsPaymentTax = "1,008.50";
        window.RecordTcsPaymentCommand.Execute(null);
        Assert.Equal("Enter the TCS paid in whole rupees.", window.TcsPaymentError);

        window.TcsPaymentTax = "1,008";
        window.RecordTcsPaymentCommand.Execute(null);
        Assert.Null(window.TcsPaymentError);
        var deposit = Assert.Single(data.SupplierTds!.TcsDeposits);
        Assert.Equal((new DateTime(2026, 12, 1), 1_008m, "00414"), (deposit.Month, deposit.Tax, deposit.ChallanNumber));
        Assert.Empty(data.SupplierTds.Deposits);
        Assert.Equal(("Paid", "Ready"), (window.TcsMonths[^1].Status, window.TcsReturnStatus));

        window.StartTcsFiledCommand.Execute(null);
        Assert.True(window.IsMarkingTcsFiled);
        window.Token = "482915630988315";
        window.SaveTcsFiledCommand.Execute(null);
        Assert.False(window.IsMarkingTcsFiled);
        Assert.Equal(("Filed", "Filed 15/01/2027 · token 482915630988315"), (window.TcsReturnStatus, window.TcsReturnDetail));
        Assert.Equal("Ready", window.TcsCertificates.Single().Status);
        Assert.Empty(data.SupplierTds.Returns);

        Undo();
        Assert.Equal("Ready", window.TcsReturnStatus);
        Undo();
        Assert.Empty(data.SupplierTds?.TcsDeposits ?? []);
        Assert.Equal("Overdue", window.TcsMonths[^1].Status);
    }
}
