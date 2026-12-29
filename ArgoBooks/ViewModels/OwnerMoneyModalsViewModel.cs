using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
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
/// ViewModel for the owner money modals (Money In, Money Out, Edit, Filter).
/// </summary>
public partial class OwnerMoneyModalsViewModel : ViewModelBase
{
    /// <summary>Raised whenever an entry is added, changed or removed, including by undo.</summary>
    public event EventHandler? EntriesChanged;

    public event EventHandler? FiltersApplied;

    public event EventHandler? FiltersCleared;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private void RaiseEntriesChanged() => EntriesChanged?.Invoke(this, EventArgs.Empty);

    private void Record(string description, Action undo, Action redo)
    {
        var data = Data;
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                undo();
                data?.MarkAsModified();
                RaiseEntriesChanged();
            },
            () =>
            {
                redo();
                data?.MarkAsModified();
                RaiseEntriesChanged();
            }));
        data?.MarkAsModified();
        RaiseEntriesChanged();
    }

    #region Add / Edit Form

    [ObservableProperty]
    private bool _isFormOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    private bool _isEditMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(IsMoneyIn), nameof(DescriptionPlaceholder))]
    private OwnerMoneyDirection _formDirection = OwnerMoneyDirection.In;

    public string FormTitle => IsEditMode
        ? "Edit Owner Money".Translate()
        : FormDirection == OwnerMoneyDirection.In ? "Money In".Translate() : "Money Out".Translate();

    public bool IsMoneyIn
    {
        get => FormDirection == OwnerMoneyDirection.In;
        set => FormDirection = value ? OwnerMoneyDirection.In : OwnerMoneyDirection.Out;
    }

    [RelayCommand]
    private void SetDirection(OwnerMoneyDirection direction) => FormDirection = direction;

    public string DescriptionPlaceholder => IsMoneyIn
        ? "Transfer from personal account".Translate()
        : "Cash taken out for personal use".Translate();

    [ObservableProperty]
    private DateTimeOffset? _formDate = DateTimeOffset.Now;

    [ObservableProperty]
    private string _formAmountText = string.Empty;

    [ObservableProperty]
    private string? _formAmountError;

    [ObservableProperty]
    private string _formDescription = string.Empty;

    [ObservableProperty]
    private string _formNotes = string.Empty;

    /// <summary>The entry being edited, or null while adding one.</summary>
    private OwnerMoneyEntry? _editing;

    public void OpenAddModal(OwnerMoneyDirection direction)
    {
        _editing = null;
        FormDirection = direction;
        FormDate = DateTimeOffset.Now;
        FormAmountText = string.Empty;
        FormAmountError = null;
        FormDescription = string.Empty;
        FormNotes = string.Empty;
        IsEditMode = false;
        _original = Capture();
        IsFormOpen = true;
    }

    public void OpenEditModal(OwnerMoneyEntry entry)
    {
        _editing = entry;
        FormDirection = entry.Direction;
        FormDate = new DateTimeOffset(entry.Date);
        FormAmountText = entry.Amount.ToString(CultureInfo.CurrentCulture);
        FormAmountError = null;
        FormDescription = entry.Description;
        FormNotes = entry.Notes;
        IsEditMode = true;
        _original = Capture();
        IsFormOpen = true;
    }

    private sealed record FormState(OwnerMoneyDirection Direction, DateTimeOffset? Date, string Amount, string Description, string Notes);

    // The form as it opened, so closing it only asks to discard when something was changed.
    private FormState? _original;

    private FormState Capture() => new(FormDirection, FormDate, FormAmountText, FormDescription, FormNotes);

    [RelayCommand]
    private void CloseForm() => IsFormOpen = false;

    [RelayCommand]
    public async Task RequestCloseFormAsync()
    {
        if (Capture() != _original && !(IsEditMode ? await ConfirmDiscardEditsAsync() : await ConfirmDiscardNewAsync()))
            return;
        IsFormOpen = false;
    }

    private static bool TryParseAmount(string text, out decimal amount) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount)
        || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);

    [RelayCommand]
    private void SaveForm()
    {
        var data = Data;
        FormAmountError = null;
        if (data == null || FormDate == null)
            return;

        if (!TryParseAmount(FormAmountText, out var amount) || amount <= 0)
        {
            FormAmountError = "Enter an amount above zero.".Translate();
            return;
        }

        var date = FormDate.Value.Date;
        var description = FormDescription.Trim();
        var notes = FormNotes.Trim();

        if (_editing is { } entry)
        {
            var before = entry.Clone();
            var changes = new Dictionary<string, FieldChange>();
            void Note(string name, string? oldValue, string? newValue)
            {
                if (oldValue != newValue)
                    changes[name] = new FieldChange { OldValue = oldValue, NewValue = newValue };
            }
            Note("Type", before.Direction.ToString(), FormDirection.ToString());
            Note("Date", before.Date.ToString("yyyy-MM-dd"), date.ToString("yyyy-MM-dd"));
            Note("Amount", before.Amount.ToString(CultureInfo.InvariantCulture), amount.ToString(CultureInfo.InvariantCulture));
            Note("Description", before.Description, description);
            Note("Notes", before.Notes, notes);

            if (changes.Count > 0)
            {
                App.EventLogService?.SetPendingChanges(changes);
                entry.Direction = FormDirection;
                entry.Date = date;
                entry.Amount = amount;
                entry.Description = description;
                entry.Notes = notes;
                entry.UpdatedAt = DateTime.UtcNow;
                var after = entry.Clone();
                Record($"Edit owner money '{entry.Id}'", () => entry.CopyFrom(before), () => entry.CopyFrom(after));
            }
        }
        else
        {
            var added = new OwnerMoneyEntry
            {
                Id = new IdGenerator(data).NextOwnerMoneyId(),
                Date = date,
                Direction = FormDirection,
                Amount = amount,
                Currency = data.Settings.Localization.Currency,
                Description = description,
                Notes = notes,
                CreatedAt = DateTime.UtcNow
            };
            data.OwnerMoney.Add(added);
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.OwnerMoneyCreated, FormDirection.ToString().ToLowerInvariant());
            Record($"Add owner money '{added.Id}'",
                () => data.OwnerMoney.RemoveRecord(added),
                () => data.OwnerMoney.RestoreRecord(added));
        }

        IsFormOpen = false;
    }

    #endregion

    #region Delete

    public async Task DeleteEntry(OwnerMoneyEntry entry)
    {
        try
        {
            var data = Data;
            if (data == null) return;

            var message = "Are you sure you want to delete this entry?\n\n{0}".TranslateFormat(
                string.IsNullOrWhiteSpace(entry.Description) ? entry.Id : $"{entry.Id}: {entry.Description}");
            if (!await ConfirmDeleteAsync("Delete Owner Money".Translate(), message))
                return;

            // A bank line matched to the entry is unmatched with it, and matched again if it comes back.
            var lines = data.BankImportSessions.SelectMany(s => s.Lines)
                .Where(l => l.MatchedRecordType == BookRecordType.OwnerMoney && l.MatchedRecordId == entry.Id)
                .Select(l => (Line: l, l.MatchStatus, l.MatchedDate, l.MatchConfidence))
                .ToList();
            void Take()
            {
                data.OwnerMoney.RemoveRecord(entry);
                foreach (var (line, _, _, _) in lines)
                    new BankMatchingService().RejectMatch(line);
            }
            void Restore()
            {
                data.OwnerMoney.RestoreRecord(entry);
                foreach (var (line, status, date, confidence) in lines)
                {
                    line.MatchStatus = status;
                    line.MatchedRecordType = BookRecordType.OwnerMoney;
                    line.MatchedRecordId = entry.Id;
                    line.MatchedDate = date;
                    line.MatchConfidence = confidence;
                }
            }

            Take();
            Record($"Delete owner money '{entry.Id}'", Restore, Take);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "OwnerMoney.DeleteEntry");
        }
    }

    #endregion

    #region Filter

    [ObservableProperty]
    private bool _isFilterOpen;

    [ObservableProperty]
    private string _filterType = "All";

    [ObservableProperty]
    private DateTimeOffset? _filterDateFrom;

    [ObservableProperty]
    private DateTimeOffset? _filterDateTo;

    [ObservableProperty]
    private string _filterAmountMin = string.Empty;

    [ObservableProperty]
    private string _filterAmountMax = string.Empty;

    public ObservableCollection<string> TypeOptions { get; } = ["All", "Money In", "Money Out"];

    private sealed record FilterValues(string Type, DateTimeOffset? DateFrom, DateTimeOffset? DateTo, string AmountMin, string AmountMax)
    {
        public static readonly FilterValues Default = new("All", null, null, string.Empty, string.Empty);
    }

    private FilterSnapshot<FilterValues>? _filters;

    private FilterSnapshot<FilterValues> Filters => _filters ??= new(FilterValues.Default,
        () => new(FilterType, FilterDateFrom, FilterDateTo, FilterAmountMin, FilterAmountMax),
        v =>
        {
            FilterType = v.Type;
            FilterDateFrom = v.DateFrom;
            FilterDateTo = v.DateTo;
            FilterAmountMin = v.AmountMin;
            FilterAmountMax = v.AmountMax;
        });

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
    private void ApplyFilters()
    {
        ActiveFilterCount = Filters.ActiveCount;
        FiltersApplied?.Invoke(this, EventArgs.Empty);
        IsFilterOpen = false;
    }

    [RelayCommand]
    private void ClearFilters()
    {
        Filters.Reset();
        ActiveFilterCount = 0;
        FiltersCleared?.Invoke(this, EventArgs.Empty);
        IsFilterOpen = false;
    }

    #endregion
}
