using System.Text.Json;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Tests.Services.Accountant;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>The Square, Wise and Qonto settings in the company file: left out until used, and Square's imported days kept as the file has them.</summary>
public sealed class FeedSettingsSaveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "argo-feed-settings-" + Guid.NewGuid().ToString("N"));
    private readonly CompanyManager _manager;

    public FeedSettingsSaveTests()
    {
        Directory.CreateDirectory(_root);
        _manager = AccountantBooksKit.NewManager(_root);
    }

    public void Dispose()
    {
        _manager.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void UnusedFeeds_AreLeftOutOfTheFile()
    {
        var json = JsonSerializer.Serialize(new IntegrationsSettings());

        Assert.DoesNotContain("\"salla\"", json);
        Assert.DoesNotContain("\"square\"", json);
        Assert.DoesNotContain("\"wise\"", json);
        Assert.DoesNotContain("\"qonto\"", json);
    }

    [Fact]
    public void UsedQonto_IsWrittenAndReadBack()
    {
        var settings = new IntegrationsSettings();
        settings.Qonto.HolderName = "Maison Corbel";

        var read = JsonSerializer.Deserialize<IntegrationsSettings>(JsonSerializer.Serialize(settings))!;

        Assert.Equal(("Maison Corbel", false), (read.Qonto.HolderName, read.Qonto.ConversionsAsTransfers));
        Assert.Null(read.SquareIfUsed);
        Assert.True(new IntegrationsSettings().Wise.ConversionsAsTransfers);
    }

    [Fact]
    public async Task ASettingsOnlySave_LeavesUnusedFeedsOut()
    {
        await _manager.CreateCompanyAsync(Path.Combine(_root, "Lumen Row.argo"), "Lumen Row");

        Assert.True(await _manager.SaveSettingsOnlyAsync());

        var integrations = _manager.CompanyData!.Settings.Integrations;
        Assert.Null(integrations.SquareIfUsed);
        Assert.Null(integrations.WiseIfUsed);
        Assert.Null(integrations.QontoIfUsed);
        await _manager.CloseCompanyAsync();
    }

    [Fact]
    public async Task ASettingsOnlySave_KeepsSquaresImportedDaysAsSaved_WhileDisconnected()
    {
        var path = Path.Combine(_root, "Kettle and Crumb.argo");
        await _manager.CreateCompanyAsync(path, "Kettle and Crumb");
        var square = _manager.CompanyData!.Settings.Integrations.Square;
        square.ImportedDays.Add(new SquareImportedDay { LocationId = "L1", Date = new DateTime(2026, 12, 28), Fingerprint = "a" });
        await _manager.SaveCompanyAsync();

        square.ImportedDays.Add(new SquareImportedDay { LocationId = "L1", Date = new DateTime(2026, 12, 29), Fingerprint = "b" });
        square.MerchantName = "Kettle & Crumb Café";
        Assert.True(await _manager.SaveSettingsOnlyAsync());
        await _manager.CloseCompanyAsync();

        await _manager.OpenCompanyAsync(path);
        var reopened = _manager.CompanyData!.Settings.Integrations.Square;
        Assert.Equal("Kettle & Crumb Café", reopened.MerchantName);
        Assert.Equal("a", Assert.Single(reopened.ImportedDays).Fingerprint);
        await _manager.CloseCompanyAsync();
    }

    [Fact]
    public async Task ACompanyThatNeverUsesSalla_SavesWithoutIt()
    {
        var path = Path.Combine(_root, "Nasaem Al Diriyah.argo");
        await _manager.CreateCompanyAsync(path, "Nasaem Al Diriyah");
        var data = _manager.CompanyData!;
        data.Settings.Company.Country = "Saudi Arabia";
        var before = JsonSerializer.Serialize(data.Settings.Integrations, FileService.JsonOptions);

        SallaPayouts.AutoIgnore([], data);
        Assert.False(ArgoBooks.Services.SallaSync.IsConnected(data));
        await _manager.SaveCompanyAsync();
        Assert.True(await _manager.SaveSettingsOnlyAsync());
        await _manager.CloseCompanyAsync();
        await _manager.OpenCompanyAsync(path);

        var integrations = _manager.CompanyData!.Settings.Integrations;
        Assert.Null(integrations.SallaIfUsed);
        Assert.Equal(before, JsonSerializer.Serialize(integrations, FileService.JsonOptions));
        Assert.DoesNotContain("\"salla\"", JsonSerializer.Serialize(_manager.CompanyData.Settings, FileService.JsonOptions));
        await _manager.CloseCompanyAsync();
    }
}
