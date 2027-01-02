using System.Net;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Refer a friend: reading the website's answer about this copy's link, and recognising the key its free months switched on.</summary>
public class ReferFriendServiceTests
{
    internal const string SampleAnswer = """
        {
          "success": true,
          "code": "k7q2mx",
          "link": "argorobots.com/f/k7q2mx",
          "url": "https://argorobots.com/f/k7q2mx",
          "terms_url": "https://argorobots.com/legal/referral-terms.php",
          "joined": 5,
          "paying": 2,
          "months_earned": 2,
          "months": {"state": "moved", "count": 2, "moved_from": "2027-01-20", "moved_to": "2027-03-20", "premium_until": null},
          "friends": [
            {"joined": "2027-01-09", "status": "free_month",   "free_month_until": "2027-02-08", "paying_since": null,         "month_on": null},
            {"joined": "2026-12-02", "status": "paying",       "free_month_until": "2027-01-01", "paying_since": "2027-01-01", "month_on": "2027-01-31"},
            {"joined": "2026-11-06", "status": "month_earned", "free_month_until": "2026-12-06", "paying_since": "2026-12-06", "month_on": "2027-01-05"},
            {"joined": "2026-10-01", "status": "not_paying",   "free_month_until": "2026-10-31", "paying_since": null,         "month_on": null},
            {"joined": "2026-09-01", "status": "no_month",     "free_month_until": null,         "paying_since": null,         "month_on": null}
          ],
          "license_key": null,
          "plan": "premium"
        }
        """;

    [Fact]
    public void Parse_ReadsEveryFieldOfTheAnswer()
    {
        var status = ReferFriendService.Parse(SampleAnswer);

        Assert.NotNull(status);
        Assert.Equal("k7q2mx", status.Code);
        Assert.Equal("argorobots.com/f/k7q2mx", status.Link);
        Assert.Equal("https://argorobots.com/f/k7q2mx", status.Url);
        Assert.Equal("https://argorobots.com/legal/referral-terms.php", status.TermsUrl);
        Assert.Equal((5, 2, 2), (status.Joined, status.Paying, status.MonthsEarned));
        Assert.Equal(ReferMonthsState.Moved, ReferFriendService.MonthsStateOf(status.Months));
        Assert.Equal(2, status.Months!.Count);
        Assert.Equal("2027-03-20", status.Months.MovedTo);
        Assert.Null(status.Months.PremiumUntil);
        Assert.Equal(5, status.Friends.Count);
        Assert.Equal("2027-01-31", status.Friends[1].MonthOn);
        Assert.Null(status.LicenseKey);
        Assert.Equal("premium", status.Plan);
    }

