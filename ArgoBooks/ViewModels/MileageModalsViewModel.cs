using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the mileage modals (Add Trip, Edit Trip).
/// </summary>
public partial class MileageModalsViewModel : ViewModelBase
{
    /// <summary>Raised whenever a trip is added, changed or removed, including by undo.</summary>
    public event EventHandler? TripsChanged;

    /// <summary>Raised when the form adds or changes a trip, with the trip's year.</summary>
    public event EventHandler<int>? TripSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private void RaiseTripsChanged() => TripsChanged?.Invoke(this, EventArgs.Empty);

    private void Record(string description, Action undo, Action redo)
    {
        var data = Data;
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                undo();
                data?.MarkAsModified();
                RaiseTripsChanged();
            },
            () =>
            {
                redo();
                data?.MarkAsModified();
                RaiseTripsChanged();
            }));
        data?.MarkAsModified();
        RaiseTripsChanged();
    }

    #region Add / Edit Form

    [ObservableProperty]
    private bool _isFormOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    private bool _isEditMode;

    public string FormTitle => IsEditMode ? "Edit Trip".Translate() : "Add Trip".Translate();

    [ObservableProperty]
    private DateTimeOffset? _formDate = DateTimeOffset.Now;

    [ObservableProperty]
    private string _formWhereTo = string.Empty;

    [ObservableProperty]
    private string? _formWhereToError;

    [ObservableProperty]
    private string _formPurpose = string.Empty;

    [ObservableProperty]
    private string? _formPurposeError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormUnitText))]
    private string _formDistanceText = string.Empty;

    [ObservableProperty]
    private string? _formDistanceError;

    private DistanceUnit _unit;

    /// <summary>The unit beside the distance box, which reads "mile" when exactly one mile is typed.</summary>
    public string FormUnitText => MileageLog.UnitText(_unit, TryParseDistance(FormDistanceText, out var distance) ? MileageLog.RoundDistance(distance) : 0m);

    /// <summary>The trip being edited, or null while adding one.</summary>
    private Trip? _editing;

    public void OpenAddModal()
    {
        _editing = null;
        _unit = Data is { } data ? MileageLog.UnitFor(data) : DistanceUnit.Kilometres;
        FormDate = DateTimeOffset.Now;
        FormWhereTo = string.Empty;
        FormPurpose = string.Empty;
        FormDistanceText = string.Empty;
        ClearErrors();
        IsEditMode = false;
        OnPropertyChanged(nameof(FormUnitText));
        _original = Capture();
        IsFormOpen = true;
    }

    public void OpenEditModal(Trip trip)
    {
        _editing = trip;
        _unit = Data is { } data ? MileageLog.UnitFor(data) : DistanceUnit.Kilometres;
        FormDate = new DateTimeOffset(trip.Date);
        FormWhereTo = trip.WhereTo;
        FormPurpose = trip.Purpose;
        FormDistanceText = trip.Distance.ToString("0.#", CultureInfo.CurrentCulture);
        ClearErrors();
        IsEditMode = true;
        OnPropertyChanged(nameof(FormUnitText));
        _original = Capture();
        IsFormOpen = true;
    }

    private void ClearErrors()
    {
        FormWhereToError = null;
        FormPurposeError = null;
        FormDistanceError = null;
    }

    private sealed record FormState(DateTimeOffset? Date, string WhereTo, string Purpose, string Distance);

    // The form as it opened, so closing it only asks to discard when something was changed.
    private FormState? _original;

    private FormState Capture() => new(FormDate, FormWhereTo, FormPurpose, FormDistanceText);

    [RelayCommand]
    private void CloseForm() => IsFormOpen = false;

    [RelayCommand]
    public async Task RequestCloseFormAsync()
    {
        if (Capture() != _original && !(IsEditMode ? await ConfirmDiscardEditsAsync() : await ConfirmDiscardNewAsync()))
            return;
        IsFormOpen = false;
    }

    private static bool TryParseDistance(string text, out decimal distance) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out distance)
        || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out distance);

    [RelayCommand]
    private void SaveForm()
    {
        var data = Data;
        ClearErrors();
        if (data == null || FormDate == null)
            return;

        var whereTo = FormWhereTo.Trim();
        var purpose = FormPurpose.Trim();
        var distance = TryParseDistance(FormDistanceText, out var typed) ? MileageLog.RoundDistance(typed) : 0m;

        if (whereTo.Length == 0)
            FormWhereToError = "Enter where you went.".Translate();
        if (purpose.Length == 0)
            FormPurposeError = "Enter what the trip was for.".Translate();
        if (distance <= 0)
            FormDistanceError = "Enter a distance above zero.".Translate();
        if (FormWhereToError != null || FormPurposeError != null || FormDistanceError != null)
            return;

        var date = FormDate.Value.Date;

        if (_editing is { } trip)
        {
            var before = trip.Clone();
            var changes = new Dictionary<string, FieldChange>();
            void Note(string name, string? oldValue, string? newValue)
            {
                if (oldValue != newValue)
                    changes[name] = new FieldChange { OldValue = oldValue, NewValue = newValue };
            }
            Note("Date", before.Date.ToString("yyyy-MM-dd"), date.ToString("yyyy-MM-dd"));
            Note("Where to", before.WhereTo, whereTo);
            Note("Purpose", before.Purpose, purpose);
            Note("Distance", before.Distance.ToString(CultureInfo.InvariantCulture), distance.ToString(CultureInfo.InvariantCulture));

            if (changes.Count > 0)
            {
                App.EventLogService?.SetPendingChanges(changes);
                trip.Date = date;
                trip.WhereTo = whereTo;
                trip.Purpose = purpose;
                trip.Distance = distance;
                trip.UpdatedAt = DateTime.UtcNow;
                var after = trip.Clone();
                Record($"Edit mileage trip '{trip.Id}'", () => trip.CopyFrom(before), () => trip.CopyFrom(after));
                TripSaved?.Invoke(this, date.Year);
            }
        }
        else
        {
            var added = new Trip
            {
                Id = new IdGenerator(data).NextTripId(),
                Date = date,
                WhereTo = whereTo,
                Purpose = purpose,
                Distance = distance,
                CreatedAt = DateTime.UtcNow
            };
            data.Trips.Add(added);
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.TripAdded, "desktop");
            Record($"Add mileage trip '{added.Id}'",
                () => data.Trips.RemoveRecord(added),
                () => data.Trips.RestoreRecord(added));
            TripSaved?.Invoke(this, date.Year);
        }

        IsFormOpen = false;
    }

    #endregion

    #region Delete

    public async Task DeleteTrip(Trip trip)
    {
        try
        {
            var data = Data;
            if (data == null) return;

            var message = "Delete the trip to {0} on {1}?".TranslateFormat(trip.WhereTo, DateFormatService.Format(trip.Date));
            if (!await ConfirmDeleteAsync("Delete trip?".Translate(), message))
                return;

            data.Trips.RemoveRecord(trip);
            Record($"Delete mileage trip '{trip.Id}'",
                () => data.Trips.RestoreRecord(trip),
                () => data.Trips.RemoveRecord(trip));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Mileage.DeleteTrip");
        }
    }

    #endregion
}
