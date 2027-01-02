using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn.India;
using ArgoBooks.Tests.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>India's Tax Return Summary window on Deshmukh Traders' books, as design screens I1 and I2 show them on 15 January 2027.</summary>
public class IndiaTaxSummaryModalViewModelTests : ModalViewModelTestBase
{
    public IndiaTaxSummaryModalViewModelTests() => Company.Settings.Localization.DateFormat = "DD/MM/YYYY";

    private async Task<(IndiaTaxSummaryModalViewModel Window, CompanyData Data)> OpenAsync()
    {
        UseNoExchangeRates();
        var data = TaxSummaryIndiaTests.Deshmukh();
        await TaxSummaryIndiaTests.UseRatesAsync(data, 2027);
        var window = new IndiaTaxSummaryModalViewModel(() => data, () => TaxSummaryIndiaTests.Today);
        window.Open();
        return (window, data);
    }

    [Fact]
    public async Task Open_ShowsTheI1BusinessIncomeAsTheDesignWritesIt()
    {
        var (window, _) = await OpenAsync();

        Assert.True(window.IsOpen);
        Assert.True(window.ShowsFigures);
        Assert.Equal("2026-27 · so far", window.SelectedYearChoice?.Name);
        Assert.Equal("ITR-4 (Sugam), presumptive scheme: your turnover is under ₹3 crore and 96% of it came in by bank, UPI or card, "
            + "so you can declare 6% of it as profit (8% of cash sales) and skip full accounts.", window.FormText);
        var business = window.Sections[0];
        Assert.Equal("Business income (presumptive, was section 44AD)", business.Title);
        Assert.Equal(("So far", "Full year, estimate"), (business.SoFarHeading, business.FullYearHeading));
        Assert.Equal(
        [
            ("E1a", "Turnover by bank, UPI, card or cheque", "1,78,94,400.00", "2,40,00,000.00"),
            ("E1b", "Turnover in cash", "7,45,600.00", "10,00,000.00"),
            ("E2a", "Profit at 6% of non-cash turnover", "10,73,664.00", "14,40,000.00"),
            ("E2b", "Profit at 8% of cash turnover", "59,648.00", "80,000.00"),
            ("E2c", "Business income", "11,33,312.00", "15,20,000.00"),
        ], business.Lines.Select(l => (l.Number, l.Name, l.SoFar, l.FullYear)));
        Assert.Equal("You can declare more than this, not less.", business.Lines[^1].Detail);
        Assert.Equal("Enter these in the income tax e-filing portal's ITR-4 with your return. Due 31 August 2027.", window.FooterText);
        Assert.True(window.CanDownload);
    }

    [Fact]
    public async Task Open_ShowsTheParticularsWithCashInHandToType_AndTheTax()
    {
        var (window, _) = await OpenAsync();

        var particulars = window.Sections.Single(s => s.Title == "Financial details at year end");
        Assert.False(particulars.HasHeadings);
        Assert.Equal(["3,08,500.00", "38,60,000.00", "4,12,000.00", "6,84,200.00"], particulars.Lines.Take(4).Select(l => l.SoFar));
        var cash = particulars.Lines[^1];
        Assert.True(cash.IsEditable);
        Assert.Equal("42,300.00", cash.EditText);

        var tax = window.Sections[^1];
        Assert.True(tax.ShowsRegime);
        Assert.Equal(
        [
            ("Total income", "15,20,000.00"),
            ("Tax", "1,08,000.00"),
            ("Health and education cess (4%)", "4,320.00"),
            ("Tax for the year", "1,12,320.00"),
            ("Advance tax paid", "0.00"),
            ("Still to pay", "1,12,320.00"),
        ], tax.Lines.Select(l => (l.Name, l.FullYear)));
    }

