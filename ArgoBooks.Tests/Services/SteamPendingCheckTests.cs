using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The refused key is one static field, and Settings' connect clears it, so tests that touch it take their turn.</summary>
[CollectionDefinition("SteamPendingCheck", DisableParallelization = true)]
public class SteamPendingCheckCollection;

/// <summary>The Revenue page's check for Steam days waiting, which stops asking with a key Steam refused.</summary>
[Collection("SteamPendingCheck")]
public class SteamPendingCheckTests
{
    private static CompanyData Connected(string key = "TESTKEY")
    {
        var data = new CompanyData();
        var steam = data.Settings.Integrations.Steam;
        steam.ApiKey = key;
        steam.Connected = true;
        steam.ImportFrom = new DateTime(2026, 1, 1);
        return data;
    }

    [Fact]
    public async Task CountsChangedDaysInWindow()
    {
        SteamPendingCheck.Resume();
        var handler = SteamFixtures.Handler();

        Assert.Equal(2, await SteamPendingCheck.CountAsync(Connected(), new HttpClient(handler)));
        Assert.Equal(1, handler.RequestsFor("GetChangedDatesForPartner"));
    }

    [Fact]
    public async Task NotConnected_ReturnsNullWithoutAsking()
    {
        var handler = SteamFixtures.Handler();

        Assert.Null(await SteamPendingCheck.CountAsync(new CompanyData(), new HttpClient(handler)));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RefusedKey_NotSentAgainUntilResumed()
    {
        SteamPendingCheck.Resume();
        var handler = SteamFixtures.Handler();
        handler.Fail = _ => HttpStatusCode.Forbidden;
        var http = new HttpClient(handler);
        var data = Connected();

        Assert.Null(await SteamPendingCheck.CountAsync(data, http));
        Assert.Null(await SteamPendingCheck.CountAsync(data, http));
        Assert.Single(handler.Requests);

        SteamPendingCheck.Resume();
        Assert.Null(await SteamPendingCheck.CountAsync(data, http));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task RefusedKey_OtherKeyStillChecked()
    {
        SteamPendingCheck.Resume();
        var handler = SteamFixtures.Handler();
        handler.NextStatuses.Enqueue(HttpStatusCode.Forbidden);
        var http = new HttpClient(handler);

        Assert.Null(await SteamPendingCheck.CountAsync(Connected("OLDKEY"), http));
        Assert.Equal(2, await SteamPendingCheck.CountAsync(Connected("NEWKEY"), http));
    }

    [Fact]
    public async Task Unreachable_AsksAgainNextTime()
    {
        SteamPendingCheck.Resume();
        var handler = SteamFixtures.Handler();
        handler.Offline = true;
        var http = new HttpClient(handler);
        var data = Connected();

        Assert.Null(await SteamPendingCheck.CountAsync(data, http));
        handler.Offline = false;
        Assert.Equal(2, await SteamPendingCheck.CountAsync(data, http));
    }

    [Fact]
    public async Task Refused_FromSync_StopsTheCheck()
    {
        SteamPendingCheck.Resume();
        var handler = SteamFixtures.Handler();
        var data = Connected();

        SteamPendingCheck.Refused(data);

        Assert.Null(await SteamPendingCheck.CountAsync(data, new HttpClient(handler)));
        Assert.Empty(handler.Requests);
    }
}
