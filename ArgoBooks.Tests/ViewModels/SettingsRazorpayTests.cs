using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

// The company, the portal service, the portal key and the Razorpay switch are shared by every test, so these run one at a time.
[Collection("ModalViewModels")]
public class SettingsRazorpayTests : IDisposable
{
    private readonly string _priorPortalKey = PortalSettings.ApiKey;
    private readonly bool _priorReady = RazorpayRelease.Ready;

    /// <summary>Answers each request from the portal stand-in and keeps what was asked.</summary>
    private sealed class PortalStub(Func<HttpRequestMessage, Task<(HttpStatusCode Status, string Body)>> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            var (status, body) = await answer(request).WaitAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static PortalStub Answering(string body) => new(_ => Task.FromResult((HttpStatusCode.OK, body)));

    private static string Status(string connectedProviders) =>
        $$"""{ "success": true, "connected": true, "connectedProviders": {{connectedProviders}} }""";

    private static CompanyData IndianCompany(Action<ConnectedPaymentAccounts>? saved = null)
    {
        var company = new CompanyData();
        company.Settings.Company.Country = "India";
        company.Settings.Company.Email = "owner@mehtatraders.example";
        var portal = company.Settings.PaymentPortal;
        portal.PersistedApiKey = "test-key";
        portal.CompanyName = "Mehta Traders";
        saved?.Invoke(portal.ConnectedAccounts);
        return company;
    }

    private static SettingsModalViewModel Open(CompanyData company, HttpMessageHandler? portal = null)
    {
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(company));
        PortalSettings.ActivateApiKey(company.Settings.PaymentPortal);

        // No portal service while opening, so opening loads the saved state without starting a refresh of its own.
        App.SetPaymentPortalServiceForTesting(null);
        var vm = new SettingsModalViewModel();
        vm.OpenWithTab(SettingsTab.PaymentPortal);

        if (portal != null)
            App.SetPaymentPortalServiceForTesting(new PaymentPortalService(new HttpClient(portal)));
        return vm;
    }

    [Fact]
    public void Declined_access_points_at_the_authorize_button()
    {
        Assert.Equal("Razorpay wasn't given access. Click Try Again and choose Authorize.",
            SettingsModalViewModel.RazorpayErrorMessage("access_denied"));
    }

    [Fact]
    public void Account_not_yet_activated_says_to_finish_activation()
    {
        Assert.Contains("isn't activated", SettingsModalViewModel.RazorpayErrorMessage("merchant_rejected"));
    }

