using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Changes the client accepted, and the file they came in, for the app to tell the website and show a notice.</summary>
public sealed record AcceptedAccountantChanges(ChangesReview Review, AppliedChanges Applied, string? TransferId);

/// <summary>The client sees every change the accountant made and accepts them all together, turns them down, or leaves them for later. The accountant sees the same list for their own changes so far.</summary>
public sealed partial class ReviewAccountantChangesModalViewModel : ViewModelBase
{
    private readonly Func<AccountantCopyService?> _copies;
    private readonly Func<CompanyData?> _data;
    private readonly Func<bool> _hasPremium;
    private readonly Func<ChangesReview, IReadOnlyDictionary<string, ClashChoice>, Task<AppliedChanges>> _accept;
    private readonly Func<string, string, string, Task<bool>> _confirm;
    private readonly Action _renew;
    private ChangesReview? _review;
    private string? _transferId;

    /// <param name="copies">The client's copy service for the open company.</param>
    /// <param name="data">The open company, whose names the rows use.</param>
    /// <param name="hasPremium">Whether the client has Premium now; accepting needs it, looking does not.</param>
    /// <param name="accept">Accepts every change at once, or none of them.</param>
    /// <param name="confirm">Asks the client to confirm, with a title, a message and the confirm button's words.</param>
    /// <param name="renew">Opens the upgrade window for a client whose Premium lapsed.</param>
    public ReviewAccountantChangesModalViewModel(Func<AccountantCopyService?>? copies = null, Func<CompanyData?>? data = null,
        Func<bool>? hasPremium = null, Func<ChangesReview, IReadOnlyDictionary<string, ClashChoice>, Task<AppliedChanges>>? accept = null,
        Func<string, string, string, Task<bool>>? confirm = null, Action? renew = null)
    {
        _copies = copies ?? (() => App.AccountantCopies);
        _data = data ?? (() => App.CompanyManager?.CompanyData);
        _hasPremium = hasPremium ?? (() => App.HasAccountantCopyPremium);
        _accept = accept ?? ((review, choices) => App.AcceptAccountantChangesAsync(review, choices));
        _confirm = confirm ?? ((title, message, ok) => App.ConfirmDialogAsync(title, message, ok, "Cancel".Translate()));
        _renew = renew ?? (() => App.OpenUpgradeModalForAccountant(App.CompanyManager?.CompanyData?.Settings.Company.AccountantCode));
    }

    /// <summary>Raised once the changes are in the books.</summary>
    public event EventHandler<AcceptedAccountantChanges>? Accepted;

