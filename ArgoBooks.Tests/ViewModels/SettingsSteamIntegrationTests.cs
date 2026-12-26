using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.Integrations;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

[Collection("SteamPendingCheck")]
public class SettingsSteamIntegrationTests
{
    private const string ForbiddenMessage =
        "Steam turned that key down. Copy the key from your Financial API group again, and if the group lists IP addresses, add this computer's.";

    [Fact]
    public async Task TryConnectSteam_ValidKey_StoresKeyAndImportFrom()
    {
        var picked = new DateTime(2025, 6, 1);
        var vm = new SettingsModalViewModel
        {
            SteamKeyInput = "  TESTKEY  ",
            SteamImportFrom = picked
        };
        var target = new SteamIntegrationSettings();
        var client = SteamFixtures.Client(SteamFixtures.Handler());

        var connected = await vm.TryConnectSteamAsync(client, target);

        Assert.True(connected);
        Assert.True(target.Connected);
        Assert.Equal("TESTKEY", target.ApiKey);
        Assert.Equal("Slow Pine Games", target.AccountLabel);
        Assert.Equal(picked, target.ImportFrom);
        Assert.True(vm.SteamIntegrationConnected);
        Assert.Equal("Slow Pine Games", vm.SteamIntegrationAccountLabel);
        Assert.Equal(string.Empty, vm.SteamKeyInput);
        Assert.Null(vm.SteamIntegrationError);
        Assert.False(vm.IsValidatingSteam);
    }

    [Fact]
    public async Task TryConnectSteam_ClearedDate_StoresFirstOfYear()
    {
        var vm = new SettingsModalViewModel
        {
            SteamKeyInput = "TESTKEY",
            SteamImportFromDate = null
        };
        var target = new SteamIntegrationSettings();
        var client = SteamFixtures.Client(SteamFixtures.Handler());

        var connected = await vm.TryConnectSteamAsync(client, target);

        Assert.True(connected);
        Assert.Null(vm.SteamImportFrom);
        Assert.Equal(new DateTime(DateTime.Today.Year, 1, 1), target.ImportFrom);
    }

    [Fact]
    public async Task TryConnectSteam_RejectedKey_SetsErrorAndStaysDisconnected()
    {
        var vm = new SettingsModalViewModel
        {
            SteamKeyInput = "BADKEY"
        };
        var target = new SteamIntegrationSettings();
        var client = SteamFixtures.Client(SteamFixtures.Handler(HttpStatusCode.Forbidden));

        var connected = await vm.TryConnectSteamAsync(client, target);

        Assert.False(connected);
        Assert.False(target.Connected);
        Assert.Null(target.ApiKey);
        Assert.Null(target.ImportFrom);
        Assert.False(vm.SteamIntegrationConnected);
        Assert.Equal(ForbiddenMessage, vm.SteamIntegrationError);
        Assert.Equal("BADKEY", vm.SteamKeyInput);
    }

    [Fact]
    public async Task TryConnectSteam_OtherStatus_ShowsStatusInMessage()
    {
        var vm = new SettingsModalViewModel
        {
            SteamKeyInput = "TESTKEY"
        };
        var client = SteamFixtures.Client(SteamFixtures.Handler(HttpStatusCode.NotFound));

        var connected = await vm.TryConnectSteamAsync(client, new SteamIntegrationSettings());

        Assert.False(connected);
        Assert.Equal("Steam returned an unexpected error (HTTP 404).", vm.SteamIntegrationError);
    }

    [Fact]
    public void DisconnectSteam_ClearsKeyAndWatermarkKeepsRecords()
    {
        var data = new CompanyData();
        var steam = data.Settings.Integrations.Steam;
        steam.ApiKey = "TESTKEY";
        steam.Connected = true;
        steam.AccountLabel = "Slow Pine Games";
        steam.Highwatermark = "1841518117865";
        steam.ImportFrom = new DateTime(2026, 1, 1);
        steam.LastSyncTime = new DateTime(2026, 12, 2, 9, 0, 0);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-001",
            ReferenceNumber = "STEAM-20261201-1000",
            ImportSource = "steam"
        });
        var vm = new SettingsModalViewModel
        {
            SteamIntegrationConnected = true,
            SteamIntegrationAccountLabel = "Slow Pine Games",
            SteamLastSyncedDisplay = "Last synced Dec 2, 2026 9:00 AM"
        };

        vm.DisconnectSteam(data);

        Assert.Null(steam.ApiKey);
        Assert.False(steam.Connected);
        Assert.Null(steam.AccountLabel);
        Assert.Null(steam.Highwatermark);
        Assert.Null(steam.LastSyncTime);
        Assert.Single(data.Revenues, r => r.ImportSource == "steam");
        Assert.False(vm.SteamIntegrationConnected);
        Assert.Null(vm.SteamIntegrationAccountLabel);
        Assert.Null(vm.SteamLastSyncedDisplay);
    }

    [Fact]
    public void SteamImportFrom_DefaultsToFirstOfYear()
    {
        var vm = new SettingsModalViewModel();

        Assert.Equal(new DateTime(DateTime.Today.Year, 1, 1), vm.SteamImportFrom);
    }
}
