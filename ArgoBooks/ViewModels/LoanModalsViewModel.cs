using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the loan modals: the loan form, the payment and borrowing form, a loan's history and the filter.
/// </summary>
public partial class LoanModalsViewModel : ViewModelBase
{
    /// <summary>Raised whenever a loan or an entry is added, changed or removed, including by undo.</summary>
    public event EventHandler? LoansChanged;

    public event EventHandler? FiltersApplied;

    public event EventHandler? FiltersCleared;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private void RaiseLoansChanged()
    {
        if (IsHistoryOpen && HistoryLoan != null)
            LoadHistory();
        LoansChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Record(string description, LoanBookChange change) => Record(description, change.Undo, change.Redo);

    private void Record(string description, Action undo, Action redo)
    {
        var data = Data;
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                undo();
                data?.MarkAsModified();
                RaiseLoansChanged();
            },
            () =>
            {
                redo();
                data?.MarkAsModified();
                RaiseLoansChanged();
            }));
        data?.MarkAsModified();
        RaiseLoansChanged();
    }

    private static bool TryParseNumber(string? text, out decimal value)
    {
        value = 0m;
        return !string.IsNullOrWhiteSpace(text)
            && (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value));
    }

    private static string Money(decimal amount, string currency) => CurrencyInfo.FormatAmount(amount, currency);

    private static void Note(Dictionary<string, FieldChange> changes, string name, string? oldValue, string? newValue)
    {
        if (oldValue != newValue)
            changes[name] = new FieldChange { OldValue = oldValue, NewValue = newValue };
    }

    private static string RateString(decimal? rate) => rate?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>A loan's entries in the order they happened, which is how a running balance is read.</summary>
    internal static List<LoanEntry> InOrder(CompanyData data, string loanId) =>
        data.LoanEntries.Where(e => e.LoanId == loanId)
            .OrderBy(e => e.Date.Date).ThenBy(e => e.CreatedAt).ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToList();

    private static IEnumerable<LoanEntry> OtherEntries(CompanyData data, string loanId, string? exceptEntryId) =>
        data.LoanEntries.Where(e => e.LoanId == loanId && e.Id != exceptEntryId);

    #region Loan Form

    [ObservableProperty]
    private bool _isLoanFormOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoanFormTitle))]
    private bool _isLoanEditMode;

    public string LoanFormTitle => IsLoanEditMode ? "Edit Loan".Translate() : "New Loan".Translate();

    [ObservableProperty]
    private string _formName = string.Empty;

    [ObservableProperty]
    private string _formLender = string.Empty;

    [ObservableProperty]
    private string _formRateText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountLabel), nameof(DateLabel))]
    private bool _formIsExisting;

    [ObservableProperty]
    private string _formAmountText = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _formDate = DateTimeOffset.Now;

    [ObservableProperty]
    private string _formNotes = string.Empty;

    [ObservableProperty]
    private string? _formNameError;

    [ObservableProperty]
    private string? _formRateError;

    [ObservableProperty]
    private string? _formAmountError;

    [ObservableProperty]
    private string? _formDateError;

    public string AmountLabel => FormIsExisting ? "Balance owed".Translate() : "Amount borrowed".Translate();

    public string DateLabel => FormIsExisting ? "Owed on".Translate() : "Date borrowed".Translate();

    private Loan? _editingLoan;

    partial void OnFormIsExistingChanged(bool value)
    {
        if (value && !IsLoanEditMode && Data?.Settings.OpeningBalance is { } opening)
            FormDate = new DateTimeOffset(opening.Date);
    }

    [RelayCommand]
    public void OpenNewLoan()
    {
        _editingLoan = null;
        IsLoanEditMode = false;
        FormName = string.Empty;
        FormLender = string.Empty;
        FormRateText = string.Empty;
        FormIsExisting = false;
        FormAmountText = string.Empty;
        FormDate = DateTimeOffset.Now;
        FormNotes = string.Empty;
        ClearLoanErrors();
        _loanOriginal = CaptureLoan();
        IsLoanFormOpen = true;
    }

    [RelayCommand]
    public void OpenEditLoan(Loan? loan)
    {
        if (loan == null) return;
        _editingLoan = loan;
        IsLoanEditMode = true;
        FormName = loan.Name;
        FormLender = loan.Lender;
        FormRateText = RateString(loan.AnnualRatePercent);
        FormNotes = loan.Notes;
        ClearLoanErrors();
        _loanOriginal = CaptureLoan();
        IsLoanFormOpen = true;
    }

    private void ClearLoanErrors()
    {
        FormNameError = null;
        FormRateError = null;
        FormAmountError = null;
        FormDateError = null;
    }

    private sealed record LoanFormState(string Name, string Lender, string Rate, bool IsExisting, string Amount, DateTimeOffset? Date, string Notes);

    // The form as it opened, so closing it only asks to discard when something was changed.
    private LoanFormState? _loanOriginal;

    private LoanFormState CaptureLoan() => new(FormName, FormLender, FormRateText, FormIsExisting, FormAmountText, FormDate, FormNotes);

    [RelayCommand]
    public async Task RequestCloseLoanFormAsync()
    {
        if (CaptureLoan() != _loanOriginal && !(IsLoanEditMode ? await ConfirmDiscardEditsAsync() : await ConfirmDiscardNewAsync()))
            return;
        IsLoanFormOpen = false;
    }

    [RelayCommand]
    public void SaveLoan()
    {
        var data = Data;
        ClearLoanErrors();
        if (data == null) return;

        var name = FormName.Trim();
        decimal? rate = null;
        var valid = true;

        if (name.Length == 0)
        {
            FormNameError = "Enter a name.".Translate();
            valid = false;
        }

        if (!string.IsNullOrWhiteSpace(FormRateText))
        {
            if (TryParseNumber(FormRateText, out var parsed) && parsed is >= 0m and <= 100m)
            {
                rate = parsed;
            }
            else
            {
                FormRateError = "Enter a rate from 0 to 100.".Translate();
                valid = false;
            }
        }

        var amount = 0m;
        if (_editingLoan == null)
        {
            if (!TryParseNumber(FormAmountText, out amount) || amount <= 0m)
            {
                FormAmountError = "Enter an amount above zero.".Translate();
                valid = false;
            }

            if (FormDate == null)
            {
                FormDateError = "Choose a date.".Translate();
                valid = false;
            }
        }

        if (!valid) return;

        if (_editingLoan is { } loan)
        {
            var edited = loan.Clone();
            edited.Name = name;
            edited.Lender = FormLender.Trim();
            edited.AnnualRatePercent = rate;
            edited.Notes = FormNotes.Trim();
            edited.UpdatedAt = DateTime.UtcNow;

            var changes = new Dictionary<string, FieldChange>();
            Note(changes, "Name", loan.Name, edited.Name);
            Note(changes, "Lender", loan.Lender, edited.Lender);
            Note(changes, "Rate", RateString(loan.AnnualRatePercent), RateString(edited.AnnualRatePercent));
            Note(changes, "Notes", loan.Notes, edited.Notes);

            if (changes.Count > 0)
            {
                App.EventLogService?.SetPendingChanges(changes);
                Record($"Edit loan '{loan.Id}'", LoanBook.UpdateLoan(data, loan, edited));
            }
        }
        else
        {
            var currency = data.Settings.Localization.Currency;
            var added = new Loan
            {
                Name = name,
                Lender = FormLender.Trim(),
                AnnualRatePercent = rate,
                Currency = currency,
                Notes = FormNotes.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            var first = new LoanEntry
            {
                Date = FormDate!.Value.Date,
                Kind = FormIsExisting ? LoanEntryKind.Opening : LoanEntryKind.Borrowed,
                Amount = amount,
                CreatedAt = DateTime.UtcNow
            };
            var change = LoanBook.CreateLoan(data, added, first);
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LoanCreated, FormIsExisting ? "existing" : "new");
            Record($"Add loan '{added.Id}'", change);
        }

        IsLoanFormOpen = false;
    }

    [RelayCommand]
    public async Task DeleteLoan(Loan? loan)
    {
        try
        {
            var data = Data;
            if (data == null || loan == null) return;

            var count = data.LoanEntries.Count(e => e.LoanId == loan.Id);
            var question = count == 1
                ? "Delete {0} and its 1 entry?".TranslateFormat(loan.Name)
                : "Delete {0} and its {1} entries?".TranslateFormat(loan.Name, count);
            if (!await ConfirmDeleteAsync("Delete Loan".Translate(), question))
                return;

            var entryIds = data.LoanEntries.Where(e => e.LoanId == loan.Id).Select(e => e.Id).ToHashSet();
            RecordDelete($"Delete loan '{loan.Id}'", data, LoanBook.DeleteLoan(data, loan), entryIds);
            if (HistoryLoan == loan)
                CloseHistory();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Loans.DeleteLoan");
        }
    }

    #endregion

    #region Entry Form

    [ObservableProperty]
    private bool _isEntryFormOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EntryFormTitle))]
    private bool _isEntryEditMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EntryFormTitle), nameof(IsPayment))]
    private LoanEntryKind _entryKind = LoanEntryKind.Payment;

    public string EntryFormTitle => (IsEntryEditMode, EntryKind) switch
    {
        (false, LoanEntryKind.Payment) => "Record Payment".Translate(),
        (false, _) => "Borrow More".Translate(),
        (true, LoanEntryKind.Payment) => "Edit Payment".Translate(),
        (true, LoanEntryKind.Opening) => "Edit Opening Balance".Translate(),
        _ => "Edit Borrowing".Translate()
    };

    public bool IsPayment => EntryKind == LoanEntryKind.Payment;

    [ObservableProperty]
    private IReadOnlyList<Loan> _loanOptions = [];

    [ObservableProperty]
    private Loan? _selectedLoan;

    [ObservableProperty]
    private DateTimeOffset? _entryDate = DateTimeOffset.Now;

    [ObservableProperty]
    private string _entryAmountText = string.Empty;

    [ObservableProperty]
    private string _entryInterestText = string.Empty;

    [ObservableProperty]
    private string? _interestHint;

    [ObservableProperty]
    private string _principalText = string.Empty;

    [ObservableProperty]
    private string _owedAfterText = string.Empty;

    [ObservableProperty]
    private string _entryDescription = string.Empty;

    [ObservableProperty]
    private string _entryNotes = string.Empty;

    [ObservableProperty]
    private string? _entryAmountError;

    [ObservableProperty]
    private string? _entryInterestError;

    [ObservableProperty]
    private string? _entryDateError;

    private LoanEntry? _editingEntry;
    private bool _loadingEntry;
    private bool _fillingInterest;
    private bool _interestTyped;

    partial void OnSelectedLoanChanged(Loan? value) => EntryInputsChanged();

    partial void OnEntryDateChanged(DateTimeOffset? value) => EntryInputsChanged();

    partial void OnEntryAmountTextChanged(string value) => EntryInputsChanged();

    partial void OnEntryInterestTextChanged(string value)
    {
        if (!_fillingInterest && !_loadingEntry)
            _interestTyped = true;
        RefreshEntryFigures();
        if (!_loadingEntry) RefreshEntryDateLock();
    }

    private void EntryInputsChanged()
    {
        if (_loadingEntry) return;
        FillInterest();
        RefreshEntryFigures();
        RefreshEntryDateLock();
    }

    // Only a payment with interest books an expense, so only that is held to the filed dates, and an entry whose interest is already filed stays held.
    private void RefreshEntryDateLock() =>
        EntryDateError = (RecordsInterest() ? FiledPeriodText.FormError(Data, EntryDate) : null) ?? FiledInterestError();

    private string? FiledInterestError() =>
        Data is { } data && _editingEntry != null && data.Expenses.FirstOrDefault(e => e.Id == _editingEntry.InterestExpenseId) is { } expense
            ? FiledPeriodText.FormError(data, new DateTimeOffset(expense.Date))
            : null;

    private bool RecordsInterest() =>
        IsPayment && TryParseNumber(EntryInterestText, out var interest) && interest > 0m;

    private void FillInterest()
    {
        InterestHint = null;
        if (!IsPayment || SelectedLoan is not { } loan || Data is not { } data)
            return;

        if (loan.AnnualRatePercent is { } rate)
            InterestHint = "Worked out from the {0}% rate. Use the interest on your lender's statement.".TranslateFormat(
                rate.ToString("0.##", CultureInfo.CurrentCulture));
        if (_interestTyped || EntryDate == null)
            return;

        var suggested = LoanBalances.SuggestInterest(data, loan, EntryDate.Value.Date, _editingEntry?.Id);
        _fillingInterest = true;
        EntryInterestText = suggested?.ToString("0.00", CultureInfo.CurrentCulture) ?? string.Empty;
        _fillingInterest = false;
    }

    private void RefreshEntryFigures()
    {
        PrincipalText = string.Empty;
        OwedAfterText = string.Empty;
        if (SelectedLoan is not { } loan || Data is not { } data || EntryDate == null)
            return;

        // Figures from an empty amount would read as a negative principal.
        if (!TryParseNumber(EntryAmountText, out var amount))
            return;
        TryParseNumber(EntryInterestText, out var interest);
        var principal = amount - interest;

        // The first entry has nothing before it, so its own amount is what is owed after it.
        var before = LoanBalances.OwedOn(data, loan.Id, EntryDate.Value.Date, _editingEntry?.Id);
        var after = EntryKind switch
        {
            LoanEntryKind.Payment => before - principal,
            LoanEntryKind.Opening => amount,
            _ => before + amount
        };

        if (IsPayment)
            PrincipalText = Money(principal, loan.Currency);
        OwedAfterText = Money(after, loan.Currency);
    }

    private void OpenEntryForm(LoanEntryKind kind, Loan? loan, LoanEntry? editing)
    {
        var data = Data;
        if (data == null) return;

        _bankLineMatch = null;
        _loadingEntry = true;
        _editingEntry = editing;
        IsEntryEditMode = editing != null;
        EntryKind = kind;
        LoanOptions = data.Loans.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        SelectedLoan = loan ?? (kind == LoanEntryKind.Payment
            ? LoanOptions.FirstOrDefault(l => LoanBalances.OwedOn(data, l.Id, DateTime.MaxValue) > 0m)
            : null) ?? LoanOptions.FirstOrDefault();
        EntryDate = editing != null ? new DateTimeOffset(editing.Date) : DateTimeOffset.Now;
        EntryAmountText = editing?.Amount.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
        EntryInterestText = editing is { Kind: LoanEntryKind.Payment }
            ? editing.Interest.ToString(CultureInfo.CurrentCulture)
            : string.Empty;
        EntryDescription = editing?.Description ?? string.Empty;
        EntryNotes = editing?.Notes ?? string.Empty;
        EntryAmountError = null;
        EntryInterestError = null;
        EntryDateError = null;
        _interestTyped = editing != null;
        _loadingEntry = false;

        FillInterest();
        RefreshEntryDateLock();
        RefreshEntryFigures();
        _entryOriginal = CaptureEntry();
        IsEntryFormOpen = true;
    }

    /// <summary>Opens the payment form, or the New Loan form when there is no loan to pay yet.</summary>
    public void OpenRecordPaymentOrNewLoan()
    {
        if (Data?.Loans.Count > 0)
            OpenRecordPayment();
        else
            OpenNewLoan();
    }

    [RelayCommand]
    public void OpenRecordPayment(Loan? loan = null) => OpenEntryForm(LoanEntryKind.Payment, loan, null);

    [RelayCommand]
    public void OpenBorrowMore(Loan? loan = null) => OpenEntryForm(LoanEntryKind.Borrowed, loan, null);

    // Set while the form was opened from a bank line, and run once the entry is saved.
    private Func<LoanEntry, (Action Undo, Action Redo)>? _bankLineMatch;

    /// <summary>Opens the entry form filled in from a bank line. Saving records the entry and then runs <paramref name="match"/>, as one undo step.</summary>
    public void OpenEntryForBankLine(LoanEntryKind kind, DateTime date, decimal amount, string description,
        Func<LoanEntry, (Action Undo, Action Redo)> match)
    {
        OpenEntryForm(kind, null, null);
        if (!IsEntryFormOpen) return;

        EntryDate = new DateTimeOffset(date.Date);
        EntryAmountText = amount.ToString(CultureInfo.CurrentCulture);
        EntryDescription = description;
        _entryOriginal = CaptureEntry();
        _bankLineMatch = match;
    }

    [RelayCommand]
    public void OpenEditEntry(LoanEntry? entry)
    {
        if (entry == null || Data is not { } data) return;
        var loan = data.Loans.FirstOrDefault(l => l.Id == entry.LoanId);
        if (loan == null) return;
        OpenEntryForm(entry.Kind, loan, entry);
    }

    [RelayCommand]
    public void CloseEntryForm() => IsEntryFormOpen = false;

    private sealed record EntryFormState(Loan? Loan, DateTimeOffset? Date, string Amount, string Interest, string Description, string Notes);

    // The form as it opened, so closing it only asks to discard when something was changed.
    private EntryFormState? _entryOriginal;

    private EntryFormState CaptureEntry() => new(SelectedLoan, EntryDate, EntryAmountText, EntryInterestText, EntryDescription, EntryNotes);

    [RelayCommand]
    public async Task RequestCloseEntryFormAsync()
    {
        if (CaptureEntry() != _entryOriginal && !(IsEntryEditMode ? await ConfirmDiscardEditsAsync() : await ConfirmDiscardNewAsync()))
            return;
        IsEntryFormOpen = false;
    }

    [RelayCommand]
    public void SaveEntry()
    {
        var data = Data;
        EntryAmountError = null;
        EntryInterestError = null;
        EntryDateError = null;
        if (data == null || SelectedLoan == null)
            return;

        if (EntryDate == null)
        {
            EntryDateError = "Choose a date.".Translate();
            return;
        }

        RefreshEntryDateLock();
        if (EntryDateError != null) return;

        var loan = _editingEntry != null
            ? data.Loans.FirstOrDefault(l => l.Id == _editingEntry.LoanId) ?? SelectedLoan
            : SelectedLoan;
        var date = EntryDate.Value.Date;

        if (!TryParseNumber(EntryAmountText, out var amount) || amount <= 0m)
        {
            EntryAmountError = "Enter an amount above zero.".Translate();
            return;
        }

        var interest = 0m;
        if (IsPayment)
        {
            if (!string.IsNullOrWhiteSpace(EntryInterestText)
                && (!TryParseNumber(EntryInterestText, out interest) || interest < 0m || interest > amount))
            {
                EntryInterestError = "Interest can't be more than the payment.".Translate();
                return;
            }

            var owed = LoanBalances.LowestOwedFrom(OtherEntries(data, loan.Id, _editingEntry?.Id), date);
            if (amount - interest > owed)
            {
                EntryAmountError = "This pays more than is owed ({0}).".TranslateFormat(Money(Math.Max(owed, 0m), loan.Currency));
                return;
            }
        }
        else if (_editingEntry is { } editing)
        {
            var moved = editing.Clone();
            moved.Date = date;
            moved.Amount = amount;
            if (!LoanBalances.NeverOwesLessThanZero(OtherEntries(data, loan.Id, editing.Id).Append(moved)))
            {
                EntryAmountError = "Later payments would pay more than is owed.".Translate();
                return;
            }
        }

        var description = EntryDescription.Trim();
        var notes = EntryNotes.Trim();

        if (_editingEntry is { } entry)
        {
            var edited = entry.Clone();
            edited.Date = date;
            edited.Amount = amount;
            edited.Interest = interest;
            edited.Description = description;
            edited.Notes = notes;
            edited.UpdatedAt = DateTime.UtcNow;

            var changes = new Dictionary<string, FieldChange>();
            Note(changes, "Date", entry.Date.ToString("yyyy-MM-dd"), date.ToString("yyyy-MM-dd"));
            Note(changes, "Amount", entry.Amount.ToString(CultureInfo.InvariantCulture), amount.ToString(CultureInfo.InvariantCulture));
            Note(changes, "Interest", entry.Interest.ToString(CultureInfo.InvariantCulture), interest.ToString(CultureInfo.InvariantCulture));
            Note(changes, "Description", entry.Description, description);
            Note(changes, "Notes", entry.Notes, notes);

            if (changes.Count > 0)
            {
                App.EventLogService?.SetPendingChanges(changes);
                Record($"Edit loan entry '{entry.Id}'", LoanBook.UpdateEntry(data, entry, edited));
            }
        }
        else
        {
            var added = new LoanEntry
            {
                LoanId = loan.Id,
                Date = date,
                Kind = EntryKind,
                Amount = amount,
                Interest = interest,
                Description = description,
                Notes = notes,
                ImportSource = _bankLineMatch != null ? "Bank matching" : null,
                CreatedAt = DateTime.UtcNow
            };
            var change = LoanBook.AddEntry(data, added);
            var recorded = IsPayment ? $"Add loan payment '{added.Id}'" : $"Add loan borrowing '{added.Id}'";
            if (_bankLineMatch is { } match)
            {
                var (undoMatch, redoMatch) = match(added);
                Record(recorded,
                    () =>
                    {
                        undoMatch();
                        change.Undo();
                    },
                    () =>
                    {
                        change.Redo();
                        redoMatch();
                    });
            }
            else
            {
                Record(recorded, change);
            }
        }

        _bankLineMatch = null;
        IsEntryFormOpen = false;
    }

    // A bank line matched to a deleted entry is unmatched with it, and matched again if it comes back.
    private void RecordDelete(string description, CompanyData data, LoanBookChange change, HashSet<string> entryIds)
    {
        var lines = data.BankImportSessions.SelectMany(s => s.Lines)
            .Where(l => l.MatchedRecordType == BookRecordType.Loan && l.MatchedRecordId != null && entryIds.Contains(l.MatchedRecordId))
            .Select(l => (Line: l, l.MatchStatus, l.MatchedRecordId, l.MatchedDate, l.MatchConfidence))
            .ToList();
        void Release()
        {
            foreach (var (line, _, _, _, _) in lines)
                new BankMatchingService().RejectMatch(line);
        }
        void Restore()
        {
            foreach (var (line, status, recordId, date, confidence) in lines)
            {
                line.MatchStatus = status;
                line.MatchedRecordType = BookRecordType.Loan;
                line.MatchedRecordId = recordId;
                line.MatchedDate = date;
                line.MatchConfidence = confidence;
            }
        }

        Release();
        Record(description,
            () =>
            {
                change.Undo();
                Restore();
            },
            () =>
            {
                change.Redo();
                Release();
            });
    }

    [RelayCommand]
    public async Task DeleteEntry(LoanEntry? entry)
    {
        try
        {
            var data = Data;
            if (data == null || entry == null) return;

            // The earliest entry is what the loan starts from, so only deleting the loan removes it.
            if (InOrder(data, entry.LoanId).FirstOrDefault() == entry) return;

            if (entry.Kind != LoanEntryKind.Payment && !LoanBalances.NeverOwesLessThanZero(OtherEntries(data, entry.LoanId, entry.Id)))
            {
                await App.ShowWarningDialogAsync("Delete Loan Entry".Translate(), "Later payments would pay more than is owed.".Translate());
                return;
            }

            var message = "Are you sure you want to delete this entry?\n\n{0}".TranslateFormat(
                string.IsNullOrWhiteSpace(entry.Description) ? entry.Id : $"{entry.Id}: {entry.Description}");
            if (!await ConfirmDeleteAsync("Delete Loan Entry".Translate(), message))
                return;

            RecordDelete($"Delete loan entry '{entry.Id}'", data, LoanBook.DeleteEntry(data, entry), [entry.Id]);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Loans.DeleteEntry");
        }
    }

    #endregion

    #region History

    [ObservableProperty]
    private bool _isHistoryOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryTitle))]
    private Loan? _historyLoan;

    public string HistoryTitle => HistoryLoan == null ? string.Empty : "{0} History".TranslateFormat(HistoryLoan.Name);

    public ObservableCollection<LoanEntryDisplayItem> HistoryEntries { get; } = [];

    [RelayCommand]
    public void OpenHistory(Loan? loan)
    {
        if (loan == null) return;
        HistoryLoan = loan;
        LoadHistory();
        IsHistoryOpen = true;
    }

    private void LoadHistory()
    {
        HistoryEntries.Clear();
        if (HistoryLoan is not { } loan || Data is not { } data) return;

        var ordered = InOrder(data, loan.Id);
        var items = new List<LoanEntryDisplayItem>();
        var owed = 0m;
        foreach (var entry in ordered)
        {
            owed += entry.OwedChange;
            items.Add(new LoanEntryDisplayItem(entry, loan, owed, canDelete: entry != ordered[0], FiledPeriodText.LoanEntryTooltip(data, entry)));
        }

        items.Reverse();
        foreach (var item in items)
            HistoryEntries.Add(item);
    }

    [RelayCommand]
    public void CloseHistory()
    {
        IsHistoryOpen = false;
        HistoryLoan = null;
        HistoryEntries.Clear();
    }

    #endregion

    #region Filter

    [ObservableProperty]
    private bool _isFilterOpen;

    [ObservableProperty]
    private string _filterStatus = "All";

    public ObservableCollection<string> StatusOptions { get; } = ["All", "Owing", "Paid off"];

    private sealed record FilterValues(string Status)
    {
        public static readonly FilterValues Default = new("All");
    }

    private FilterSnapshot<FilterValues>? _filters;

    private FilterSnapshot<FilterValues> Filters => _filters ??= new(FilterValues.Default,
        () => new(FilterStatus),
        v => FilterStatus = v.Status);

    /// <summary>How many filters are applied, for the page's Filter button.</summary>
    public int ActiveFilterCount { get; private set; }

    [RelayCommand]
    public void OpenFilter()
    {
        Filters.Capture();
        IsFilterOpen = true;
    }

    /// <summary>Closes the filter modal, asking first and putting the filters back if they were changed.</summary>
    [RelayCommand]
    public async Task RequestCloseFilterAsync()
    {
        if (await Filters.ConfirmDiscardAsync(ConfirmDiscardFiltersAsync))
            IsFilterOpen = false;
    }

    [RelayCommand]
    public void ApplyFilters()
    {
        ActiveFilterCount = Filters.ActiveCount;
        FiltersApplied?.Invoke(this, EventArgs.Empty);
        IsFilterOpen = false;
    }

    [RelayCommand]
    public void ClearFilters()
    {
        Filters.Reset();
        ActiveFilterCount = 0;
        FiltersCleared?.Invoke(this, EventArgs.Empty);
        IsFilterOpen = false;
    }

    #endregion
}