    /// <summary>Raised once the changes are turned down and the lock is off.</summary>
    public event EventHandler? TurnedDown;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>Whether this is the accountant looking at their own changes, which has nothing to accept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClientReview), nameof(ShowAccept), nameof(ShowRenew))]
    private bool _isPreview;

    public bool IsClientReview => !IsPreview;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountantInitial))]
    private string _accountantName = string.Empty;

    public string AccountantInitial => AccountantCopyText.Initial(AccountantName);

    [ObservableProperty]
    private string _sentText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string _note = string.Empty;

    public bool HasNote => Note.Length > 0;

    public ObservableCollection<AccountantClashRow> Clashes { get; } = [];

    public bool HasClashes => Clashes.Count > 0;

    public ObservableCollection<AccountantChangeGroup> Groups { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotAllowed))]
    private string _notAllowedText = string.Empty;

    public bool HasNotAllowed => NotAllowedText.Length > 0;

    [ObservableProperty]
    private string _acceptText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAccept), nameof(ShowRenew))]
    private bool _needsRenewal;

    public bool ShowAccept => IsClientReview && !NeedsRenewal;

    public bool ShowRenew => IsClientReview && NeedsRenewal;

    [ObservableProperty]
    private string _footerText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    /// <summary>Why the last file could not be opened, for the dialog the app shows instead of the window.</summary>
    public string? LoadError { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand), nameof(TurnDownCommand), nameof(CloseCommand))]
    private bool _isBusy;

    /// <summary>Opens a changes file for the open company and shows what it would do; false with <see cref="LoadError"/> set when it cannot be opened.</summary>
    /// <param name="transferId">The file's ID on Argo's server when it came through Argo, so the accountant hears it was accepted.</param>
    public async Task<bool> OpenFileAsync(string path, string? transferId = null)
    {
        LoadError = null;
        if (_copies() is not { } copies || _data() is not { } data)
            return false;
        if (AccountantLock.IsCopy(data))
        {
            LoadError = "Changes are accepted in the company's own books. Open them from the company that sent the copy.".Translate();
            return false;
        }

        try
        {
            var review = await copies.OpenChangesAsync(path);
            ShowReview(review, data, transferId);
            return true;
        }
        catch (AccountantFileException ex)
        {
            LoadError = AccountantCopyText.ChangesError(ex.Error);
            return false;
        }
    }

    private void ShowReview(ChangesReview review, CompanyData data, string? transferId)
    {
        _review = review;
        _transferId = transferId;
        IsPreview = false;
        Error = null;

        var changes = review.Changes;
        var name = string.IsNullOrWhiteSpace(changes.Accountant.Name) ? "Your accountant".Translate() : changes.Accountant.Name;
        var count = changes.Steps.Count;
        var dividing = DateFormatService.Format(changes.DividingDate);
        AccountantName = name;
        Title = "Changes from your accountant".Translate();
        Subtitle = count == 1
            ? "{0} made 1 change to your books up to {1}".TranslateFormat(name, dividing)
            : "{0} made {1} changes to your books up to {2}".TranslateFormat(name, count, dividing);
        SentText = "Sent {0}".TranslateFormat(DateFormatService.Format(changes.SentAt.ToLocalTime()));
        Note = changes.Note ?? string.Empty;
        AcceptText = count == 1 ? "Accept the change".Translate() : "Accept all {0} changes".TranslateFormat(count);
        NeedsRenewal = !_hasPremium();
        FooterText = NeedsRenewal
            ? "Accepting changes needs Premium. You can look at them now, and accept them once you renew.".Translate()
            : "Your books are backed up before anything changes. Changes are accepted together.".Translate();
        NotAllowedText = review.NotAllowed.Count == 0 ? string.Empty : AccountantCopyText.ChangesError(AccountantFileError.ChangeNotAllowed, name);

        var text = new AccountantChangeText(data, changes.Steps);
        Clashes.Clear();
        foreach (var clash in review.Clashes)
            Clashes.Add(ClashRow(clash, name, text));
        OnPropertyChanged(nameof(HasClashes));

        Groups.Clear();
        AddGroups(text, review.Changed, review.Added, review.Removed);
        var theirs = review.AddedByClientWhileOut.Select(text.ClientRecordRow).OfType<AccountantChangeRow>().ToList();
        if (theirs.Count > 0)
            Groups.Add(new AccountantChangeGroup
            {
                Title = "Added by you while {0} had the books ({1})".TranslateFormat(name, theirs.Count),
                Detail = "{0} hasn't seen these. They stay as you entered them.".TranslateFormat(name),
                Rows = [.. theirs]
            });

        IsOpen = true;
    }

    /// <summary>Shows the accountant their own changes so far, with anything a copy does not allow listed apart.</summary>
    public void ShowPreview(CopyChanges changes, CompanyData copy, string clientName, DateTime dividingDate)
    {
        _review = null;
        _transferId = null;
        IsPreview = true;
        Error = null;
        NeedsRenewal = false;
        AccountantName = string.Empty;
        Note = string.Empty;
        SentText = string.Empty;
        Title = "Your changes so far".Translate();
        Subtitle = changes.Total == 1
            ? "1 change to {0}'s books up to {1}".TranslateFormat(clientName, DateFormatService.Format(dividingDate))
            : "{0} changes to {1}'s books up to {2}".TranslateFormat(changes.Total, clientName, DateFormatService.Format(dividingDate));
        NotAllowedText = changes.LeftOut.Count == 0 ? string.Empty
            : "{0} of your edits are outside what a copy allows, so they don't go back. Records after {1}, pay runs and the lines of sent invoices stay as {2} has them."
                .TranslateFormat(changes.LeftOut.Count, DateFormatService.Format(dividingDate), clientName);
        FooterText = changes.Total == 0 ? "You haven't changed anything in this copy yet.".Translate() : string.Empty;

        Clashes.Clear();
        OnPropertyChanged(nameof(HasClashes));
        Groups.Clear();
        var text = new AccountantChangeText(copy, changes.Steps);
        AddGroups(text, [.. changes.Steps.Where(s => s.Kind == StepKind.Changed)], [.. changes.Steps.Where(s => s.Kind == StepKind.Added)],
            [.. changes.Steps.Where(s => s.Kind == StepKind.Removed)]);
        IsOpen = true;
    }

    private void AddGroups(AccountantChangeText text, IReadOnlyList<ChangeStep> changed, IReadOnlyList<ChangeStep> added, IReadOnlyList<ChangeStep> removed)
    {
        if (changed.Count > 0)
            Groups.Add(Group("Changed ({0})".TranslateFormat(changed.Count), text.ChangedRows(changed)));
        if (added.Count > 0)
            Groups.Add(Group("Added ({0})".TranslateFormat(added.Count), [.. added.Select(text.AddedRow)]));
        if (removed.Count > 0)
            Groups.Add(Group("Removed ({0})".TranslateFormat(removed.Count), [.. removed.Select(text.RemovedRow)]));
    }

    private static AccountantChangeGroup Group(string title, List<AccountantChangeRow> rows)
    {
        var group = new AccountantChangeGroup { Title = title, Rows = [.. rows] };
        foreach (var row in rows.Where(r => r.Children.Count > 0))
        {
            row.ShowAllCommand = new RelayCommand(() =>
            {
                var at = group.Rows.IndexOf(row);
                if (at < 0)
                    return;
                group.Rows.RemoveAt(at);
                foreach (var child in row.Children.Reverse())
                    group.Rows.Insert(at, child);
            });
        }
        return group;
    }

    private static AccountantClashRow ClashRow(ChangeClash clash, string accountant, AccountantChangeText text)
    {
        var what = text.What(clash.Step.Collection, clash.Step.Record, clash.Step.Key);
        var field = clash.Field ?? string.Empty;
        string Value(System.Text.Json.Nodes.JsonNode? value) => text.ValueText(field, value) is { Length: > 0 } t ? t : "None".Translate();

        return clash.Kind switch
        {
            ClashKind.ClientRemoved => new AccountantClashRow
            {
                Clash = clash,
                Title = "{0} changed \"{1}\", which you removed".TranslateFormat(accountant, what),
                Detail = "Keep it removed, or put it back with {0}'s changes.".TranslateFormat(accountant),
                Yours = "Keep it removed".Translate(),
                Theirs = "Put it back".Translate()
            },
            ClashKind.BothAdded => new AccountantClashRow
            {
                Clash = clash,
                Title = "You and {0} both added \"{1}\"".TranslateFormat(accountant, what),
                Detail = "Pick the one to keep.".Translate(),
                Yours = "Keep yours".Translate(),
                Theirs = "Keep {0}'s".TranslateFormat(accountant)
            },
            _ when field == "name" => new AccountantClashRow
            {
                Clash = clash,
                Title = "You and {0} both renamed \"{1}\"".TranslateFormat(accountant, Value(clash.CopyValue)),
                Detail = "Pick the name to keep. Every record that uses it shows the one you pick.".Translate(),
                Yours = "Yours: {0}".TranslateFormat(Value(clash.ClientValue)),
                Theirs = "{0}'s: {1}".TranslateFormat(accountant, Value(clash.AccountantValue))
            },
            _ => new AccountantClashRow
            {
                Clash = clash,
                Title = "You and {0} both changed \"{1}\"".TranslateFormat(accountant, what),
                Detail = "{0}. Pick the one to keep.".TranslateFormat(AccountantChangeText.FieldLabel(field)),
                Yours = "Yours: {0}".TranslateFormat(Value(clash.ClientValue)),
                Theirs = "{0}'s: {1}".TranslateFormat(accountant, Value(clash.AccountantValue))
            }
        };
    }

    private bool IsIdle() => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task Accept()
    {
        if (_review is not { } review)
            return;
        Error = null;

        if (!_hasPremium())
        {
            NeedsRenewal = true;
            Renew();
            return;
        }
        if (!review.CanAccept)
        {
            Error = AccountantCopyText.ChangesError(AccountantFileError.ChangeNotAllowed, AccountantName);
            return;
        }
        if (Clashes.Any(c => c.Choice == null))
        {
            Error = AccountantCopyText.ChangesError(AccountantFileError.ClashesNotChosen);
            return;
        }

        IsBusy = true;
        try
        {
            var choices = Clashes.ToDictionary(c => c.Clash.Id, c => c.Choice!.Value);
            var applied = await _accept(review, choices);
            IsOpen = false;
            _review = null;
            Accepted?.Invoke(this, new AcceptedAccountantChanges(review, applied, _transferId));
        }
        catch (AccountantFileException ex)
        {
            Error = AccountantCopyText.ChangesError(ex.Error, AccountantName);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Accepting an accountant's changes");
            Error = AccountantCopyText.ChangesError(AccountantFileError.ApplyFailed);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task TurnDown()
    {
        if (_review is not { } review || _copies() is not { } copies)
            return;
        Error = null;

        if (!await _confirm("Turn down these changes".Translate(),
                "Turn down {0}'s changes? Your books stay as they are and the lock comes off. These changes can't be accepted later.".TranslateFormat(AccountantName),
                "Turn down".Translate()))
            return;

        IsBusy = true;
        try
        {
            await copies.TurnDownAsync(review);
            IsOpen = false;
            _review = null;
            TurnedDown?.Invoke(this, EventArgs.Empty);
        }
        catch (AccountantFileException ex)
        {
            Error = AccountantCopyText.ChangesError(ex.Error, AccountantName);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Renew()
    {
        IsOpen = false;
        _renew();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Close() => IsOpen = false;
}
