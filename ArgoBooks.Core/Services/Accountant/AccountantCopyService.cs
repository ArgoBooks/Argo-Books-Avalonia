using System.Security.Cryptography;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Accountants;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>What the client chose in the send window for books to work on.</summary>
public sealed class CopyRequest
{
    /// <summary>The last day the accountant may change.</summary>
    public required DateTime DividingDate { get; init; }

    public required AccountantContact Accountant { get; init; }

    /// <summary>The copy's own password, at least eight characters, apart from the company's.</summary>
    public required string Password { get; init; }

    public bool IncludeReceipts { get; init; } = true;

    /// <summary>Whether to replace a copy already out, which the window asks the client first.</summary>
    public bool ReplaceOutstanding { get; init; }

    /// <summary>The owner's name to show the accountant, when the window knows it.</summary>
    public string? OwnerName { get; init; }
}

/// <summary>A copy that was written, and where.</summary>
public sealed record MadeCopy(string FilePath, CopyManifest Manifest, long SizeBytes);

/// <summary>The client's side of accountant's copies: making one, opening the changes that come back, accepting or turning them down, and taking the books back.</summary>
public sealed class AccountantCopyService(CompanyManager manager, BackupService? backups = null)
{
    public const int MinimumPasswordLength = 8;

    /// <summary>Raised on the client's side once accepted changes are in the books and saved, so the app can clear undo and refresh.</summary>
    public event EventHandler<AppliedChanges>? ChangesAccepted;

    /// <summary>The copy out with the accountant, or null.</summary>
    public OutstandingCopy? CopyOut => AccountantLock.CopyOut(manager.CompanyData);

    /// <summary>Writes an accountant's copy of the open company to <paramref name="outputPath"/>, locks the records it holds, and saves the company.</summary>
    /// <exception cref="AccountantFileException">The company is a copy or the sample, the password is too short, or a copy is out and replacing it was not confirmed.</exception>
    public async Task<MadeCopy> MakeCopyAsync(string outputPath, CopyRequest request, CancellationToken cancellationToken = default)
    {
        var data = manager.CompanyData ?? throw new InvalidOperationException("No company is open.");
        if (manager.IsSampleCompany || AccountantLock.IsCopy(data))
            throw new AccountantFileException(AccountantFileError.CannotCopy, "An accountant's copy can only be made of a company's own books.");
        if ((request.Password?.Length ?? 0) < MinimumPasswordLength)
            throw new AccountantFileException(AccountantFileError.PasswordTooShort, $"The copy's password needs at least {MinimumPasswordLength} characters.");
        if (CopyOut != null && !request.ReplaceOutstanding)
            throw new AccountantFileException(AccountantFileError.CopyAlreadyOut, "A copy of these books is already with an accountant.");

        var companyId = CompanyIdentity.Ensure(data.Settings);
        await manager.EnsureReceiptsLoadedAsync();
        var dividingDate = request.DividingDate.Date;
        var now = DateTime.UtcNow;
        var locked = AccountantLock.LockableKeys(data, dividingDate);
        var manifest = new CopyManifest
        {
            CopyId = Guid.NewGuid().ToString("D"),
            CompanyId = companyId,
            CompanyName = data.Settings.Company.Name,
            OwnerName = request.OwnerName,
            MadeAt = now,
            DividingDate = dividingDate,
            Accountant = request.Accountant,
            PlanPass = data.Settings.PlanPass,
            ChangesKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            LockedRecords = locked,
            IncludesReceipts = request.IncludeReceipts,
            AppVersion = AppInfo.VersionNumber
        };

        var work = SecureTempDirectory.Create();
        try
        {
            var packed = Path.Combine(work, "books" + FileFormatConstants.BackupFileExtension);
            await manager.ExportBackupAsync(packed, cancellationToken);
            var files = NewFileService();
            var extracted = await files.OpenCompanyAsync(packed, manager.GetCurrentPassword(), cancellationToken);
            try
            {
                var companyDir = CompanyDirectoryIn(extracted);
                var copy = await files.LoadCompanyDataAsync(companyDir, cancellationToken);
                LeaveOutsideWorldBehind(copy, request.IncludeReceipts);
                manifest.RecordCount = BookCollections.CountRecords(copy);
                manifest.ReceiptCount = copy.Receipts.Count;
                copy.Settings.AccountantBooks = new AccountantBooksSettings { Copy = manifest, Work = new CopyWork() };
                copy.AccountantBaseline = BooksSnapshot.Baseline(copy);
                await files.SaveCompanyDataAsync(companyDir, copy, cancellationToken);
                await files.SaveCompanyAsync(outputPath, extracted, request.Password, cancellationToken);
            }
            finally
            {
                TryDelete(extracted);
            }
        }
        finally
        {
            TryDelete(work);
        }

        var books = data.Settings.AccountantBooks ??= new AccountantBooksSettings();
        var previous = books.CopyOut;
        var closedBefore = books.Closed.Count;
        if (previous != null)
            books.Closed.Add(new ClosedCopy { CopyId = previous.CopyId, ClosedAt = now, How = CopyClosedHow.Replaced });
        books.CopyOut = new OutstandingCopy
        {
            CopyId = manifest.CopyId,
            DividingDate = dividingDate,
            SentAt = now,
            Accountant = request.Accountant,
            ChangesKey = manifest.ChangesKey,
            LockedRecords = locked
        };

        try
        {
            manager.MarkChangedWithoutUndo();
            await manager.SaveCompanyAsync(cancellationToken, "accountant copy");
        }
        catch
        {
            // Without the lock saved the copy must not go out, since the client could change what the accountant is changing.
            books.CopyOut = previous;
            books.Closed.RemoveRange(closedBefore, books.Closed.Count - closedBefore);
            try { File.Delete(outputPath); } catch { /* best effort */ }
            throw;
        }

        return new MadeCopy(outputPath, manifest, new FileInfo(outputPath).Length);
    }

