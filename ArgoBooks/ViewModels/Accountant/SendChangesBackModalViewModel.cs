using System.Collections.ObjectModel;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>How the accountant sends the changes back: what the window collected, for the app to write and send.</summary>
public sealed record ChangesToSend(AccountantCopySession Session, string? Note, bool ThroughArgo);

/// <summary>The accountant sends the changes made in a copy back to the client: counted by kind, with a note, through Argo or as a file.</summary>
public sealed partial class SendChangesBackModalViewModel : ViewModelBase
{
    private readonly Func<AccountantCopySession?> _session;
    private readonly Func<ChangesToSend, IProgress<string>, Task<bool>> _send;
    private CopyChanges? _changes;

    /// <param name="session">The accountant's open copy.</param>
    /// <param name="send">Writes the changes file and sends or saves it, reporting progress; false when the accountant cancelled.</param>
    public SendChangesBackModalViewModel(Func<AccountantCopySession?>? session = null, Func<ChangesToSend, IProgress<string>, Task<bool>>? send = null)
    {
        _session = session ?? (() => App.AccountantSession);
        _send = send ?? App.SendAccountantChangesBackAsync;
    }

    /// <summary>Raised when the accountant asks to see every change, which the review window shows.</summary>
    public event EventHandler<CopyChanges>? ReviewRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _toText = string.Empty;

    public ObservableCollection<AccountantChangeCount> ByKind { get; } = [];

    [ObservableProperty]
    private string _totalChanged = string.Empty;

    [ObservableProperty]
    private string _totalAdded = string.Empty;

    [ObservableProperty]
    private string _totalRemoved = string.Empty;

    [ObservableProperty]
    private string _noteLabel = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveTheFile))]
    private bool _throughArgo = true;

    public bool SaveTheFile
    {
        get => !ThroughArgo;
        set => ThroughArgo = !value;
    }

    [ObservableProperty]
    private string _throughArgoDetail = string.Empty;

    [ObservableProperty]
    private string _lockText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string _warning = string.Empty;

    public bool HasWarning => Warning.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    [ObservableProperty]
    private string _busyText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(CloseCommand))]
    private bool _isBusy;

    /// <summary>Counts the changes so far and shows the window; false when no copy is open or its changes went back already.</summary>
    public async Task<bool> ShowAsync()
    {
        if (_session() is not { IsSentBack: false } session)
            return false;

        _changes = await session.ChangesAsync();
        var copy = session.Copy;
        var owner = string.IsNullOrWhiteSpace(copy.OwnerName) ? null : copy.OwnerName;
        ToText = owner == null ? "To {0}".TranslateFormat(copy.CompanyName) : "To {0}, {1}".TranslateFormat(owner, copy.CompanyName);
        NoteLabel = owner == null ? "Note to the client".Translate() : "Note to {0}".TranslateFormat(owner);
        var who = owner ?? copy.CompanyName;
        ThroughArgoDetail = "{0} sees them in Argo Books and by email. Argo's server holds only the locked file.".TranslateFormat(who);
        LockText = "The file is locked with the password {0} chose for this copy. Once it's sent, this copy turns read only.".TranslateFormat(who);

        ByKind.Clear();
        foreach (var count in _changes.Counts)
            ByKind.Add(AccountantChangeCount.From(AccountantChangeText.KindOf(CollectionOf(count.EntityType)), count.Changed, count.Added, count.Removed));
        TotalChanged = _changes.Counts.Sum(c => c.Changed).ToString(System.Globalization.CultureInfo.CurrentCulture);
        TotalAdded = _changes.Counts.Sum(c => c.Added).ToString(System.Globalization.CultureInfo.CurrentCulture);
        TotalRemoved = _changes.Counts.Sum(c => c.Removed).ToString(System.Globalization.CultureInfo.CurrentCulture);

        Warning = _changes.Total == 0
            ? "You haven't changed anything in this copy. Sending tells {0} the books need no changes.".TranslateFormat(who)
            : _changes.LeftOut.Count > 0
                ? "{0} of your edits are outside what a copy allows, so they don't go back.".TranslateFormat(_changes.LeftOut.Count)
                : string.Empty;
        Note = string.Empty;
        ThroughArgo = true;
        Error = null;
        IsOpen = true;
        return true;
    }

    private static string CollectionOf(string entityType) =>
        BookCollections.All.FirstOrDefault(c => c.EntityType == entityType)?.Name ?? entityType;

    [RelayCommand]
    private void ReviewEvery()
    {
        if (_changes is { } changes)
            ReviewRequested?.Invoke(this, changes);
    }

    private bool IsIdle() => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task Send()
    {
        if (_session() is not { } session)
            return;

        Error = null;
        IsBusy = true;
        try
        {
            if (await _send(new ChangesToSend(session, Note, ThroughArgo), new Progress<string>(text => BusyText = text)))
                IsOpen = false;
        }
        catch (AccountantFileException ex) when (ex.Error == AccountantFileError.SentBack)
        {
            IsOpen = false;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Sending an accountant's changes back");
            Error = "The changes could not be sent: {0}".TranslateFormat(Helpers.ErrorText.For(ex));
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Close() => IsOpen = false;
}
