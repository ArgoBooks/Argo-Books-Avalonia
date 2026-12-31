using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace ArgoBooks;

/// <summary>The accountant's copy windows: sending books, the strip while a copy is out or open, opening a copy, sending changes back and reviewing them.</summary>
public partial class App
{
    /// <summary>Premium from a licence on this computer, which making a copy and accepting changes need; a trial gives no plan to carry.</summary>
    public static bool HasAccountantCopyPremium => _appShellViewModel?.SidebarViewModel.HasPremium == true;

    private static IAccountantTransfers? _accountantTransfers;
    private static IAccountantTransfers AccountantTransfers => _accountantTransfers ??= new AccountantTransferClient(errorLogger: ErrorLogger);

    private static DispatcherTimer? _stripRecount;

    /// <summary>Changes that came back through Argo for the copy out, found when the company opened.</summary>
    private static TransferItem? _arrivedChanges;

    private static void WireAccountantWindows(CompanyManager manager)
    {
        manager.CompanyOpened += (_, _) =>
        {
            _arrivedChanges = null;
            RefreshAccountantStrip();
            RunAccountantStep(CheckArrivedChangesAsync(), "Checking for changes sent through Argo");
        };
        manager.CompanyClosed += (_, _) =>
        {
            _arrivedChanges = null;
            _mainWindowViewModel?.AccountantCopyStrip.Hide();
        };
        manager.CompanySaved += (_, _) => Dispatcher.UIThread.Post(RefreshAccountantStrip);
        AccountantCopies!.ChangesAccepted += (_, _) =>
        {
            _arrivedChanges = null;
            Dispatcher.UIThread.Post(RefreshAccountantStrip);
        };

        // Counting the changes compares the whole copy, so it waits for a pause in the accountant's editing.
        _stripRecount = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _stripRecount.Tick += (_, _) =>
        {
            _stripRecount.Stop();
            RefreshAccountantStrip();
        };
        UndoRedoManager.ChangeCompleted += (_, _) =>
        {
            if (AccountantSession != null)
            {
                _stripRecount.Stop();
                _stripRecount.Start();
            }
        };

        if (_mainWindowViewModel is not { } main)
            return;
        main.ReviewAccountantChanges.Accepted += (_, accepted) => OnAccountantChangesAccepted(accepted);
        main.ReviewAccountantChanges.TurnedDown += (_, _) =>
        {
            _arrivedChanges = null;
            _accountantLockGuard?.Rebaseline();
            RefreshAccountantStrip();
        };
        main.SendChangesBack.ReviewRequested += (_, changes) => ShowAccountantPreview(changes);
    }

    /// <summary>Shows the strip for the open company: the copy out on the client's side, or the copy being worked in on the accountant's.</summary>
    private static async void RefreshAccountantStrip()
    {
        if (_mainWindowViewModel?.AccountantCopyStrip is not { } strip)
            return;
        try
        {
            if (AccountantSession is { IsCurrent: true } session)
            {
                var count = session.IsSentBack ? 0 : (await session.ChangesAsync()).Total;
                if (AccountantSession == session)
                    strip.ShowAccountant(session, count, PreviewAccountantChangesAsync, () => { OpenSendChangesBack(); return Task.CompletedTask; });
                return;
            }

            if (AccountantCopies?.CopyOut is { } copy)
            {
                var arrived = _arrivedChanges is { } a && a.CopyId == copy.CopyId ? a : null;
                strip.ShowClient(copy, TakeAccountantBooksBackAsync, PickAccountantChangesFileAsync,
                    arrived == null ? null : () => ReviewArrivedChangesAsync(arrived));
                return;
            }

            strip.Hide();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Showing the accountant's copy strip");
        }
    }

