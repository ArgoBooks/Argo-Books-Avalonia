using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Pay PMT-06 window for a quarterly filer whose October credit pays part of its tax.</summary>
public class GstPaymentWindowTests : ModalViewModelTestBase
{
    [Fact]
    public void Pmt06_LinesAddUpToTheCashToPay()
    {
        var data = Sample.Shop(SalesTaxFrequency.Quarterly);
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        Sample.Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Sample.Purchase(data, new DateTime(2026, 10, 6), 20_000m, "IN:cgst-sgst-18");
        var entry = GstReturnList.For(data, Sample.Reg(data), new DateTime(2026, 4, 1), Sample.Today, Sample.Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == "pmt-06" && e.Return.PeriodStart.Month == 10);
        var window = new GstFileModalViewModel(() => data, Sample.Rules);

        window.Open(entry);

        Assert.Equal("Pay PMT-06 Oct 2026", window.Title);
        Assert.Equal(["Tax owed", "Paid with credit"], window.Lines.Select(l => l.Label));
        Assert.Contains("18,000", window.Lines[0].Amount);
        Assert.Contains("3,600", window.Lines[1].Amount);
        Assert.Contains("14,400", window.NetText);
    }
}