    [Fact]
    public void A_connection_Razorpay_ended_says_to_connect_again()
    {
        Assert.Equal("Razorpay ended the connection. Click Try Again to keep taking payments.",
            SettingsModalViewModel.RazorpayErrorMessage("disconnected"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("failed")]
    [InlineData("server_error")]
    public void Any_other_code_asks_to_try_again(string? code)
    {
        Assert.Equal("Razorpay didn't finish connecting. Please try again.",
            SettingsModalViewModel.RazorpayErrorMessage(code));
    }

    [Theory]
    [InlineData(true, null, false, RazorpayConnectionState.Connected)]
    [InlineData(true, "disconnected", false, RazorpayConnectionState.Connected)]
    [InlineData(true, null, true, RazorpayConnectionState.Connected)]
    [InlineData(false, "access_denied", false, RazorpayConnectionState.Failed)]
    [InlineData(false, "merchant_rejected", false, RazorpayConnectionState.Failed)]
    [InlineData(false, "disconnected", false, RazorpayConnectionState.Failed)]
    [InlineData(false, "failed", false, RazorpayConnectionState.Failed)]
    [InlineData(false, null, false, RazorpayConnectionState.NotConnected)]
    [InlineData(false, "", false, RazorpayConnectionState.NotConnected)]
    [InlineData(false, null, true, RazorpayConnectionState.Connecting)]
    [InlineData(false, "access_denied", true, RazorpayConnectionState.Connecting)]
    public void The_reported_connection_sets_the_rows_state(bool connected, string? error, bool waiting, RazorpayConnectionState expected)
    {
        Assert.Equal(expected, SettingsModalViewModel.RazorpayStateFor(connected, error, waiting));
    }

    [Theory]
    [InlineData(false, "India", false)]
    [InlineData(true, "India", true)]
    [InlineData(true, "Canada", false)]
    public void Razorpay_is_offered_only_to_an_Indian_company_once_switched_on(bool ready, string country, bool offered)
    {
        RazorpayRelease.Ready = ready;
        var company = IndianCompany();
        company.Settings.Company.Country = country;

        Assert.Equal(offered, RazorpayRelease.IsOfferedTo(company));
        Assert.Equal(offered, Open(company).ShowRazorpay);
    }

    [Fact]
    public void Razorpay_is_not_offered_with_no_company_open()
    {
        RazorpayRelease.Ready = true;
        Assert.False(RazorpayRelease.IsOfferedTo(null));
    }

    [Fact]
    public async Task A_connected_account_shows_its_id_and_is_saved()
    {
        RazorpayRelease.Ready = true;
        var company = IndianCompany();
        var vm = Open(company, Answering(Status("""
            { "stripeConnected": false, "razorpayConnected": true, "razorpayAccountId": "acc_Hq7Lw3n0abcd12", "razorpayError": null }
            """)));

        await vm.RefreshProviderStatusAsync();

        Assert.True(vm.IsRazorpayConnected);
        Assert.Equal("acc_Hq7Lw3n0abcd12", vm.RazorpayAccountId);
        Assert.Null(vm.RazorpayError);
        Assert.True(vm.IsAnyPaymentProviderConnected);
        var saved = company.Settings.PaymentPortal.ConnectedAccounts;
        Assert.True(saved.RazorpayConnected);
        Assert.Equal("acc_Hq7Lw3n0abcd12", saved.RazorpayAccountId);
        Assert.Null(saved.RazorpayError);
    }

    [Theory]
    [InlineData("access_denied")]
    [InlineData("merchant_rejected")]
    [InlineData("failed")]
    [InlineData("disconnected")]
    public async Task Each_error_code_shows_its_own_message(string code)
    {
        RazorpayRelease.Ready = true;
        var company = IndianCompany();
        var vm = Open(company, Answering(Status($$"""
            { "razorpayConnected": false, "razorpayAccountId": null, "razorpayError": "{{code}}" }
            """)));

        await vm.RefreshProviderStatusAsync();

        Assert.True(vm.IsRazorpayFailed);
        Assert.Equal(SettingsModalViewModel.RazorpayErrorMessage(code), vm.RazorpayError);
        Assert.Null(vm.RazorpayAccountId);
        Assert.False(vm.IsAnyPaymentProviderConnected);
        Assert.Equal(code, company.Settings.PaymentPortal.ConnectedAccounts.RazorpayError);
    }

    [Fact]
    public async Task A_connection_Razorpay_ends_turns_the_connected_row_to_failed()
    {
        RazorpayRelease.Ready = true;
        var company = IndianCompany(saved =>
        {
            saved.RazorpayConnected = true;
            saved.RazorpayAccountId = "acc_Hq7Lw3n0abcd12";
        });
        var vm = Open(company, Answering(Status("""
            { "razorpayConnected": false, "razorpayAccountId": null, "razorpayError": "disconnected" }
            """)));
        Assert.True(vm.IsRazorpayConnected);
        Assert.Equal("acc_Hq7Lw3n0abcd12", vm.RazorpayAccountId);

        await vm.RefreshProviderStatusAsync();

        Assert.True(vm.IsRazorpayFailed);
        Assert.Equal("Razorpay ended the connection. Click Try Again to keep taking payments.", vm.RazorpayError);
        Assert.Null(vm.RazorpayAccountId);
        var saved = company.Settings.PaymentPortal.ConnectedAccounts;
        Assert.False(saved.RazorpayConnected);
        Assert.Null(saved.RazorpayAccountId);
        Assert.Equal("disconnected", saved.RazorpayError);
    }

    [Fact]
    public void A_saved_ended_connection_shows_as_failed_on_open()
    {
        RazorpayRelease.Ready = true;
        var vm = Open(IndianCompany(saved => saved.RazorpayError = "disconnected"));

        Assert.True(vm.IsRazorpayFailed);
        Assert.Equal(SettingsModalViewModel.RazorpayErrorMessage("disconnected"), vm.RazorpayError);
    }

    [Fact]
    public async Task Disconnect_asks_the_portal_and_clears_the_row()
    {
        RazorpayRelease.Ready = true;
        var company = IndianCompany(saved =>
        {
            saved.RazorpayConnected = true;
            saved.RazorpayAccountId = "acc_Hq7Lw3n0abcd12";
        });
        var portal = Answering("""
            { "success": true, "connectedProviders": { "razorpayConnected": false, "razorpayAccountId": null, "razorpayError": null }, "payment_methods": [] }
            """);
        var vm = Open(company, portal);

        await vm.DisconnectRazorpayCommand.ExecuteAsync(null);

        var request = Assert.Single(portal.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.EndsWith("/connect/razorpay", request.RequestUri!.AbsolutePath);
        Assert.True(vm.IsRazorpayNotConnected);
        Assert.Null(vm.RazorpayError);
        Assert.False(company.Settings.PaymentPortal.ConnectedAccounts.RazorpayConnected);
        Assert.Null(company.Settings.PaymentPortal.ConnectedAccounts.RazorpayAccountId);
    }

    /// <summary>A portal stand-in whose connect start waits until released, so the test can look at the row in between; it answers that Razorpay is switched off.</summary>
    private static (PortalStub Portal, TaskCompletionSource Release) HeldConnect(string status)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var portal = new PortalStub(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return (HttpStatusCode.OK, status);
            await release.Task;
            return (HttpStatusCode.ServiceUnavailable,
                """{ "success": false, "errorCode": "PROVIDER_UNSUPPORTED", "message": "Razorpay is not available yet." }""");
        });
        return (portal, release);
    }

    [Fact]
    public async Task Connect_waits_while_the_portal_starts_and_returns_when_it_refuses()
    {
        RazorpayRelease.Ready = true;
        var (portal, release) = HeldConnect(Status("{}"));
        var vm = Open(IndianCompany(), portal);

        var connecting = vm.ConnectRazorpayCommand.ExecuteAsync(null);

        Assert.True(vm.IsRazorpayConnecting);
        var request = Assert.Single(portal.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith("/connect/razorpay", request.RequestUri!.AbsolutePath);

        release.SetResult();
        await connecting;

        Assert.True(vm.IsRazorpayNotConnected);
    }

    [Fact]
    public async Task Cancel_stops_waiting_for_the_connect()
    {
        RazorpayRelease.Ready = true;
        var (portal, release) = HeldConnect(Status("{}"));
        var vm = Open(IndianCompany(), portal);

        var connecting = vm.ConnectRazorpayCommand.ExecuteAsync(null);
        vm.CancelRazorpayConnectCommand.Execute(null);

        Assert.True(vm.IsRazorpayNotConnected);
        release.SetResult();
        await connecting;
        Assert.True(vm.IsRazorpayNotConnected);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"access_denied\"")]
    public async Task A_status_refresh_during_the_connect_keeps_waiting(string error)
    {
        RazorpayRelease.Ready = true;
        var (portal, release) = HeldConnect(Status($$"""{ "razorpayConnected": false, "razorpayError": {{error}} }"""));
        var vm = Open(IndianCompany(), portal);

        var connecting = vm.ConnectRazorpayCommand.ExecuteAsync(null);
        await vm.RefreshProviderStatusAsync();

        Assert.True(vm.IsRazorpayConnecting);
        release.SetResult();
        await connecting;
    }

    [Fact]
    public async Task Connect_does_nothing_while_Razorpay_is_switched_off()
    {
        RazorpayRelease.Ready = false;
        var (portal, release) = HeldConnect(Status("{}"));
        var vm = Open(IndianCompany(), portal);

        await vm.ConnectRazorpayCommand.ExecuteAsync(null);

        Assert.Empty(portal.Requests);
        Assert.True(vm.IsRazorpayNotConnected);
        release.SetResult();
    }

    public void Dispose()
    {
        RazorpayRelease.Ready = _priorReady;
        App.SetCompanyManagerForTesting(null);
        App.SetPaymentPortalServiceForTesting(null);
        if (string.IsNullOrEmpty(_priorPortalKey))
            PortalSettings.DeactivateApiKey();
        else
            PortalSettings.SetActiveApiKey(_priorPortalKey);
        GC.SuppressFinalize(this);
    }
}
