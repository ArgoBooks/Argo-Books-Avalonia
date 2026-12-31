using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.Services.Accountant.AccountantBooksKit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The accountant's copy windows over real files: opening a copy, and the client reviewing, accepting or refusing the changes that come back.</summary>
public class AccountantCopyWindowsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "argo-acct-win-" + Guid.NewGuid().ToString("N"));
    private readonly CompanyManager _client;
    private readonly CompanyManager _accountant;
    private readonly AccountantCopyService _copies;
    private readonly string _copyPath;
    private readonly string _changesPath;
    private readonly BackupSettings _backups;

    public AccountantCopyWindowsTests()
    {
        Directory.CreateDirectory(_root);
        _client = NewManager(Path.Combine(_root, "client-app"));
        _accountant = NewManager(Path.Combine(_root, "accountant-app"));
        _copies = new AccountantCopyService(_client);
        _copyPath = Path.Combine(_root, "Acme" + FileFormatConstants.AccountantCopyExtension);
        _changesPath = Path.Combine(_root, "Acme" + FileFormatConstants.AccountantChangesExtension);
        _backups = new BackupSettings { Folder = Path.Combine(_root, "backups") };
    }

    public void Dispose()
    {
        _client.Dispose();
        _accountant.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static async Task CreateCompanyAsync(CompanyManager manager, string path, string name)
    {
        await manager.CreateCompanyAsync(path, name, CompanyPassword);
        Seed(manager.CompanyData!);
        manager.CompanyData!.Settings.CompanyId = null;
        manager.MarkChangedWithoutUndo();
        await manager.SaveCompanyAsync();
    }

    private Task<MadeCopy> SendAsync() =>
        _copies.MakeCopyAsync(_copyPath, new CopyRequest
        {
            DividingDate = Dividing,
            Accountant = new AccountantContact { Name = "Priya Shah", Firm = "Shah & Co", Email = "priya@shah.test" },
            Password = CopyPassword,
            OwnerName = "Sam Lee"
        });

    /// <summary>The client sends the books, and the accountant fixes an expense, renames the supplier, adds an expense and sends the changes back.</summary>
    private async Task RoundTripAsync()
    {
        await CreateCompanyAsync(_client, Path.Combine(_root, "Acme.argo"), "Acme");
        await SendAsync();
        await AccountantCopyService.OpenCopyAsync(_accountant, _copyPath, CopyPassword);
        var session = AccountantCopySession.Start(_accountant)!;
        var copy = _accountant.CompanyData!;
        copy.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        copy.Suppliers.Single(s => s.Id == "SUP-001").Name = "Staples Canada";
        copy.Expenses.Add(Expense("PUR-2026-00003", new DateTime(2026, 5, 5), 75m));
        await session.SendChangesBackAsync(_changesPath, new AccountantIdentity { Name = "Priya Shah", Firm = "Shah & Co" }, "Year end is done.");
    }

    private ReviewAccountantChangesModalViewModel Review(bool hasPremium = true, Action? renew = null) => new(
        copies: () => _copies,
        data: () => _client.CompanyData,
        hasPremium: () => hasPremium,
        accept: (review, choices) => _copies.AcceptChangesAsync(review, choices, _backups),
        confirm: (_, _, _) => Task.FromResult(true),
        renew: renew ?? (() => { }));

    private void AssertBooksAsTheClientHasThem()
    {
        var data = _client.CompanyData!;
        Assert.Equal(100m, data.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
        Assert.DoesNotContain(data.Expenses, e => e.Id == "PUR-2026-00003");
        Assert.NotNull(_copies.CopyOut);
    }

    [Fact]
    public async Task Accept_WithAClashNotChosen_ChangesNothing_ThenTakesEveryChangeTogether()
    {
        await RoundTripAsync();
        _client.CompanyData!.Suppliers.Single(s => s.Id == "SUP-001").Name = "Staples Inc";
        var window = Review();
        AcceptedAccountantChanges? accepted = null;
        window.Accepted += (_, e) => accepted = e;

        Assert.True(await window.OpenFileAsync(_changesPath));
        var clash = Assert.Single(window.Clashes);
        Assert.True(window.ShowAccept);

        await window.AcceptCommand.ExecuteAsync(null);

        Assert.Equal(AccountantCopyText.ChangesError(AccountantFileError.ClashesNotChosen), window.Error);
        Assert.Null(accepted);
        Assert.True(window.IsOpen);
        AssertBooksAsTheClientHasThem();
        Assert.Equal("Staples Inc", _client.CompanyData!.Suppliers.Single(s => s.Id == "SUP-001").Name);

        clash.KeepTheirs = true;
        await window.AcceptCommand.ExecuteAsync(null);

        Assert.NotNull(accepted);
        Assert.False(window.IsOpen);
        var data = _client.CompanyData!;
        Assert.Equal(120m, data.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
        Assert.Contains(data.Expenses, e => e.Id == "PUR-2026-00003");
        Assert.Equal("Staples Canada", data.Suppliers.Single(s => s.Id == "SUP-001").Name);
        Assert.Null(_copies.CopyOut);
    }

    [Fact]
    public async Task OpenCopy_WithAWrongPassword_SaysSo_AndOpensWithTheRightOne()
    {
        await CreateCompanyAsync(_client, Path.Combine(_root, "Acme.argo"), "Acme");
        await SendAsync();
        string? kept = "untouched";
        var window = new OpenAccountantCopyModalViewModel(
            hasLicence: () => true,
            openCopy: (path, password) => AccountantCopyService.OpenCopyAsync(_accountant, path, password),
            recallPassword: _ => Task.FromResult<string?>(null),
            rememberPassword: (_, password) => kept = password,
            join: () => { });

        await window.ShowAsync(_copyPath);
        Assert.Equal("Acme", window.ClientName);
        Assert.False(window.NeedsLicence);

        window.Password = "not-the-password";
        await window.OpenCopyCommand.ExecuteAsync(null);

        Assert.Equal(AccountantCopyText.CopyError(AccountantFileError.WrongPassword, "Sam Lee"), window.Error);
        Assert.True(window.IsOpen);
        Assert.Null(_accountant.CompanyData);
        Assert.Equal("untouched", kept);

        window.Password = CopyPassword;
        await window.OpenCopyCommand.ExecuteAsync(null);

        Assert.False(window.IsOpen);
        Assert.Null(window.Error);
        Assert.True(AccountantLock.IsCopy(_accountant.CompanyData));
        Assert.Equal(CopyPassword, kept);
    }

    [Fact]
    public async Task TakingTheBooksBack_WhileTheCopyIsOut_RefusesItsChangesLater()
    {
        await RoundTripAsync();
        Assert.NotNull(AccountantLock.CopyOut(_client.CompanyData));

        await _copies.TakeBooksBackAsync();
        Assert.Null(AccountantLock.CopyOut(_client.CompanyData));

        var window = Review();
        Assert.False(await window.OpenFileAsync(_changesPath));
        Assert.Equal(AccountantCopyText.ChangesError(AccountantFileError.TakenBack), window.LoadError);
        Assert.False(window.IsOpen);
        Assert.Equal(100m, _client.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
    }

    [Fact]
    public async Task ChangesForAnotherCompany_AreRefused()
    {
        await RoundTripAsync();
        await _client.CloseCompanyAsync();
        await CreateCompanyAsync(_client, Path.Combine(_root, "Bravo.argo"), "Bravo");
        _client.CompanyData!.Settings.CompanyId = Guid.NewGuid().ToString("D");

        var window = Review();
        Assert.False(await window.OpenFileAsync(_changesPath));
        Assert.Equal(AccountantCopyText.ChangesError(AccountantFileError.OtherCompany), window.LoadError);
        Assert.False(window.IsOpen);
    }

    [Fact]
    public async Task ALapsedClient_CanLookAtTheChanges_ButMustRenewToAccept()
    {
        await RoundTripAsync();
        var renewed = false;
        var window = Review(hasPremium: false, renew: () => renewed = true);
        var accepted = false;
        window.Accepted += (_, _) => accepted = true;

        Assert.True(await window.OpenFileAsync(_changesPath));
        Assert.NotEmpty(window.Groups);
        Assert.True(window.ShowRenew);
        Assert.False(window.ShowAccept);

        await window.AcceptCommand.ExecuteAsync(null);

        Assert.True(renewed);
        Assert.False(accepted);
        Assert.False(window.IsOpen);
        AssertBooksAsTheClientHasThem();
        Assert.Equal("Staples", _client.CompanyData!.Suppliers.Single(s => s.Id == "SUP-001").Name);
        Assert.False(Directory.Exists(_backups.Folder) && Directory.GetFiles(_backups.Folder!).Length > 0);
    }
}