    /// <summary>Lifts the lock without any changes; the copy's changes file is refused from then on.</summary>
    public async Task TakeBooksBackAsync(CancellationToken cancellationToken = default) =>
        await CloseCopyAsync(CopyClosedHow.TakenBack, cancellationToken);

    /// <summary>Turns down the changes that came back for the copy out, lifting the lock and leaving the books as they are.</summary>
    public async Task TurnDownAsync(ChangesReview review, CancellationToken cancellationToken = default)
    {
        if (CopyOut?.CopyId != review.Changes.CopyId)
            throw new AccountantFileException(AccountantFileError.NoSuchCopy, "These changes are not for the copy that is out.");
        await CloseCopyAsync(CopyClosedHow.TurnedDown, cancellationToken);
    }

    /// <summary>Opens a changes file with the copy's password the client's file keeps, and works out what it would do.</summary>
    /// <exception cref="AccountantFileException">The file is not for this company or for the copy out, or cannot be opened.</exception>
    public async Task<ChangesReview> OpenChangesAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var data = manager.CompanyData ?? throw new InvalidOperationException("No company is open.");
        var header = await ChangesFile.ReadHeaderAsync(filePath, cancellationToken);
        var copy = CheckBelongs(data, header.CompanyId, header.CopyId);
        var changes = await ChangesFile.ReadAsync(filePath, copy.ChangesKey, cancellationToken);
        CheckBelongs(data, changes.CompanyId, changes.CopyId);
        await manager.EnsureReceiptsLoadedAsync();
        return ChangesApplier.Review(data, changes, copy);
    }

    /// <summary>Checks the clear header of a changes file against the open company, without opening it, for the notification and the double-click.</summary>
    /// <exception cref="AccountantFileException">The file is not a changes file, or not for this company or for the copy out.</exception>
    public async Task<ChangesHeader> ReadChangesHeaderAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var header = await ChangesFile.ReadHeaderAsync(filePath, cancellationToken);
        if (manager.CompanyData is { } data)
            CheckBelongs(data, header.CompanyId, header.CopyId);
        return header;
    }

    /// <summary>Backs the company up, applies every change at once or none of them, writes each to the version history as the accountant's, lifts the lock and saves.</summary>
    /// <param name="choices">The client's pick for every clash, by <see cref="ChangeClash.Id"/>.</param>
    /// <param name="backupSettings">Where the backup goes, from the app's backup settings.</param>
    /// <param name="recordHistory">Also hands the history entries to the app's version history, which keeps its own list of entries.</param>
    /// <exception cref="AccountantFileException">A step is not allowed, a clash has no choice, the copy is no longer out, the backup failed, or applying failed and was undone.</exception>
    public async Task<AppliedChanges> AcceptChangesAsync(ChangesReview review, IReadOnlyDictionary<string, ClashChoice> choices,
        BackupSettings backupSettings, Action<IReadOnlyList<AuditEvent>>? recordHistory = null, CancellationToken cancellationToken = default)
    {
        var data = manager.CompanyData ?? throw new InvalidOperationException("No company is open.");
        var copy = CheckBelongs(data, review.Changes.CompanyId, review.Changes.CopyId);
        await manager.EnsureReceiptsLoadedAsync();

        // Worked out again, since the client may have changed the books while the review window was open.
        var fresh = ChangesApplier.Review(data, review.Changes, copy);
        if (!fresh.CanAccept)
            throw new AccountantFileException(AccountantFileError.ChangeNotAllowed, "Some of these changes are outside what an accountant's copy allows, so none of them can be accepted.");
        if (fresh.Clashes.Any(c => !choices.ContainsKey(c.Id)))
            throw new AccountantFileException(AccountantFileError.ClashesNotChosen, "Pick whose version to keep for each change both of you made.");

        if (await (backups ?? new BackupService()).CreateAsync(manager, backupSettings, cancellationToken) == null)
            throw new AccountantFileException(AccountantFileError.BackupFailed, "The company could not be backed up first, so no changes were applied.");

        var accountant = string.IsNullOrWhiteSpace(review.Changes.Accountant.Name) ? copy.Accountant.Name : review.Changes.Accountant.Name;
        var applied = ChangesApplier.Apply(data, fresh, choices, accountant, DateTime.UtcNow);

        var books = data.Settings.AccountantBooks!;
        books.CopyOut = null;
        books.Closed.Add(new ClosedCopy { CopyId = copy.CopyId, ClosedAt = DateTime.UtcNow, How = CopyClosedHow.Accepted });
        data.EventLog.AddRange(applied.Events);
        recordHistory?.Invoke(applied.Events);

        manager.MarkChangedWithoutUndo();
        await manager.SaveCompanyAsync(cancellationToken, "accountant changes");
        ChangesAccepted?.Invoke(this, applied);
        return applied;
    }

    private async Task CloseCopyAsync(CopyClosedHow how, CancellationToken cancellationToken)
    {
        var data = manager.CompanyData ?? throw new InvalidOperationException("No company is open.");
        if (data.Settings.AccountantBooks is not { CopyOut: { } copy } books)
            throw new AccountantFileException(AccountantFileError.NoSuchCopy, "No copy of these books is with an accountant.");
        books.CopyOut = null;
        books.Closed.Add(new ClosedCopy { CopyId = copy.CopyId, ClosedAt = DateTime.UtcNow, How = how });
        await manager.SaveSettingsNowOrLaterAsync(cancellationToken);
    }

    // The copy out, when the ids name it; otherwise the reason the file is refused.
    private static OutstandingCopy CheckBelongs(CompanyData data, string companyId, string copyId)
    {
        if (AccountantLock.IsCopy(data))
            throw new AccountantFileException(AccountantFileError.WrongKind, "Changes are accepted in the company's own books, not in a copy.");
        if (!string.Equals(data.Settings.CompanyId, companyId, StringComparison.OrdinalIgnoreCase))
            throw new AccountantFileException(AccountantFileError.OtherCompany, "These changes are for another company's books.");
        if (AccountantLock.CopyOut(data) is { } copy && copy.CopyId == copyId)
            return copy;
        var closed = data.Settings.AccountantBooks?.Closed.LastOrDefault(c => c.CopyId == copyId);
        throw closed?.How switch
        {
            CopyClosedHow.TakenBack => new AccountantFileException(AccountantFileError.TakenBack, "These changes are for a copy you took back."),
            CopyClosedHow.Replaced => new AccountantFileException(AccountantFileError.Replaced, "These changes are for an older copy. A newer copy went out since."),
            CopyClosedHow.Accepted or CopyClosedHow.TurnedDown => new AccountantFileException(AccountantFileError.AlreadyAnswered, "These changes were answered already."),
            _ => new AccountantFileException(AccountantFileError.NoSuchCopy, "These changes are for a copy these books do not know.")
        };
    }

    // What reaches outside the file is the client's own: the payment portal, online integrations, the phone and unlocking with a fingerprint.
    private static void LeaveOutsideWorldBehind(CompanyData copy, bool includeReceipts)
    {
        copy.Settings.PaymentPortal = new();
        copy.Settings.Integrations = new();
        copy.Settings.MobileSync = new();
        copy.Settings.Security.BiometricEnabled = false;
        copy.Settings.PlanPass = null;
        copy.PairedDevices.Clear();
        copy.PhoneSync = new();
        if (!includeReceipts)
            copy.Receipts.Clear();
    }

    /// <summary>Reads the clear header of an accountant's copy, so the open window can show who it is from before the password is typed.</summary>
    /// <exception cref="AccountantFileException">With <see cref="AccountantFileError.WrongKind"/>, or <see cref="AccountantFileError.TooNew"/> for a copy from a newer Argo Books.</exception>
    public static async Task<CopyHeader> ReadCopyHeaderAsync(string filePath, CancellationToken cancellationToken = default)
    {
        FileFooter? footer;
        try
        {
            footer = await new FooterService().ReadFooterAsync(filePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            throw new AccountantFileException(AccountantFileError.WrongKind, "This is not an accountant's copy.", ex);
        }
        if (footer?.AccountantCopy is not { } header)
            throw new AccountantFileException(AccountantFileError.WrongKind, "This is not an accountant's copy.");
        if (footer.FormatVersion > FileFormatConstants.AccountantCopyFormatVersion)
            throw ChangesFile.TooNew(footer.Version);
        return header;
    }

    /// <summary>Opens an accountant's copy in <paramref name="accountantsManager"/> and checks that what is inside matches its header.</summary>
    /// <exception cref="AccountantFileException">The file is not a copy, the password is wrong, the file was changed, or a newer Argo Books made it.</exception>
    public static async Task<CopyManifest> OpenCopyAsync(CompanyManager accountantsManager, string filePath, string password, CancellationToken cancellationToken = default)
    {
        var header = await ReadCopyHeaderAsync(filePath, cancellationToken);
        try
        {
            if (!await accountantsManager.OpenCompanyAsync(filePath, password, cancellationToken))
                throw new AccountantFileException(AccountantFileError.WrongPassword, "The password does not open this copy.");
        }
        catch (CompanyPasswordException ex)
        {
            throw new AccountantFileException(AccountantFileError.WrongPassword, "The password does not open this copy.", ex);
        }
        catch (CompanyFileTooNewException ex)
        {
            throw ChangesFile.TooNew(ex.FileVersion, ex);
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or JsonException or FormatException)
        {
            throw new AccountantFileException(AccountantFileError.Tampered, "This copy was changed after it was made, so it cannot be opened.", ex);
        }

        return await CheckOpenedCopyAsync(accountantsManager, header, cancellationToken);
    }

    /// <summary>Checks that the copy open in <paramref name="accountantsManager"/> matches the header read from its file before the password was typed, and closes it when it does not.</summary>
    /// <exception cref="AccountantFileException">With <see cref="AccountantFileError.Tampered"/> when the inside does not match the header.</exception>
    public static async Task<CopyManifest> CheckOpenedCopyAsync(CompanyManager accountantsManager, CopyHeader header, CancellationToken cancellationToken = default)
    {
        var manifest = accountantsManager.CompanyData?.Settings.AccountantBooks?.Copy;
        if (manifest == null || string.IsNullOrEmpty(manifest.ChangesKey) || manifest.CopyId != header.CopyId || manifest.CompanyId != header.CompanyId
            || manifest.DividingDate != header.DividingDate || accountantsManager.CompanyData!.AccountantBaseline == null)
        {
            await accountantsManager.CloseCompanyAsync(cancellationToken);
            throw new AccountantFileException(AccountantFileError.Tampered, "This copy was changed after it was made, so it cannot be opened.");
        }
        return manifest;
    }

    private static FileService NewFileService() => new(new CompressionService(), new FooterService(), new EncryptionService());

    private static string CompanyDirectoryIn(string extracted) =>
        Path.GetDirectoryName(Directory.GetFiles(extracted, "appSettings.json", SearchOption.AllDirectories)
            .OrderBy(p => p.Length).First())!;

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // A folder left behind is cleared with the other abandoned working folders on the next start.
        }
    }
}
