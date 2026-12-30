using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Payroll filings window's Monthly tab on the sample shop's pay runs, on 2 January 2027 with everything before December paid.</summary>
public class IndiaPayrollFilingsMonthlyTests : ModalViewModelTestBase, IDisposable
{
    private static readonly DateTime Today = new(2027, 1, 2);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-p9m-" + Guid.NewGuid().ToString("N"));
    private readonly IndiaPayrollRateService _rates;
    private readonly CompanyData _shop;

    public IndiaPayrollFilingsMonthlyTests()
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

    private IndiaPayrollFilingsModalViewModel Open()
    {
        var window = new IndiaPayrollFilingsModalViewModel(() => _shop, () => Today, () => true, _rates);
        window.Open(0);
        return window;
    }

    [Fact]
    public void Open_ListsEachMonthLatestFirst_WithDecembersFilesReady()
    {
        var window = Open();

        Assert.Equal(9, window.FilingMonths.Count);
        IndiaFilingMonthRow december = window.FilingMonths[0];
        Assert.Equal("December 2026", december.Month);
        Assert.Equal(("ECR ready · due 15/01/2027", "Contribution file ready · due 15/01/2027"), (december.Pf.Text, december.Esi.Text));
        Assert.True(december.Pf.IsReady);
        Assert.Equal("Filed 14/12/2026", window.FilingMonths[1].Pf.Text);

        Assert.Equal("Preview December's ECR", window.EcrPreviewTitle);
        Assert.Equal(6, window.EcrPreview.Count);
        Assert.Contains("100987654321#~#Vikas More#~#21290#~#17032#~#17032#~#17032#~#2044#~#1419#~#625#~#1#~#0", window.EcrPreview);
        Assert.Equal(["3415678901,Sneha Joshi,31,15500,0,", "3412233445,Amit Shinde,31,12400,0,", "3412345678,Vikas More,30,17032,0,", "3419988776,Meena Gaikwad,31,11500,0,"],
            window.EsiPreview);
        Assert.Contains("choose wage month 12/2026", window.PfHowToFile);
        Assert.True(window.EsiLayoutUnchecked);
    }

    [Fact]
    public void MarkAsFiled_KeepsTheTrrn_ThenUndoes()
    {
        var window = Open();

        window.FilingMonths[0].Pf.MarkFiledCommand.Execute(null);
        Assert.Equal(("Mark December 2026's ECR as filed", "TRRN"), (window.MarkingMonthTitle, window.MonthReferenceLabel));
        window.MonthFiledOn = new DateTimeOffset(Today.AddDays(3));
        window.SaveMonthFiledCommand.Execute(null);
        Assert.Equal("The day you filed can't be after today.", window.MonthFilingError);

        window.MonthFiledOn = new DateTimeOffset(Today);
        window.MonthReference = "2051312000999";
        window.SaveMonthFiledCommand.Execute(null);

        Assert.False(window.IsMarkingMonthFiled);
        Assert.Equal("Filed 02/01/2027 · TRRN 2051312000999", window.FilingMonths[0].Pf.Text);
        Assert.True(window.FilingMonths[0].Esi.IsReady);

        Undo();
        Assert.Null(_shop.IndiaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == IndiaPayrollReturnKind.Ecr));
        Assert.Equal("ECR ready · due 15/01/2027", window.FilingMonths[0].Pf.Text);
    }

    [Fact]
    public void MarkAsNotFiled_TakesAMistakenMarkAway_ThenUndoes()
    {
        var window = Open();
        window.FilingMonths[0].Esi.MarkFiledCommand.Execute(null);
        window.MonthReference = "33000123450001";
        window.SaveMonthFiledCommand.Execute(null);

        IndiaFilingSide esi = window.FilingMonths[0].Esi;
        Assert.True(esi.CanMarkNotFiled);
        // November counts as filed because its payment was recorded, so there is no mark to take away.
        Assert.False(window.FilingMonths[1].Esi.CanMarkNotFiled);

        esi.UnmarkFiledCommand.Execute(null);
        Assert.Equal("Contribution file ready · due 15/01/2027", window.FilingMonths[0].Esi.Text);
        Assert.True(window.FilingMonths[0].Esi.IsReady);
        Assert.Null(_shop.IndiaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == IndiaPayrollReturnKind.EsiContributions));

        Undo();
        Assert.Equal("Filed 02/01/2027 · Challan 33000123450001", window.FilingMonths[0].Esi.Text);
    }
}
