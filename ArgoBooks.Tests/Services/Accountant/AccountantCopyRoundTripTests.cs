using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Services;
using Xunit;
using static ArgoBooks.Tests.Services.Accountant.AccountantBooksKit;

namespace ArgoBooks.Tests.Services.Accountant;

/// <summary>Books sent to an accountant as a locked copy, changed there, and brought back through real files, as the two apps do it.</summary>
public class AccountantCopyRoundTripTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "argo-acct-" + Guid.NewGuid().ToString("N"));
    private readonly CompanyManager _client;
    private readonly CompanyManager _accountant;
    private readonly AccountantCopyService _copies;
    private readonly string _clientPath;
    private readonly string _copyPath;
    private readonly string _changesPath;
    private readonly BackupSettings _backups;

    public AccountantCopyRoundTripTests()
    {
        Directory.CreateDirectory(_root);
        _client = NewManager(Path.Combine(_root, "client-app"));
        _accountant = NewManager(Path.Combine(_root, "accountant-app"));
        _copies = new AccountantCopyService(_client);
        _clientPath = Path.Combine(_root, "Acme.argo");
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

    private async Task CreateClientAsync()
    {
        await _client.CreateCompanyAsync(_clientPath, "Acme", CompanyPassword);
        Seed(_client.CompanyData!);
        _client.CompanyData!.Settings.CompanyId = null;
        _client.MarkChangedWithoutUndo();
        await _client.SaveCompanyAsync();
    }

    private Task<MadeCopy> SendAsync(bool replace = false, bool receipts = true) =>
        _copies.MakeCopyAsync(_copyPath, new CopyRequest
        {
            DividingDate = Dividing,
            Accountant = new AccountantContact { Name = "Priya Shah", Firm = "Shah & Co", Email = "priya@shah.test" },
            Password = CopyPassword,
            ReplaceOutstanding = replace,
            IncludeReceipts = receipts
        });

    private async Task<AccountantCopySession> OpenCopyAsync()
    {
        await AccountantCopyService.OpenCopyAsync(_accountant, _copyPath, CopyPassword);
        return AccountantCopySession.Start(_accountant)!;
    }

    private static AccountantIdentity Priya => new() { Name = "Priya Shah", Firm = "Shah & Co", Licence = "ACCT-TEST" };

    [Fact]
    public async Task CopyEditSendBackAccept_BringsTheAccountantsWorkIntoTheClientsBooks()
    {
        await CreateClientAsync();
        var made = await SendAsync();
        var clientData = _client.CompanyData!;
        Assert.NotNull(clientData.Settings.CompanyId);
        Assert.Equal(made.Manifest.CopyId, _copies.CopyOut!.CopyId);
        Assert.Contains("expenses/PUR-2026-00001", _copies.CopyOut.LockedRecords);
        Assert.DoesNotContain("expenses/PUR-2026-00002", _copies.CopyOut.LockedRecords);

        var header = await AccountantCopyService.ReadCopyHeaderAsync(_copyPath);
        Assert.Equal("Acme", header.CompanyName);
        Assert.Equal("Priya Shah", header.AccountantName);
        Assert.Equal(Dividing, header.DividingDate);

        var session = await OpenCopyAsync();
        var copy = _accountant.CompanyData!;
        copy.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        copy.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Office Depot" });
        copy.Expenses.Add(Expense("PUR-2026-00003", new DateTime(2026, 5, 5), 75m, "SUP-002"));
        copy.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-2026-00001", CustomerId = "CUS-001", Date = new DateTime(2026, 5, 10), Amount = 200m, AmountUSD = 200m });
        session.SetNote("expenses/PUR-2026-00001", "Matched to the bank statement");

        var soFar = await session.ChangesAsync();
        Assert.Equal(4, soFar.Total);
        Assert.Empty(soFar.LeftOut);

        var sent = await session.SendChangesBackAsync(_changesPath, Priya, "Year end is done.");
        Assert.True(session.IsSentBack);
        Assert.Equal(3, sent.Added);
        Assert.Equal(1, sent.Changed);

        // The client meanwhile adds an expense of their own, which takes the number the accountant used.
        clientData.Expenses.Add(Expense("PUR-2026-00003", new DateTime(2026, 9, 3), 9m));
        clientData.IdCounters.Expense = 3;

        var review = await _copies.OpenChangesAsync(_changesPath);
        Assert.True(review.CanAccept);
        Assert.Empty(review.Clashes);
        Assert.Equal("Year end is done.", review.Changes.Note);
        Assert.Empty(review.AddedByClientWhileOut);

        AppliedChanges? raised = null;
        _copies.ChangesAccepted += (_, e) => raised = e;
        var applied = await _copies.AcceptChangesAsync(review, new Dictionary<string, ClashChoice>(), _backups);

        Assert.Same(applied, raised);
        Assert.Single(Directory.GetFiles(_backups.Folder!));
        Assert.Null(_copies.CopyOut);
        Assert.Equal(CopyClosedHow.Accepted, clientData.Settings.AccountantBooks!.Closed.Single().How);
        Assert.Equal(120m, clientData.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
        Assert.Equal(9m, clientData.Expenses.Single(e => e.Id == "PUR-2026-00003").Total);
        var added = clientData.Expenses.Single(e => e.Id == "PUR-2026-00004");
        Assert.Equal(applied.NewIds["SUP-002"], added.SupplierId);
        Assert.Equal(200m, clientData.Invoices.Single().AmountPaid);
        var noted = clientData.EventLog.Single(e => e.EntityName == "Paper" && e.Action == AuditAction.Modified);
        Assert.Equal("Matched to the bank statement", noted.Note);
        Assert.All(applied.Events, e => Assert.Equal("Priya Shah", e.By));

        // The accepted changes are in the saved file, not only in memory.
        await _client.CloseCompanyAsync();
        await _client.OpenCompanyAsync(_clientPath, CompanyPassword);
        Assert.Equal(120m, _client.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
        Assert.Contains(_client.CompanyData.EventLog, e => e.By == "Priya Shah");
        Assert.Null(AccountantLock.CopyOut(_client.CompanyData));
    }

    [Fact]
    public async Task MakeCopy_WritesALockedFileWithNoRecoveryKey_AndLeavesTheOutsideWorldBehind()
    {
        await CreateClientAsync();
        _client.CompanyData!.Settings.PaymentPortal.PersistedApiKey = "portal-secret";
        _client.CompanyData.Settings.PlanPass = "pass";
        _client.CompanyData.PairedDevices.Add(new Core.Models.Tracking.PairedDevice { Id = "PDV-001", Label = "Phone" });
        await SendAsync(receipts: false);

        var footer = await new FooterService().ReadFooterAsync(_copyPath);
        Assert.True(footer!.IsEncrypted);
        Assert.Null(footer.RecoveryBlob);
        Assert.Equal(FileFormatConstants.AccountantCopyFormatVersion, footer.FormatVersion);
        Assert.NotNull(footer.AccountantCopy);

        await OpenCopyAsync();
        var copy = _accountant.CompanyData!;
        Assert.True(AccountantLock.IsCopy(copy));
        Assert.Null(copy.Settings.PaymentPortal.PersistedApiKey);
        Assert.Empty(copy.PairedDevices);
        Assert.Null(copy.Settings.AccountantBooks!.CopyOut);
        Assert.Equal("pass", copy.Settings.AccountantBooks.Copy!.PlanPass);
        Assert.False(copy.Settings.AccountantBooks.Copy.IncludesReceipts);
        Assert.Null(await new BackupService().CreateAsync(_accountant, _backups));
    }

    [Fact]
    public async Task OpenCopy_WithTheWrongPassword_IsRefused()
    {
        await CreateClientAsync();
        await SendAsync();

        var error = await Assert.ThrowsAsync<AccountantFileException>(() => AccountantCopyService.OpenCopyAsync(_accountant, _copyPath, "wrong-password"));
        Assert.Equal(AccountantFileError.WrongPassword, error.Error);
        await Assert.ThrowsAsync<AccountantFileException>(() => AccountantCopyService.OpenCopyAsync(_accountant, _copyPath, CompanyPassword));
        Assert.False(_accountant.IsCompanyOpen);
    }

    [Fact]
    public async Task ACopyOpenedThroughThePasswordPrompt_IsCheckedAgainstItsHeader()
    {
        await CreateClientAsync();
        await SendAsync();
        var header = await AccountantCopyService.ReadCopyHeaderAsync(_copyPath);
        Assert.True(await _accountant.OpenCompanyAsync(_copyPath, CopyPassword));

        Assert.Equal(header.CopyId, (await AccountantCopyService.CheckOpenedCopyAsync(_accountant, header)).CopyId);

        header.DividingDate = header.DividingDate.AddDays(1);
        var error = await Assert.ThrowsAsync<AccountantFileException>(() => AccountantCopyService.CheckOpenedCopyAsync(_accountant, header));
        Assert.Equal(AccountantFileError.Tampered, error.Error);
        Assert.False(_accountant.IsCompanyOpen);
    }

    [Fact]
    public async Task OpenCopy_ATamperedFile_IsRefused()
    {
        await CreateClientAsync();
        await SendAsync();
        FlipByte(_copyPath, 200);

        var error = await Assert.ThrowsAsync<AccountantFileException>(() => AccountantCopyService.OpenCopyAsync(_accountant, _copyPath, CopyPassword));
        Assert.Equal(AccountantFileError.Tampered, error.Error);
    }

    [Fact]
    public async Task ReadCopyHeader_OnTheCompanysOwnFile_SaysItIsNotACopy()
    {
        await CreateClientAsync();
        await _client.SaveCompanyAsync();

        var error = await Assert.ThrowsAsync<AccountantFileException>(() => AccountantCopyService.ReadCopyHeaderAsync(_clientPath));
        Assert.Equal(AccountantFileError.WrongKind, error.Error);
    }

    [Fact]
    public async Task OpenChanges_WithTheWrongPasswordOrTampered_IsRefused()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        _accountant.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        await session.SendChangesBackAsync(_changesPath, Priya, null);

        var wrong = await Assert.ThrowsAsync<AccountantFileException>(() => ChangesFile.ReadAsync(_changesPath, "not-the-password"));
        Assert.Equal(AccountantFileError.WrongPassword, wrong.Error);
        Assert.Single((await ChangesFile.ReadAsync(_changesPath, _copies.CopyOut!.ChangesKey)).Steps);
        await Assert.ThrowsAsync<AccountantFileException>(() => ChangesFile.ReadAsync(_changesPath, CopyPassword));

        var tampered = Path.Combine(_root, "tampered" + FileFormatConstants.AccountantChangesExtension);
        File.Copy(_changesPath, tampered);
        FlipByte(tampered, 20);
        var error = await Assert.ThrowsAsync<AccountantFileException>(() => _copies.OpenChangesAsync(tampered));
        Assert.Equal(AccountantFileError.Tampered, error.Error);
    }

    [Fact]
    public async Task OpenChanges_WhoseClearHeaderWasEdited_IsRefused()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        _accountant.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        await session.SendChangesBackAsync(_changesPath, Priya, null);

        // Claims fewer changes than the file holds, as someone hiding one from the review would.
        var footers = new FooterService();
        var footer = (await footers.ReadFooterAsync(_changesPath))!;
        footer.AccountantChanges!.Changed = 0;
        var content = (await footers.ReadContentAsync(_changesPath)).ToArray();
        await using (var stream = File.Create(_changesPath))
        {
            await stream.WriteAsync(content);
            await footers.WriteFooterAsync(stream, footer);
        }

        var error = await Assert.ThrowsAsync<AccountantFileException>(() => _copies.OpenChangesAsync(_changesPath));
        Assert.Equal(AccountantFileError.Tampered, error.Error);
    }

    [Fact]
    public async Task TakeBooksBack_LiftsTheLock_AndTheCopysChangesAreRefused()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        _accountant.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        await session.SendChangesBackAsync(_changesPath, Priya, null);

        await _copies.TakeBooksBackAsync();

        Assert.Null(_copies.CopyOut);
        Assert.False(AccountantLock.IsLocked(_client.CompanyData, "expenses", "PUR-2026-00001"));
        var error = await Assert.ThrowsAsync<AccountantFileException>(() => _copies.OpenChangesAsync(_changesPath));
        Assert.Equal(AccountantFileError.TakenBack, error.Error);
    }

    [Fact]
    public async Task OneCopyOutAtATime_AnotherAsksFirst_AndTheOldCopysChangesAreRefused()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        _accountant.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        await session.SendChangesBackAsync(_changesPath, Priya, null);
        await _accountant.CloseCompanyAsync();

        var refused = await Assert.ThrowsAsync<AccountantFileException>(() => SendAsync());
        Assert.Equal(AccountantFileError.CopyAlreadyOut, refused.Error);

        var second = await SendAsync(replace: true);
        Assert.Equal(second.Manifest.CopyId, _copies.CopyOut!.CopyId);
        var error = await Assert.ThrowsAsync<AccountantFileException>(() => _copies.OpenChangesAsync(_changesPath));
        Assert.Equal(AccountantFileError.Replaced, error.Error);
    }

    [Fact]
    public async Task MakeCopy_PasswordShorterThanEight_IsRefused()
    {
        await CreateClientAsync();
        var error = await Assert.ThrowsAsync<AccountantFileException>(() => _copies.MakeCopyAsync(_copyPath, new CopyRequest
        {
            DividingDate = Dividing, Accountant = new AccountantContact { Name = "Priya Shah" }, Password = "short"
        }));
        Assert.Equal(AccountantFileError.PasswordTooShort, error.Error);
        Assert.False(File.Exists(_copyPath));
    }

    [Fact]
    public async Task TheLockHoldsAcrossARestart()
    {
        await CreateClientAsync();
        await SendAsync();
        await _client.CloseCompanyAsync();
        await _client.OpenCompanyAsync(_clientPath, CompanyPassword);

        Assert.True(AccountantLock.IsLocked(_client.CompanyData, "expenses", "PUR-2026-00001"));
        Assert.True(AccountantLock.IsLocked(_client.CompanyData, "expenses", _client.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001")));
    }

    [Fact]
    public async Task CopyGuard_PutsBackWhatACopyDoesNotAllow_AndKeepsWhatItDoes()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        var copy = _accountant.CompanyData!;
        var undo = new UndoRedoManager();
        var messages = new List<string>();
        using var guard = new AccountantCopyGuard(undo, () => _accountant.CompanyData, () => session, messages.Add);

        var later = copy.Expenses.Single(e => e.Id == "PUR-2026-00002");
        Edit(undo, () => later.Total = 99m, () => later.Total = 40m);
        Assert.Equal(40m, later.Total);
        Assert.Single(messages);

        var supplier = copy.Suppliers.Single();
        Edit(undo, () => copy.Suppliers.Remove(supplier), () => copy.Suppliers.Add(supplier));
        Assert.Single(copy.Suppliers);
        Assert.Equal(2, messages.Count);

        var earlier = copy.Expenses.Single(e => e.Id == "PUR-2026-00001");
        Edit(undo, () => earlier.Total = 120m, () => earlier.Total = 100m);
        Assert.Equal(120m, earlier.Total);
        Assert.Equal(2, messages.Count);
        Assert.Equal(1, undo.UndoCount);

        await session.SendChangesBackAsync(_changesPath, Priya, null);
        Edit(undo, () => earlier.Total = 130m, () => earlier.Total = 120m);
        Assert.Equal(120m, earlier.Total);
        Assert.Equal(3, messages.Count);
    }

    [Fact]
    public async Task LockGuard_PutsBackAChangeToALockedRecord_AndKeepsNewRecordsAndLaterOnes()
    {
        await CreateClientAsync();
        await SendAsync();
        var data = _client.CompanyData!;
        var undo = new UndoRedoManager();
        var messages = new List<string>();
        using var guard = new AccountantLockGuard(undo, () => _client.CompanyData, messages.Add);

        var locked = data.Expenses.Single(e => e.Id == "PUR-2026-00001");
        Edit(undo, () => locked.Total = 1m, () => locked.Total = 100m);
        Assert.Equal(100m, locked.Total);
        Assert.Contains("Priya Shah", Assert.Single(messages));

        Edit(undo, () => data.Expenses.Remove(locked), () => data.Expenses.Insert(0, locked));
        Assert.Contains(locked, data.Expenses);

        var later = data.Expenses.Single(e => e.Id == "PUR-2026-00002");
        Edit(undo, () => later.Total = 45m, () => later.Total = 40m);
        Assert.Equal(45m, later.Total);

        var late = Expense("PUR-2026-00003", new DateTime(2026, 6, 1), 5m);
        late.CreatedAt = DateTime.UtcNow;
        Edit(undo, () => data.Expenses.Add(late), () => data.Expenses.Remove(late));
        Assert.Contains(late, data.Expenses);
        Assert.Contains("expenses/PUR-2026-00003", AccountantLock.AddedWhileOut(data));

        // A bank line clearing a locked record is the client's to record.
        Edit(undo, () => locked.BankMatched = true, () => locked.BankMatched = false);
        Assert.True(locked.BankMatched);
        Assert.Equal(2, messages.Count);
    }

    [Fact]
    public async Task ChangesTheCopyDoesNotAllow_AreLeftOutOfWhatGoesBack()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        var copy = _accountant.CompanyData!;
        copy.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        copy.Expenses.Single(e => e.Id == "PUR-2026-00002").Total = 99m;

        var changes = await session.ChangesAsync();

        Assert.Equal("PUR-2026-00001", Assert.Single(changes.Steps).Key);
        var left = Assert.Single(changes.LeftOut);
        Assert.Equal(CopyViolation.AfterDividingDate, left.Violation);
        Assert.True(session.MayChange("expenses", copy.Expenses.Single(e => e.Id == "PUR-2026-00001")));
        Assert.False(session.MayChange("expenses", copy.Expenses.Single(e => e.Id == "PUR-2026-00002")));
    }

    [Fact]
    public async Task AcceptChanges_WhenTheBackupCannotBeWritten_ChangesNothing()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        _accountant.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        await session.SendChangesBackAsync(_changesPath, Priya, null);
        var review = await _copies.OpenChangesAsync(_changesPath);

        // A file where the backup folder should be stops the folder being made.
        var blocked = Path.Combine(_root, "not-a-folder");
        await File.WriteAllTextAsync(blocked, "x");
        var error = await Assert.ThrowsAsync<AccountantFileException>(() =>
            _copies.AcceptChangesAsync(review, new Dictionary<string, ClashChoice>(), new BackupSettings { Folder = blocked }));

        Assert.Equal(AccountantFileError.BackupFailed, error.Error);
        Assert.Equal(100m, _client.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
        Assert.NotNull(_copies.CopyOut);
    }

    [Fact]
    public async Task TurnDown_LeavesTheBooksAsTheyAre_AndTheSameFileIsAnsweredAlready()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        _accountant.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total = 120m;
        await session.SendChangesBackAsync(_changesPath, Priya, null);

        await _copies.TurnDownAsync(await _copies.OpenChangesAsync(_changesPath));

        Assert.Null(_copies.CopyOut);
        Assert.Equal(100m, _client.CompanyData!.Expenses.Single(e => e.Id == "PUR-2026-00001").Total);
        var error = await Assert.ThrowsAsync<AccountantFileException>(() => _copies.OpenChangesAsync(_changesPath));
        Assert.Equal(AccountantFileError.AlreadyAnswered, error.Error);
    }

    [Fact]
    public async Task SendChangesBack_Twice_IsRefused()
    {
        await CreateClientAsync();
        await SendAsync();
        var session = await OpenCopyAsync();
        await session.SendChangesBackAsync(_changesPath, Priya, null);

        var error = await Assert.ThrowsAsync<AccountantFileException>(() => session.SendChangesBackAsync(_changesPath, Priya, null));
        Assert.Equal(AccountantFileError.SentBack, error.Error);

        // The copy remembers it went back after it is closed and opened again.
        await _accountant.CloseCompanyAsync();
        Assert.True((await OpenCopyAsync()).IsSentBack);
    }

    private static void Edit(UndoRedoManager undo, Action redo, Action undoIt)
    {
        redo();
        undo.RecordAction(new DelegateAction("Edit expense", undoIt, redo));
    }

    private static void FlipByte(string path, int fromStart)
    {
        var bytes = File.ReadAllBytes(path);
        bytes[fromStart] ^= 0x5A;
        File.WriteAllBytes(path, bytes);
    }
}