    /// <summary>Asks Argo's server whether the accountant sent the changes for the copy out, and tells the client when they did.</summary>
    private static async Task CheckArrivedChangesAsync()
    {
        if (AccountantCopies?.CopyOut is not { } copy || CompanyManager?.CompanyData is not { } data || data.Settings.CompanyId is not { Length: > 0 } companyId
            || !HasAccountantCopyPremium || LicenseService?.GetLicenseKey() is not { Length: > 0 } key)
            return;

        var transfers = await AccountantTransfers.ListForCompanyAsync(key, LicenseService.GetDeviceId(), companyId);
        var arrived = transfers?.FirstOrDefault(t => t is { Kind: TransferKind.Changes, State: "ready", AcceptedAt: null, DownloadUrl: not null }
                                                     && t.CopyId == copy.CopyId);
        if (arrived == null || CompanyManager?.CompanyData != data)
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _arrivedChanges = arrived;
            RefreshAccountantStrip();
            var name = string.IsNullOrWhiteSpace(arrived.From) ? AccountantCopyText.Name(copy.Accountant) : arrived.From;
            AddNotification("{0} sent your books back".TranslateFormat(name), "Review the changes, then accept them or turn them down.".Translate(),
                NotificationType.Info, () => _ = ReviewArrivedChangesAsync(arrived));
        });
    }

    /// <summary>Downloads the changes that came through Argo and shows them for review.</summary>
    private static async Task ReviewArrivedChangesAsync(TransferItem arrived)
    {
        var folder = Path.Combine(AppPaths.Temp, "AccountantChanges");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, arrived.TransferId + FileFormatConstants.AccountantChangesExtension);
        _mainWindowViewModel?.ShowLoading("Downloading the changes...".Translate());
        try
        {
            if (!File.Exists(path))
                await AccountantTransfers.DownloadAsync(arrived.DownloadUrl!, path);
        }
        catch (AccountantTransferException ex)
        {
            ErrorLogger?.LogWarning($"Downloading accountant's changes failed: {ex.Message}", category: ErrorCategory.Network);
            TryDeleteFile(path);
            _mainWindowViewModel?.HideLoading();
            await ShowConnectivityErrorAsync();
            return;
        }
        _mainWindowViewModel?.HideLoading();
        await OpenAccountantChangesFileAsync(path, arrived.TransferId);
    }

    /// <summary>Asks for a changes file the accountant sent, and shows it for review.</summary>
    private static async Task PickAccountantChangesFileAsync()
    {
        if (DesktopMainWindow?.StorageProvider is not { } storage)
            return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open your accountant's changes".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.AccountantChangesFileType]
        });
        if (files.Count > 0)
            await OpenAccountantChangesFileAsync(files[0].Path.LocalPath, null);
    }

    /// <summary>Opens a changes file for the open company in the review window, or says why it cannot be.</summary>
    internal static async Task OpenAccountantChangesFileAsync(string path, string? transferId)
    {
        if (_mainWindowViewModel?.ReviewAccountantChanges is not { } review)
            return;
        if (!await review.OpenFileAsync(path, transferId) && review.LoadError is { } error)
            await ShowErrorDialogAsync("Changes from your accountant".Translate(), error);
    }

    private static void OnAccountantChangesAccepted(AcceptedAccountantChanges accepted)
    {
        _arrivedChanges = null;
        _accountantLockGuard?.Rebaseline();
        RefreshAccountantStrip();
        var name = accepted.Review.Changes.Accountant.Name is { Length: > 0 } n ? n : "Your accountant".Translate();
        AddNotification("Changes accepted".Translate(),
            "{0}'s changes are in your books. A backup was saved first.".TranslateFormat(name), NotificationType.Success);

        if (accepted.TransferId is { } transferId && LicenseService?.GetLicenseKey() is { Length: > 0 } key
            && CompanyManager?.CompanyData?.Settings.CompanyId is { Length: > 0 } companyId)
            RunAccountantStep(AccountantTransfers.MarkAcceptedAsync(key, LicenseService.GetDeviceId(), companyId, transferId,
                CompanyManager.CompanyData.Settings.Company.PayrollContactName), "Telling Argo the changes were accepted");
    }

    /// <summary>Makes the copy, records it as out, and sends it through Argo or saves it where the client picks; false when the client cancelled.</summary>
    public static async Task<bool> SendBooksToAccountantAsync(BooksToSend request, IProgress<string> progress)
    {
        if (CompanyManager?.CompanyData is not { } data || AccountantCopies is not { } copies)
            return false;

        var replace = false;
        if (copies.CopyOut is { } outNow)
        {
            if (!await ConfirmDialogAsync("Send a new copy".Translate(),
                    "{0} already has a copy of your books. Send a new one? Changes from the copy they have can no longer come back."
                        .TranslateFormat(AccountantCopyText.Name(outNow.Accountant)),
                    "Send a new copy".Translate(), "Cancel".Translate()))
                return false;
            replace = true;
        }

        var name = AccountantCopyText.Name(request.Accountant);
        var fileName = SafeFileName.Create("{0} for {1} {2}".TranslateFormat(data.Settings.Company.Name, name, DateTime.Today.ToString("yyyy-MM-dd")), "Books")
                       + FileFormatConstants.AccountantCopyExtension;
        string path;
        if (request.ThroughArgo)
        {
            var folder = Path.Combine(AppPaths.Temp, "AccountantCopies");
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, fileName);
        }
        else if (await PickSavePathAsync("Save the accountant's copy".Translate(), fileName, FileFormatConstants.AccountantCopyExtension) is { } chosen)
            path = chosen;
        else
            return false;

        progress.Report("Making the copy...".Translate());
        var made = await copies.MakeCopyAsync(path, new CopyRequest
        {
            DividingDate = request.DividingDate,
            Accountant = request.Accountant,
            Password = request.Password,
            IncludeReceipts = request.IncludeReceipts,
            ReplaceOutstanding = replace,
            OwnerName = data.Settings.Company.PayrollContactName is { Length: > 0 } owner ? owner : null
        });
        _accountantLockGuard?.Rebaseline();
        await RememberAccountantContactAsync(data, request.Accountant);
        RefreshAccountantStrip();

        if (!request.ThroughArgo)
        {
            AddNotification("Books ready for {0}".TranslateFormat(name),
                "Saved {0}. Tell {1} the password by phone or text.".TranslateFormat(Path.GetFileName(path), name), NotificationType.Success);
            return true;
        }

        try
        {
            var sent = await UploadAsync(new TransferUpload
            {
                Kind = TransferKind.Copy,
                FilePath = path,
                CompanyId = made.Manifest.CompanyId,
                CompanyName = data.Settings.Company.Name,
                OwnerName = made.Manifest.OwnerName,
                CopyId = made.Manifest.CopyId,
                DividingDate = made.Manifest.DividingDate,
                AccountantEmail = request.Accountant.Email,
                ClientEmail = data.Settings.Company.Email
            }, progress);
            TryDeleteFile(path);
            AddNotification("Books sent to {0}".TranslateFormat(name),
                sent.Emailed
                    ? "{0} gets a download link by email. Tell them the password by phone or text.".TranslateFormat(name)
                    : "Tell {0} the password by phone or text.".TranslateFormat(name), NotificationType.Success);
            return true;
        }
        catch (AccountantTransferException ex)
        {
            ErrorLogger?.LogWarning($"Sending an accountant's copy through Argo failed: {ex.Message}", category: ErrorCategory.Network);
            await SaveInsteadAsync(path, ex, "Your books are marked as with {0}, but the file could not be sent through Argo. Save it and send it yourself."
                .TranslateFormat(name), "Save the accountant's copy".Translate(), FileFormatConstants.AccountantCopyExtension);
            return true;
        }
    }

    /// <summary>Writes the changes file, which turns the copy read only, and sends it through Argo or saves it; false when the accountant cancelled.</summary>
    public static async Task<bool> SendAccountantChangesBackAsync(ChangesToSend request, IProgress<string> progress)
    {
        var session = request.Session;
        var copy = session.Copy;
        var owner = string.IsNullOrWhiteSpace(copy.OwnerName) ? copy.CompanyName : copy.OwnerName!;
        var fileName = SafeFileName.Create("{0} changes {1}".TranslateFormat(copy.CompanyName, DateTime.Today.ToString("yyyy-MM-dd")), "Changes")
                       + FileFormatConstants.AccountantChangesExtension;
        string path;
        if (request.ThroughArgo)
        {
            var folder = Path.Combine(AppPaths.Temp, "AccountantChanges");
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, fileName);
        }
        else if (await PickSavePathAsync("Save the changes".Translate(), fileName, FileFormatConstants.AccountantChangesExtension) is { } chosen)
            path = chosen;
        else
            return false;

        var profile = AccountantMode?.State.Profile;
        var identity = new AccountantIdentity
        {
            Name = profile?.Name is { Length: > 0 } n ? n : copy.Accountant.Name,
            Firm = profile?.Firm ?? copy.Accountant.Firm,
            Email = profile?.Email ?? copy.Accountant.Email,
            // The file goes to the client, so it names the licence by a fingerprint rather than carrying the key.
            Licence = LicenseService?.GetLicenseKey() is { Length: > 0 } key
                ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..16]
                : null
        };

        progress.Report("Writing the changes...".Translate());
        var header = await session.SendChangesBackAsync(path, identity, request.Note);
        RefreshAccountantStrip();

        if (!request.ThroughArgo)
        {
            AddNotification("Changes ready for {0}".TranslateFormat(owner), "Saved {0}. Send it to {1}.".TranslateFormat(Path.GetFileName(path), owner),
                NotificationType.Success);
            return true;
        }

        try
        {
            await UploadAsync(new TransferUpload
            {
                Kind = TransferKind.Changes,
                FilePath = path,
                CompanyId = header.CompanyId,
                CompanyName = header.CompanyName,
                CopyId = header.CopyId,
                DividingDate = header.DividingDate,
                Note = request.Note,
                ClientEmail = CompanyManager?.CompanyData?.Settings.Company.Email
            }, progress);
            TryDeleteFile(path);
            AddNotification("Changes sent to {0}".TranslateFormat(owner), "{0} sees them in Argo Books.".TranslateFormat(owner), NotificationType.Success);
            return true;
        }
        catch (AccountantTransferException ex)
        {
            ErrorLogger?.LogWarning($"Sending an accountant's changes through Argo failed: {ex.Message}", category: ErrorCategory.Network);
            await SaveInsteadAsync(path, ex, "The changes are written, but they could not be sent through Argo. Save the file and send it to {0} yourself.".TranslateFormat(owner),
                "Save the changes".Translate(), FileFormatConstants.AccountantChangesExtension);
            return true;
        }
    }

    private static async Task<TransferSent> UploadAsync(TransferUpload upload, IProgress<string> progress)
    {
        if (LicenseService?.GetLicenseKey() is not { Length: > 0 } key)
            throw new AccountantTransferException("Sending through Argo needs a licence on this computer.".Translate(), "UNAUTHORIZED");
        progress.Report("Sending...".Translate());
        return await AccountantTransfers.UploadAsync(upload, key, LicenseService.GetDeviceId(),
            new Progress<double>(share => progress.Report("Sending... {0}%".TranslateFormat((int)(share * 100)))));
    }

    // The file is already made and recorded, so a failed upload offers to save it rather than losing it.
    private static async Task SaveInsteadAsync(string path, AccountantTransferException ex, string message, string title, string extension)
    {
        var reason = ex.ServerMessage is { Length: > 0 } server ? server.Translate() : ConnectivityMessage.ServerUnreachable.Translate();
        await ShowWarningDialogAsync("Not sent through Argo".Translate(), message + " " + reason);
        if (await PickSavePathAsync(title, Path.GetFileName(path), extension) is { } chosen)
        {
            File.Copy(path, chosen, overwrite: true);
            TryDeleteFile(path);
        }
        else
        {
            await ShowInfoDialogAsync(title, "The file is at {0} for now. Move it somewhere safe to send it later.".TranslateFormat(path));
        }
    }

    private static async Task<string?> PickSavePathAsync(string title, string fileName, string extension)
    {
        if (DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = fileName,
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(title) { Patterns = ["*" + extension] }]
        });
        return file?.Path.LocalPath;
    }

    private static async Task RememberAccountantContactAsync(Core.Data.CompanyData data, AccountantContact contact)
    {
        var company = data.Settings.Company;
        var name = contact.Name is { Length: > 0 } n ? n : company.AccountantName;
        var email = contact.Email ?? company.AccountantEmail;
        var firm = contact.Firm ?? company.AccountantFirm;
        if (company.AccountantName == name && company.AccountantEmail == email && company.AccountantFirm == firm)
            return;
        company.AccountantName = name;
        company.AccountantEmail = email;
        company.AccountantFirm = firm;
        await SaveSettingChangeAsync("the accountant's details");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file left in the temporary folder is locked with its password, so it can wait there.
        }
    }

    /// <summary>Opens the send window for the accountant's changes, or says when they went back already.</summary>
    internal static void OpenSendChangesBack()
    {
        if (_mainWindowViewModel?.SendChangesBack is not { } window || AccountantSession is not { } session)
            return;
        if (session.SentBackAt is { } sent)
        {
            _ = ShowInfoDialogAsync("Send changes back".Translate(),
                "You sent the changes back on {0}. To do more work, ask for a new copy.".TranslateFormat(DateFormatService.Format(sent.ToLocalTime())));
            return;
        }
        RunAccountantStep(window.ShowAsync(), "Counting the accountant's changes");
    }

    private static async Task PreviewAccountantChangesAsync()
    {
        if (AccountantSession is { } session)
            ShowAccountantPreview(await session.ChangesAsync());
    }

    private static void ShowAccountantPreview(CopyChanges changes)
    {
        if (AccountantSession is not { } session || CompanyManager?.CompanyData is not { } copy)
            return;
        var client = string.IsNullOrWhiteSpace(session.Copy.OwnerName) ? session.Copy.CompanyName : session.Copy.OwnerName!;
        _mainWindowViewModel?.ReviewAccountantChanges.ShowPreview(changes, copy, client, session.DividingDate);
    }

    /// <summary>Opens an accountant's copy with the password its window took, checks it against its header and puts it on the client list.</summary>
    /// <exception cref="AccountantFileException">The password is wrong or the file was changed.</exception>
    /// <exception cref="OperationCanceledException">The owner chose to stay in the company that is open.</exception>
    public static async Task OpenAccountantCopyWithPasswordAsync(string path, string password)
    {
        if (CompanyManager is not { } manager || _mainWindowViewModel == null || manager.IsOpening)
            return;
        if (!await ConfirmLeavingCompanyAsync())
            throw new OperationCanceledException();

        _isOpeningCompany = true;
        _mainWindowViewModel.ShowLoading("Opening company...".Translate());
        StartFileOpenTiming(path, "accountant-copy");
        CopyManifest manifest;
        try
        {
            manifest = await AccountantCopyService.OpenCopyAsync(manager, path, password);
        }
        catch (CompanyAlreadyOpenException)
        {
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            await ShowCompanyAlreadyOpenAsync();
            throw new OperationCanceledException();
        }
        catch
        {
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            throw;
        }

        _isOpeningCompany = false;
        await LoadRecentCompaniesAsync();
        if (AccountantMode is { IsActive: true } mode && manager.CompanyData is { } data)
            await mode.RecordCopyOpenedAsync(data, path, manifest.CopyId, manifest.DividingDate, manager.CurrentCompanyLogoPath);
    }

    /// <summary>The password remembered for a copy's file, after a fingerprint or face check where this computer has one.</summary>
    public static async Task<string?> RecallCopyPasswordAsync(string path)
    {
        var platform = PlatformServiceFactory.GetPlatformService();
        var id = GetBiometricFileId(path);
        if (platform.GetPasswordForBiometric(id) is not { Length: > 0 })
            return null;
        if (await platform.IsBiometricAvailableAsync()
            && !await platform.AuthenticateWithBiometricAsync("Fill in the password for this accountant's copy".Translate()))
            return null;
        return platform.GetPasswordForBiometric(id);
    }

    /// <summary>Keeps a copy's password on this computer, the way a company's password is kept for fingerprint sign-in, or forgets it.</summary>
    public static void RememberCopyPassword(string path, string? password)
    {
        var platform = PlatformServiceFactory.GetPlatformService();
        var id = GetBiometricFileId(path);
        if (password is { Length: > 0 })
            platform.StorePasswordForBiometric(id, password);
        else
            platform.ClearPasswordForBiometric(id);
    }
}
