using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Record what you paid on the sample shop's pay runs to December 2026, on 2 January 2027 with everything before December paid.</summary>
public class IndiaRemittanceModalViewModelTests : ModalViewModelTestBase, IDisposable
{
    private static readonly DateTime Today = new(2027, 1, 2);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-p8-" + Guid.NewGuid().ToString("N"));
    private readonly IndiaPayrollRateService _rates;
    private readonly CompanyData _shop;

    public IndiaRemittanceModalViewModelTests()
    {
        _rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        _shop = IndiaSampleYear.Shop(_rates);
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
        Company.Settings.Localization.DateFormat = "DD/MM/YYYY";
    }

    public new void Dispose()
    {
        base.Dispose();
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, true);
    }

    private IndiaRemittanceModalViewModel Open(bool premium = true)
    {
        var window = new IndiaRemittanceModalViewModel(() => _shop, () => Today, () => premium, _rates);
        window.Open();
        return window;
    }

    [Fact]
    public void Open_ShowsDecembersPaymentsAndTheYearsProfessionalTax()
    {
        var window = Open();

        Assert.True(window.IsPayDuesOpen);
        Assert.Equal(
            ["EPFO · Provident Fund · December 2026", "ESIC · ESI · December 2026", "Income Tax · TDS on salaries · December 2026",
             "Labour Welfare Fund · Maharashtra · July–December 2026", "Professional Tax · Maharashtra · 2026-27 so far"],
            window.PayDueCards.Select(c => c.Title));
        IndiaPaymentCard pf = window.PayDueCards[0];
        Assert.Equal(("₹26,608.00", "Due 15 January 2027"), (pf.AmountText, pf.StatusText));
        Assert.Equal("PF 20,843.00 · Admin 532.00 · Pension 4,701.00 · EDLI 532.00", pf.Breakdown);
        Assert.Equal(("Download ECR file", "TRRN"), (pf.FileButton, pf.ReferenceLabel));
        Assert.True(pf.AsksForReference);
        Assert.Equal("Employees 425.00 · Your share 1,835.00", window.PayDueCards[1].Breakdown);
        Assert.True(window.PayDueCards[2].AsksForChallan);

        IndiaPaymentCard pt = window.PayDueCards[4];
        Assert.Equal(("₹9,200.00", "Due with the yearly return by 15 March 2027"), (pt.AmountText, pt.StatusText));
        Assert.Equal("Taken so far 7,200.00 · Still to take 2,000.00", pt.Breakdown);
        Assert.False(pt.CanRecord);
    }

    [Fact]
    public void RecordingTds_NeedsTheChallan_ThenPaysIt_AndUndoes()
    {
        var window = Open();
        var recorded = 0;
        window.Recorded += (_, _) => recorded++;
        IndiaPaymentCard tds = window.PayDueCards[2];

        tds.BsrCode = "05103";
        tds.RecordCommand.Execute(null);
        Assert.Equal("The BSR code is the 7 digits on the challan.", tds.Error);

        tds.BsrCode = "0510308";
        tds.ChallanSerial = "004120";
        tds.RecordCommand.Execute(null);
        Assert.Equal("The challan no. is up to 5 digits on the challan.", tds.Error);

        tds.ChallanSerial = "00412";
        tds.RecordCommand.Execute(null);
        Assert.Equal(1, recorded);
        IndiaPaymentCard paid = window.PayDueCards[2];
        Assert.True(paid.IsRecorded);
        Assert.Equal("Paid 02/01/2027 · BSR 0510308 · Challan 00412", paid.StatusText);
        Assert.Equal("00412", IndiaSalaryTdsReturns.Challan(_shop, new DateTime(2026, 12, 1))!.ChallanNumber);

        Undo();
        Assert.False(window.PayDueCards[2].IsRecorded);
        Assert.Null(IndiaSalaryTdsReturns.Challan(_shop, new DateTime(2026, 12, 1)));
        Assert.Equal(2, recorded);

        Redo();
        Assert.True(window.PayDueCards[2].IsRecorded);
    }

    [Fact]
    public void RecordingPf_KeepsTheTrrn_AndChecksTheDate()
    {
        var window = Open();
        IndiaPaymentCard pf = window.PayDueCards[0];

        pf.PaidOn = new DateTimeOffset(Today.AddDays(1));
        pf.RecordCommand.Execute(null);
        Assert.Equal("The day you paid can't be after today.", pf.Error);

        pf.PaidOn = new DateTimeOffset(Today);
        pf.Reference = "2051312000456";
        pf.RecordCommand.Execute(null);

        Assert.Equal("Paid 02/01/2027 · TRRN 2051312000456", window.PayDueCards[0].StatusText);
        Assert.Equal("2051312000456", Assert.Single(_shop.IndiaPayrollFilings!.Payments, p => p.AgencyId == "epfo" && p.PeriodEnd == new DateTime(2026, 12, 31)).Reference);
        Assert.True(IndiaMonthlyReturns.For(_shop, IndiaPayrollReturnKind.Ecr, new DateTime(2026, 12, 1))!.IsFiled);
    }

    [Fact]
    public void ADueDatesRowForTheBusinesssOwnTax_ShowsItsCard()
    {
        var window = new IndiaRemittanceModalViewModel(() => _shop, () => Today, () => true, _rates);
        DueDateItem own = new IndiaBusinessProfessionalTaxDueDates(_rates).DueDates(new DueDateQuery(_shop, Today, new DateTime(2027, 3, 31))).Single();

        window.OpenFor(new DueDateRow([own], Today));

        IndiaPaymentCard card = window.PayDueCards.Last();
        Assert.Equal("Professional Tax on your business · Maharashtra PTEC · 2026-27", card.Title);
        Assert.Equal(("₹2,500.00", "Receipt no."), (card.AmountText, card.ReferenceLabel));
        Assert.DoesNotContain(Open().PayDueCards, c => c.Owed.AgencyId == "pt-own:MH");
    }

    [Fact]
    public void WithoutPremium_TheFileButtonAsksToUpgrade()
    {
        var window = Open(premium: false);

        window.PayDueCards[0].DownloadFileCommand.Execute(null);

        Assert.Equal(string.Empty, window.StatusMessage);
    }
}
