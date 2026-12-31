using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks;

/// <summary>Accountant's copies: the client's lock while one is out, and the accountant's session and rules while one is open.</summary>
public partial class App
{
    /// <summary>The client's side: making a copy, opening the changes that come back, accepting them and taking the books back.</summary>
    public static AccountantCopyService? AccountantCopies { get; private set; }

    /// <summary>The accountant's side, while the open company is an accountant's copy; null otherwise.</summary>
    public static AccountantCopySession? AccountantSession { get; private set; }

    /// <summary>Accepts an accountant's changes with the app's backup settings, and shows their history entries in version history.</summary>
    /// <exception cref="AccountantFileException">See <see cref="AccountantCopyService.AcceptChangesAsync"/>.</exception>
    public static Task<AppliedChanges> AcceptAccountantChangesAsync(ChangesReview review, IReadOnlyDictionary<string, ClashChoice> choices,
        CancellationToken cancellationToken = default) =>
        AccountantCopies!.AcceptChangesAsync(review, choices, SettingsService?.GlobalSettings.Backups ?? new Core.Models.BackupSettings(),
            events => EventLogService?.AddExternalEvents(events), cancellationToken);

    private static AccountantLockGuard? _accountantLockGuard;
    private static AccountantCopyGuard? _accountantCopyGuard;

    private static void WireAccountantBooks(Action rebaselineFiledPeriod)
    {
        var manager = CompanyManager!;
        void Log(Exception ex) => ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Accountant's copy");

        AccountantCopies = new AccountantCopyService(manager, new BackupService(ErrorLogger));
        _accountantLockGuard = new AccountantLockGuard(UndoRedoManager, () => manager.CompanyData,
            message => _ = ShowInfoDialogAsync("Books with your accountant".Translate(), message), Log);
        _accountantCopyGuard = new AccountantCopyGuard(UndoRedoManager, () => manager.CompanyData, () => AccountantSession,
            message => _ = ShowInfoDialogAsync("Accountant's copy".Translate(), message), Log);

        manager.CompanyOpened += async (_, _) =>
        {
            AccountantSession = AccountantCopySession.Start(manager);
            AccountantCopyMode.IsActive = AccountantSession != null;
            _accountantLockGuard.Rebaseline();
            _accountantCopyGuard.Rebaseline();
            if (AccountantSession == null && AccountantLock.CopyOut(manager.CompanyData) == null)
                return;
            try
            {
                // Receipts load after the dashboard paints, and the guards would read their arrival as an edit.
                await manager.EnsureReceiptsLoadedAsync();
                _accountantLockGuard.Rebaseline();
                _accountantCopyGuard.Rebaseline();
            }
            catch (Exception ex)
            {
                Log(ex);
            }
        };
        manager.CompanyClosed += (_, _) =>
        {
            AccountantSession = null;
            AccountantCopyMode.IsActive = false;
        };
        AccountantCopies.ChangesAccepted += (_, _) =>
        {
            // Undo steps hold the records as they were before the changes, so undoing one would put an accepted change back out.
            UndoRedoManager.Clear();
            rebaselineFiledPeriod();
            _accountantLockGuard.Rebaseline();
            manager.NotifyDataChanged();
        };
    }
}