    [Theory]
    [InlineData("""{"success": false, "message": "Too many requests", "errorCode": "RATE_LIMITED"}""")]
    [InlineData("""{"success": true, "link": ""}""")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_FailedOrMalformedAnswer_IsNull(string? json) =>
        Assert.Null(ReferFriendService.Parse(json));

    [Fact]
    public void Parse_CarriesTheLicenceKeyWhenFreeMonthsAreRunning()
    {
        var status = ReferFriendService.Parse("""{"success": true, "link": "argorobots.com/f/abc123", "license_key": "ABCD-1234", "plan": "premium", "months": {"state": "premium_on", "count": 1, "premium_until": "2027-02-28"}}""");

        Assert.Equal("ABCD-1234", status!.LicenseKey);
        Assert.Equal(ReferMonthsState.PremiumOn, ReferFriendService.MonthsStateOf(status.Months));
        Assert.Empty(status.Friends);
    }

    [Theory]
    [InlineData("2027-01-09", 2027, 1, 9)]
    [InlineData("2026-12-31", 2026, 12, 31)]
    public void ParseDate_ReadsYearMonthDay(string value, int year, int month, int day) =>
        Assert.Equal(new DateTime(year, month, day), ReferFriendService.ParseDate(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("09/01/2027")]
    [InlineData("2027-13-01")]
    public void ParseDate_AnythingElse_IsNull(string? value) =>
        Assert.Null(ReferFriendService.ParseDate(value));

    [Theory]
    [InlineData("free_month", ReferFriendState.FreeMonth)]
    [InlineData("paying", ReferFriendState.Paying)]
    [InlineData("month_earned", ReferFriendState.MonthEarned)]
    [InlineData("not_paying", ReferFriendState.NotPaying)]
    [InlineData("no_month", ReferFriendState.NoMonth)]
    [InlineData(null, ReferFriendState.FreeMonth)]
    public void StateOf_MapsEveryStatus(string? value, ReferFriendState expected) =>
        Assert.Equal(expected, ReferFriendService.StateOf(value));

    [Theory]
    [InlineData("none", ReferMonthsState.None)]
    [InlineData("moved", ReferMonthsState.Moved)]
    [InlineData("premium_on", ReferMonthsState.PremiumOn)]
    [InlineData("saved", ReferMonthsState.Saved)]
    [InlineData(null, ReferMonthsState.None)]
    public void MonthsStateOf_MapsEveryState(string? value, ReferMonthsState expected) =>
        Assert.Equal(expected, ReferFriendService.MonthsStateOf(new ReferMonths { State = value }));

    [Fact]
    public void MonthsStateOf_NoMonths_IsNone() =>
        Assert.Equal(ReferMonthsState.None, ReferFriendService.MonthsStateOf(null));

    [Fact]
    public void KeyFingerprint_IsTheKeysSha256AndNotTheKey()
    {
        var fingerprint = ReferFriendService.KeyFingerprint(" ABCD-1234 ");

        Assert.Equal(64, fingerprint.Length);
        Assert.DoesNotContain("ABCD", fingerprint, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ReferFriendService.KeyFingerprint("ABCD-1234"), fingerprint);
    }

    [Fact]
    public void IsFreeMonthsKey_MatchesOnlyTheKeptKey()
    {
        var kept = ReferFriendService.KeyFingerprint("ABCD-1234");

        Assert.True(ReferFriendService.IsFreeMonthsKey("ABCD-1234", kept));
        Assert.True(ReferFriendService.IsFreeMonthsKey("ABCD-1234", kept.ToUpperInvariant()));
        Assert.False(ReferFriendService.IsFreeMonthsKey("WXYZ-9876", kept));
        Assert.False(ReferFriendService.IsFreeMonthsKey("ABCD-1234", null));
        Assert.False(ReferFriendService.IsFreeMonthsKey(null, kept));
    }

    [Fact]
    public async Task FetchAsync_PostsWithTheDeviceAndLicenceAndReadsTheAnswer()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleAnswer);
        using var client = new HttpClient(handler);

        var status = await ReferFriendService.FetchAsync(client, "device-1", "ABCD-1234");

        Assert.Equal("argorobots.com/f/k7q2mx", status!.Link);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.EndsWith("/api/refer/status.php", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.Equal("device-1", handler.LastRequest.Headers.GetValues("X-Device-Id").Single());
        Assert.Equal("ABCD-1234", handler.LastRequest.Headers.GetValues("X-License-Key").Single());
    }

    [Fact]
    public async Task FetchAsync_FreeCopy_SendsNoLicenceHeaders()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleAnswer);
        using var client = new HttpClient(handler);

        await ReferFriendService.FetchAsync(client, "device-1", null);

        Assert.False(handler.LastRequest!.Headers.Contains("X-License-Key"));
        Assert.Null(handler.LastRequest.Headers.Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task FetchAsync_ErrorStatus_IsNull(HttpStatusCode code)
    {
        using var client = new HttpClient(new StubHandler(code, """{"success": false, "message": "No", "errorCode": "UNAVAILABLE"}"""));

        Assert.Null(await ReferFriendService.FetchAsync(client, "device-1", null));
    }

    [Fact]
    public async Task FetchAsync_NoDeviceId_AsksNothing()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleAnswer);
        using var client = new HttpClient(handler);

        Assert.Null(await ReferFriendService.FetchAsync(client, null, "ABCD-1234"));
        Assert.Null(handler.LastRequest);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
