using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Tests.Services.Accountant;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>A sync saves only the settings right away, and the lines it brought in wait for the full save with the time they were read up to.</summary>
public sealed class QontoFeedSaveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "argo-qonto-" + Guid.NewGuid().ToString("N"));
    private readonly CompanyManager _manager;

    public QontoFeedSaveTests()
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
    public async Task ASettingsOnlySave_KeepsTheSyncTimesTheLinesWereSavedWith()
    {
        var path = Path.Combine(_root, "Maison Corbel.argo");
        var synced = new DateTime(2027, 1, 4, 9, 0, 0);
        await _manager.CreateCompanyAsync(path, "Maison Corbel");
        var feed = _manager.CompanyData!.Settings.Integrations.Qonto;
        feed.Connected = true;
        feed.Accounts.Add(new BankFeedAccount { Id = QontoFeedFake.Main, BankName = "Compte principal", Name = "Qonto principal", Currency = "EUR" });
        await _manager.SaveCompanyAsync();

        feed.LastSyncTime = synced;
        feed.Accounts[0].LastSyncTime = synced;
        feed.HolderName = "Maison Corbel";
        feed.Accounts.Add(new BankFeedAccount { Id = QontoFeedFake.Reserve, BankName = "Réserve TVA", Name = "Qonto Réserve TVA", LastSyncTime = synced });
        _manager.CompanyData.BankImportSessions.Add(new BankImportSession
        {
            Id = "s1", FeedAccountId = QontoFeedSync.FeedAccountId(QontoFeedFake.Main),
            Lines = [new BankStatementLine { Id = "l1", FeedLineId = "t-raja", Date = new DateTime(2027, 1, 2), Amount = -118.32m }]
        });
        Assert.True(await _manager.SaveSettingsOnlyAsync());
        await _manager.CloseCompanyAsync();

        await _manager.OpenCompanyAsync(path);
        var reopened = _manager.CompanyData!.Settings.Integrations.Qonto;
        Assert.Equal("Maison Corbel", reopened.HolderName);
        Assert.Equal(2, reopened.Accounts.Count);
        Assert.Null(reopened.LastSyncTime);
        Assert.All(reopened.Accounts, a => Assert.Null(a.LastSyncTime));
        Assert.Empty(_manager.CompanyData.BankImportSessions);

        reopened.LastSyncTime = synced;
        reopened.Accounts[0].LastSyncTime = synced;
        _manager.CompanyData.BankImportSessions.Add(new BankImportSession { Id = "s1", FeedAccountId = QontoFeedSync.FeedAccountId(QontoFeedFake.Main) });
        await _manager.SaveCompanyAsync();
        await _manager.CloseCompanyAsync();

        await _manager.OpenCompanyAsync(path);
        Assert.Equal(synced, _manager.CompanyData!.Settings.Integrations.Qonto.LastSyncTime);
        Assert.Equal(synced, _manager.CompanyData.Settings.Integrations.Qonto.Accounts[0].LastSyncTime);
        Assert.Single(_manager.CompanyData.BankImportSessions);
        await _manager.CloseCompanyAsync();
    }
}
