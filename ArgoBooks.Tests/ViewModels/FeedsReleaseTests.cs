using System.Net;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>While the feed switch is off, nothing of Square, Wise or Qonto shows or runs.</summary>
public class FeedsReleaseTests : ModalViewModelTestBase, IDisposable
{
    private readonly bool _wasReady = FeedsRelease.Ready;
    private readonly bool _wasWiseReady = FeedsRelease.WiseSignInReady;

    public new void Dispose()
    {
        FeedsRelease.Ready = _wasReady;
        FeedsRelease.WiseSignInReady = _wasWiseReady;
        base.Dispose();
    }

    private sealed class Recording : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"success\":true,\"data\":{}}") });
        }
    }

    private (bool Square, bool Wise, bool Qonto) TabsFor(string country)
    {
        Company.Settings.Company.Country = country;
        var vm = new SettingsModalViewModel();
        return (vm.IsSquareTabVisible, vm.IsWiseTabVisible, vm.IsQontoTabVisible);
    }

    [Fact]
    public void SwitchedOff_NoTabShowsInAnyCountry()
    {
        FeedsRelease.Ready = false;
        foreach (var country in new[] { "France", "Canada", "Germany", "United Kingdom" })
            Assert.Equal((false, false, false), TabsFor(country));
    }

    [Fact]
    public void SwitchedOn_EachTabShowsWhereTheProviderWorks()
    {
        FeedsRelease.Ready = true;
        Assert.Equal((true, true, true), TabsFor("France"));
        Assert.Equal((true, true, false), TabsFor("Canada"));
        Assert.Equal((false, true, true), TabsFor("Germany"));
        Assert.Equal((false, true, false), TabsFor("India"));
    }

    [Fact]
    public void SwitchedOff_WiseShowsOnlyTheStatementFileUntilWiseSignsAPartnership()
    {
        FeedsRelease.WiseSignInReady = false;
        var wise = new BankFeedViewModel(BankFeedProvider.Wise);
        Assert.False(wise.CanSignIn);
        Assert.False(wise.ShowsConnect);
        Assert.Equal("Import a statement file", wise.FileImportHeading);
        Assert.True(new BankFeedViewModel(BankFeedProvider.Qonto).ShowsConnect);
    }

    private void AddWiseEuroLine()
    {
        Company.Settings.Integrations.Wise.Accounts.Add(new BankFeedAccount { Id = "EUR", BankName = "EUR balance", Name = "Wise EUR", Currency = "EUR" });
        Company.BankImportSessions.Add(new BankImportSession
        {
            Id = "wise-eur",
            SourceFileName = "statement.csv",
            FeedAccountId = "wise:EUR",
            Lines = [new BankStatementLine { Id = "L1", Date = new DateTime(2027, 1, 2), Description = "Card payment Typewerk", Amount = -84.00m, Currency = "EUR" }]
        });
    }

    [Fact]
    public void SwitchedOff_BankMatchingHasNoFeedAccountAndNoRecordAsExpense()
    {
        AddWiseEuroLine();
        FeedsRelease.Ready = false;
        var vm = new BankMatchingPageViewModel();
        Assert.DoesNotContain(vm.Accounts, a => a.Id == "wise:EUR");
        Assert.All(vm.Lines, row => Assert.False(row.CanRecordAsExpense));

        FeedsRelease.Ready = true;
        vm = new BankMatchingPageViewModel();
        Assert.Contains(vm.Accounts, a => a.Id == "wise:EUR");
        Assert.True(vm.Lines.Single().CanRecordAsExpense);
    }

    [Fact]
    public void SwitchedOff_AnIgnoredPayoutShowsNoReason()
    {
        var payout = new BankStatementLine
        {
            Id = "L2", Date = new DateTime(2027, 1, 2), Description = "STRIPE PAYOUT", Amount = 1520.13m, MatchStatus = BankLineMatchStatus.Ignored,
            StripePayoutId = "po_1", IgnoreReason = "Stripe payout (already imported)"
        };
        var conversion = new BankStatementLine
        {
            Id = "L3", Date = new DateTime(2027, 1, 2), Description = "Converted 3,000.00 EUR to 2,583.60 GBP", Amount = -3000m,
            MatchStatus = BankLineMatchStatus.Ignored, TransferAccountId = "wise:GBP"
        };

        FeedsRelease.Ready = false;
        Assert.Equal(("-", "-"), (new BankLineRow(payout, null).MatchedDisplay, new BankLineRow(conversion, null).MatchedDisplay));

        FeedsRelease.Ready = true;
        Assert.Equal(("Stripe payout (already imported)", "Moved to Wise GBP"),
            (new BankLineRow(payout, null).MatchedDisplay, new BankLineRow(conversion, null).MatchedDisplay));
    }

    [Fact]
    public async Task SwitchedOff_NoSyncReachesArgorobots()
    {
        FeedsRelease.Ready = false;
        var square = Company.Settings.Integrations.Square;
        square.Connected = true;
        square.ConnectionToken = "fc_test";
        square.Locations.Add(new SquareLocationSetting { Id = "L1", Name = "Fort Street", Timezone = "America/Vancouver" });
        var qonto = Company.Settings.Integrations.Qonto;
        qonto.Connected = true;
        qonto.ConnectionToken = "fc_test2";
        qonto.Accounts.Add(new BankFeedAccount { Id = "acc-1", Name = "Qonto principal", Currency = "EUR" });

        var handler = new Recording();
        var api = new FeedApiClient(new HttpClient(handler));
        await SquareFeedSchedule.RunAsync(Company, api);
        await QontoFeedSchedule.RunAsync(Company, api);
        await App.RunFeedScheduleAsync();

        Assert.Equal(0, handler.Calls);
        Assert.Empty(square.SyncHistory);
        Assert.Empty(qonto.SyncHistory);
        Assert.Empty(Company.BankImportSessions);
    }
}