    [Fact]
    public async Task AdvanceTax_ShowsTheI2DateAndChallan()
    {
        var (window, _) = await OpenAsync();

        window.OpenAdvanceTax();

        Assert.True(window.IsAdvanceTab);
        Assert.Equal("You'll owe about ₹1,12,320 for 2026-27. That's over ₹10,000, so it's paid during the year. "
            + "With the presumptive scheme you can pay it all by 15 March 2027.", window.AdvanceTaxIntro);
        Assert.Equal([new IndiaAdvanceTaxRowViewModel("15/03/2027", "1,12,320.00 (100%)", "0.00", "1,12,320.00")], window.AdvanceTaxRows);
        Assert.Equal("Pay with challan 280N on the e-filing portal under e-Pay Tax: choose the Income Tax Act 2025, then Advance Tax (100) for 2026-27.",
            window.ChallanText);
    }

    [Fact]
    public async Task RecordPayment_ChecksTheChallan_CountsThePayment_AndUndoTakesItOff()
    {
        var (window, data) = await OpenAsync();
        window.PaymentDate = new DateTimeOffset(new DateTime(2027, 1, 10));
        window.PaymentAmount = "50,000";
        window.BsrCode = "12345";
        window.ChallanNumber = "123";

        window.RecordPaymentCommand.Execute(null);

        Assert.Equal("The BSR code is the 7 digits on the challan.", window.PaymentError);
        Assert.Empty(data.TaxSummaryYears.Single(y => y.Year == 2027).AdvanceTaxPayments);

        window.BsrCode = "0510308";
        window.RecordPaymentCommand.Execute(null);

        Assert.Null(window.PaymentError);
        var payment = Assert.Single(data.TaxSummaryYears.Single(y => y.Year == 2027).AdvanceTaxPayments);
        Assert.Equal((new DateTime(2027, 1, 10), 50_000m, "0510308", "123"), (payment.Date, payment.Amount, payment.BsrCode, payment.ChallanNumber));
        Assert.Equal(("50,000.00", "62,320.00"), (window.AdvanceTaxRows[0].Paid, window.AdvanceTaxRows[0].StillToPay));
        Assert.Equal("10/01/2027: ₹50,000, BSR code 0510308, challan no. 123", Assert.Single(window.Payments).Text);

        window.CloseCommand.Execute(null);
        Undo();

        Assert.Empty(data.TaxSummaryYears.Single(y => y.Year == 2027).AdvanceTaxPayments);
    }

    [Fact]
    public async Task AYearTheRulesDontCoverYet_SaysSoInsteadOfShowingAnEmptyWindow()
    {
        UseNoExchangeRates();
        var data = TaxSummaryIndiaTests.Deshmukh();
        await TaxSummaryIndiaTests.UseRatesAsync(data, 2027);
        var window = new IndiaTaxSummaryModalViewModel(() => data, () => new DateTime(2027, 4, 10));

        window.Open();

        Assert.False(window.ShowsFigures);
        Assert.True(window.ShowsMissingRules);
        Assert.Equal("India's income tax rules for 2027-28 aren't in Argo Books yet. Update Argo Books to see this year.", window.MissingRulesText);
    }

    [Fact]
    public async Task Pdf_PrintsTheSoFarFiguresAndTheYearsTax()
    {
        var (_, data) = await OpenAsync();
        var summary = IndiaIncomeTax.Build(data, 2027, TaxSummaryIndiaTests.Today);

        var pdf = IndiaTaxSummaryModalViewModel.ForPdf(summary, data.TaxSummaryYears.Single(y => y.Year == 2027));

        Assert.Equal("ITR-4-2026-27.pdf", TaxSummaryPdfRenderer.FileName(pdf));
        var lines = pdf.Sections.SelectMany(s => s.Lines).ToDictionary(l => l.Line.Code, l => l.Amount);
        Assert.Equal((11_33_312m, 1_12_320m), (lines["INbizIncome"], lines["INtaxForYear"]));
        Assert.NotEmpty(TaxSummaryPdfRenderer.Render(pdf, new CompanyInfo { Name = "Deshmukh Traders" }));
    }
}
