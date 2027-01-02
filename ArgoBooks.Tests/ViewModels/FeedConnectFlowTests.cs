using System.Net;
using System.Text;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Connecting a feed: the provider page opens, argorobots.com is asked until the business finishes, and the connection is kept or explained.</summary>
public class FeedConnectFlowTests : ModalViewModelTestBase, IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 4, 8, 12, 0);
    private readonly bool _wasReady = FeedsRelease.Ready;

    public FeedConnectFlowTests() => FeedsRelease.Ready = true;

    public new void Dispose()
    {
        FeedsRelease.Ready = _wasReady;
        base.Dispose();
    }

    /// <summary>Answers each endpoint from a queue of answers for it and keeps what was asked.</summary>
    private sealed class Site : HttpMessageHandler
    {
        private readonly Dictionary<string, Queue<(HttpStatusCode, string)>> _answers = [];

        public List<HttpRequestMessage> Requests { get; } = [];

        public Site Answer(string endpoint, HttpStatusCode status, string body)
        {
            if (!_answers.TryGetValue(endpoint, out var queue))
                _answers[endpoint] = queue = new Queue<(HttpStatusCode, string)>();
            queue.Enqueue((status, body));
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            var endpoint = request.RequestUri!.AbsolutePath.Split('/').Last();
            var queue = _answers[endpoint];
            var (status, body) = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }

        public IEnumerable<HttpRequestMessage> To(string endpoint) => Requests.Where(r => r.RequestUri!.AbsolutePath.EndsWith("/" + endpoint));
    }

    private const string Started = """{"success":true,"authorize_url":"https://wise.example/authorize?state=s1","poll_token":"fp_1","expires_in":1800}""";

    private (BankFeedViewModel Vm, List<string> Opened) Wise(Site site)
    {
        var opened = new List<string>();
        var vm = new BankFeedViewModel(BankFeedProvider.Wise)
        {
            ApiFactory = () => new FeedApiClient(new HttpClient(site)),
            OpenUrl = opened.Add,
            Clock = () => Now,
            PollInterval = TimeSpan.Zero
        };
        vm.Refresh(Company, Now);
        return (vm, opened);
    }

    [Fact]
    public async Task WhenArgorobotsHasNoAppForTheProvider_TheButtonSaysSoPlainly()
    {
        var site = new Site().Answer("connect.php", HttpStatusCode.ServiceUnavailable,
            """{"success":false,"message":"Connecting to Square isn't available yet.","errorCode":"PROVIDER_NOT_CONFIGURED"}""");
        var opened = new List<string>();
        var square = new SquareFeedViewModel { ApiFactory = () => new FeedApiClient(new HttpClient(site)), OpenUrl = opened.Add, PollInterval = TimeSpan.Zero };
        square.Refresh(Company, Now);

        await square.ConnectCommand.ExecuteAsync(null);

        Assert.Equal("Connecting to Square isn't available yet. Please try again after the next Argo Books update.", square.ConnectError);
        Assert.Equal(FeedConnectionState.NotConnected, square.State);
        Assert.Empty(opened);
        Assert.False(Company.Settings.Integrations.Square.Connected);
    }

    [Fact]
    public async Task AllowingAccess_OpensTheProviderPage_WaitsForTheConsent_AndKeepsTheConnection()
    {
        var site = new Site()
            .Answer("connect.php", HttpStatusCode.OK, Started)
            .Answer("status.php", HttpStatusCode.OK, """{"success":true,"status":"pending"}""")
            .Answer("status.php", HttpStatusCode.OK, """{"success":true,"status":"connected","connection_token":"fc_wise"}""");
        var (vm, opened) = Wise(site);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(["https://wise.example/authorize?state=s1"], opened);
        Assert.Equal(2, site.To("status.php").Count());
        Assert.All(site.To("status.php"), r => Assert.Equal("fp_1", r.Headers.Authorization!.Parameter));
        var wise = Company.Settings.Integrations.Wise;
        Assert.Equal((true, "fc_wise", (DateTime?)Now.Date, (DateTime?)Now.Date), (wise.Connected, wise.ConnectionToken, wise.ImportFrom, wise.ApprovedOn));
        Assert.Equal(FeedConnectionState.Connected, vm.State);
        Assert.Null(vm.ConnectError);
    }

    [Fact]
    public async Task DecliningAccess_ComesBackToConnect_WithWhatToDo()
    {
        var site = new Site()
            .Answer("connect.php", HttpStatusCode.OK, Started)
            .Answer("status.php", HttpStatusCode.OK, """{"success":true,"status":"denied"}""");
        var (vm, _) = Wise(site);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(FeedConnectionState.NotConnected, vm.State);
        Assert.Equal("Wise wasn't given access. Click Connect Wise and choose Allow.", vm.ConnectError);
        Assert.False(Company.Settings.Integrations.Wise.Connected);
    }

    [Fact]
    public async Task ASignInLeftTooLong_SaysToTryAgain()
    {
        var site = new Site()
            .Answer("connect.php", HttpStatusCode.OK, Started)
            .Answer("status.php", HttpStatusCode.OK, """{"success":true,"status":"expired"}""");
        var (vm, _) = Wise(site);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal("The sign-in took too long. Click Connect Wise to try again.", vm.ConnectError);
    }

    [Fact]
    public async Task Cancel_StopsWaiting_AndTellsArgorobots()
    {
        var site = new Site()
            .Answer("connect.php", HttpStatusCode.OK, Started)
            .Answer("status.php", HttpStatusCode.OK, """{"success":true,"status":"pending"}""")
            .Answer("cancel.php", HttpStatusCode.OK, """{"success":true}""");
        var (vm, opened) = Wise(site);
        vm.PollInterval = TimeSpan.FromMilliseconds(20);

        var connecting = vm.ConnectCommand.ExecuteAsync(null);
        for (var i = 0; i < 500 && vm.State != FeedConnectionState.Connecting; i++)
            await Task.Delay(10);
        Assert.Equal(FeedConnectionState.Connecting, vm.State);
        vm.OpenSignInAgainCommand.Execute(null);
        await vm.CancelConnectingCommand.ExecuteAsync(null);
        await connecting;

        Assert.Equal(FeedConnectionState.NotConnected, vm.State);
        Assert.Equal("fp_1", site.To("cancel.php").Single().Headers.Authorization!.Parameter);
        Assert.Equal(2, opened.Count);
        Assert.Null(vm.ConnectError);
    }

    [Fact]
    public async Task Disconnect_EndsTheConnectionOnArgorobots_AndKeepsTheAccounts()
    {
        var wise = Company.Settings.Integrations.Wise;
        wise.Connected = true;
        wise.ConnectionToken = "fc_wise";
        wise.Accounts.Add(new BankFeedAccount { Id = "EUR", Name = "Wise EUR", Currency = "EUR" });
        var site = new Site().Answer("disconnect.php", HttpStatusCode.OK, """{"success":true}""");
        var (vm, _) = Wise(site);

        await vm.DisconnectCommand.ExecuteAsync(null);

        Assert.Equal("fc_wise", site.To("disconnect.php").Single().Headers.Authorization!.Parameter);
        Assert.Equal((false, null), (wise.Connected, wise.ConnectionToken));
        Assert.Single(wise.Accounts);
        Assert.Equal(FeedConnectionState.NotConnected, vm.State);
    }

    [Fact]
    public async Task Disconnect_StillEndsHere_WhenArgorobotsCannotBeReached()
    {
        var wise = Company.Settings.Integrations.Wise;
        wise.Connected = true;
        wise.ConnectionToken = "fc_wise";
        var site = new Site().Answer("disconnect.php", HttpStatusCode.BadGateway, """{"success":false,"errorCode":"PROVIDER_UNAVAILABLE","message":"x"}""");
        var (vm, _) = Wise(site);

        await vm.DisconnectCommand.ExecuteAsync(null);

        Assert.False(wise.Connected);
        Assert.Null(wise.ConnectionToken);
    }

    [Fact]
    public void SettingsChanges_AreTrackedAndSaved()
    {
        var square = Company.Settings.Integrations.Square;
        square.Connected = true;
        square.Locations.AddRange([
            new SquareLocationSetting { Id = "L1", Name = "Fort Street" },
            new SquareLocationSetting { Id = "L2", Name = "Saturday market" }
        ]);
        var vm = new SquareFeedViewModel();
        vm.Refresh(Company, Now);
        Assert.False(vm.HasChanges(Company));

        vm.Locations[1].IsIncluded = false;
        vm.ImportFrom = new DateTimeOffset(new DateTime(2026, 10, 1));
        Assert.True(vm.HasChanges(Company));

        vm.Apply(Company);
        Assert.Equal((true, false, (DateTime?)new DateTime(2026, 10, 1)), (square.Locations[0].Included, square.Locations[1].Included, square.ImportFrom));
        Assert.False(vm.HasChanges(Company));

        var qonto = Company.Settings.Integrations.Qonto;
        qonto.Connected = true;
        qonto.Accounts.Add(new BankFeedAccount { Id = "acc-main", BankName = "Compte principal", Name = "Qonto principal", Currency = "EUR" });
        var bank = new BankFeedViewModel(BankFeedProvider.Qonto);
        bank.Refresh(Company, Now);
        bank.Accounts[0].Name = "  Qonto main  ";
        bank.IncludePending = true;
        Assert.True(bank.HasChanges(Company));
        bank.Apply(Company);
        Assert.Equal(("Qonto main", true), (qonto.Accounts[0].Name, qonto.IncludePending));
    }
}