/// <summary>Display model for one line in a loan's history.</summary>
public class LoanEntryDisplayItem(LoanEntry entry, Loan loan, decimal owedAfter, bool canDelete, string? lockedTooltip = null)
{
    public LoanEntry Entry { get; } = entry;

    public string Id => Entry.Id;

    public string DateText => DateFormatService.Format(Entry.Date);

    public string KindText => Entry.Kind switch
    {
        LoanEntryKind.Opening => "Opening balance".Translate(),
        LoanEntryKind.Borrowed => "Borrowed".Translate(),
        _ => "Payment".Translate()
    };

    public string AmountText => CurrencyInfo.FormatAmount(Entry.Amount, loan.Currency);

    public string InterestText => Entry.Kind == LoanEntryKind.Payment ? CurrencyInfo.FormatAmount(Entry.Interest, loan.Currency) : string.Empty;

    public string PrincipalText => Entry.Kind == LoanEntryKind.Payment ? CurrencyInfo.FormatAmount(Entry.Principal, loan.Currency) : string.Empty;

    public string OwedAfterText => CurrencyInfo.FormatAmount(owedAfter, loan.Currency);

    public bool IsBankMatched => Entry.BankMatched;

    public bool CanDelete { get; } = canDelete;

    /// <summary>Why a filed return keeps the entry from being deleted, or null when its interest isn't in one.</summary>
    public string? LockedTooltip { get; } = lockedTooltip;

    public bool IsLocked => LockedTooltip != null;

    public string DeleteTip => LockedTooltip ?? "Delete".Translate();
}
