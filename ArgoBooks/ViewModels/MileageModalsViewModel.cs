using System.Collections.ObjectModel;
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

    /// <summary>Every car, for the car box, which only shows when there is more than one.</summary>
    public ObservableCollection<NamedOption> CarOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDriverPicker))]
    [NotifyPropertyChangedFor(nameof(DrivenByText))]
    private NamedOption? _formCar;

    public bool ShowCarPicker => CarOptions.Count > 1;

    private bool IsPersonalCar => SelectedCar() is { Kind: CarKind.Personal };

    /// <summary>"You", the active employees, then "Someone else", whose ID is null.</summary>
    public ObservableCollection<NamedOption> DriverOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDriverSomeoneElse))]
    private NamedOption? _formDriver;

    public bool IsDriverSomeoneElse => FormDriver is { Id: null };

    [ObservableProperty]
    private string _formDriverName = string.Empty;

    [ObservableProperty]
    private string? _formDriverError;

    /// <summary>Whether the driver box shows: a business car, and a company with employees or a driver typed in before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDriverPicker))]
    private bool _hasDriverChoice;

    public bool ShowDriverPicker => HasDriverChoice && !IsPersonalCar;

    public string DrivenByText => SelectedCar() is { Kind: CarKind.Personal } car && Data is { } data
        ? "Driven by {0}".TranslateFormat(MileageLog.OwnerName(data, car))
        : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditPaidFields))]
    private bool _isPaid;

    /// <summary>False for a paid trip, whose date, distance and car are what it was paid back for.</summary>
    public bool CanEditPaidFields => !IsPaid;

    public string PaidText => "This trip has been paid back.".Translate();

    /// <summary>The trip being edited, or null while adding one.</summary>
    private Trip? _editing;

    private Car? SelectedCar() => Data?.Cars.FirstOrDefault(c => c.Id == FormCar?.Id);

    public void OpenAddModal()
    {
        var data = Data;
        // Every trip is in a car, so the first trip starts by adding the car and then comes back here.
        if (data != null && data.Cars.Count == 0 && App.CarModalsViewModel is { } carModals)
        {
            carModals.OpenAddCar(DateTime.Today.Year, OpenAddModal);
            return;
        }

        _editing = null;
        _unit = data != null ? MileageLog.UnitFor(data) : DistanceUnit.Kilometres;
        FormDate = DateTimeOffset.Now;
        FormWhereTo = string.Empty;
        FormPurpose = string.Empty;
        FormDistanceText = string.Empty;
        PrepareCarAndDriver(null);
        FormCar = data == null ? null : CarOptions.FirstOrDefault(o => o.Id == DefaultCar(data)?.Id);
        FormDriver = DriverOptions[0];
        FormDriverName = string.Empty;
        IsPaid = false;
        ClearErrors();
        IsEditMode = false;
        OnPropertyChanged(nameof(FormUnitText));
        _original = Capture();
        IsFormOpen = true;
    }

    /// <summary>The car of the last trip saved, so typing in one person's trips one after another keeps their car, else the main car.</summary>
    private static Car? DefaultCar(CompanyData data) =>
        (data.Trips.MaxBy(t => t.CreatedAt) is { } last ? MileageLog.CarOf(data, last) : null)
        ?? MileageLog.MainCar(data)
        ?? data.Cars.FirstOrDefault();

    /// <summary>Lists the cars and the people who can have driven, keeping a driver who has since left so the trip still names them.</summary>
    private void PrepareCarAndDriver(Trip? trip)
    {
        var data = Data;
        CarOptions.Clear();
        DriverOptions.Clear();
        DriverOptions.Add(new NamedOption { Id = string.Empty, Name = "You".Translate() });

        var typedDriverExists = false;
        if (data != null)
        {
            foreach (var car in data.Cars)
                CarOptions.Add(new NamedOption { Id = car.Id, Name = car.Name });

            var active = data.Employees
                .Where(e => !e.IsArchived || e.Id == trip?.DriverEmployeeId)
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            foreach (var employee in active)
                DriverOptions.Add(new NamedOption { Id = employee.Id, Name = employee.Name });

            if (trip is { DriverEmployeeId: { Length: > 0 } driverId } && active.All(e => e.Id != driverId))
                DriverOptions.Add(new NamedOption { Id = driverId, Name = trip.DriverName });

            typedDriverExists = data.Trips.Any(t => string.IsNullOrEmpty(t.DriverEmployeeId) && !string.IsNullOrWhiteSpace(t.DriverName));
            HasDriverChoice = typedDriverExists || data.Employees.Any(e => !e.IsArchived);
        }
        DriverOptions.Add(new NamedOption { Id = null, Name = "Someone else".Translate() });
        OnPropertyChanged(nameof(ShowCarPicker));
    }

    public void OpenEditModal(Trip trip)
    {
        var data = Data;
        _editing = trip;
        _unit = data != null ? MileageLog.UnitFor(data) : DistanceUnit.Kilometres;
        FormDate = new DateTimeOffset(trip.Date);
        FormWhereTo = trip.WhereTo;
        FormPurpose = trip.Purpose;
        FormDistanceText = trip.Distance.ToString("0.#", CultureInfo.CurrentCulture);
        PrepareCarAndDriver(trip);
        FormCar = CarOptions.FirstOrDefault(o => o.Id == trip.CarId);
        if (!string.IsNullOrEmpty(trip.DriverEmployeeId))
        {
            FormDriver = DriverOptions.FirstOrDefault(o => o.Id == trip.DriverEmployeeId);
            FormDriverName = string.Empty;
        }
        else if (!string.IsNullOrWhiteSpace(trip.DriverName))
        {
            FormDriver = DriverOptions.First(o => o.Id == null);
            FormDriverName = trip.DriverName;
        }
        else
        {
            FormDriver = DriverOptions[0];
            FormDriverName = string.Empty;
        }
        // A trip that already has a driver keeps the box even in a company that no longer has employees.
        HasDriverChoice |= !string.IsNullOrEmpty(trip.DriverEmployeeId) || !string.IsNullOrWhiteSpace(trip.DriverName);
        IsPaid = data != null && MileagePayback.IsPaid(data, trip);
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
        FormDriverError = null;
    }

    private sealed record FormState(DateTimeOffset? Date, string WhereTo, string Purpose, string Distance, string? CarId, string? DriverId, string DriverName);

    // The form as it opened, so closing it only asks to discard when something was changed.
    private FormState? _original;

    private FormState Capture() => new(FormDate, FormWhereTo, FormPurpose, FormDistanceText, FormCar?.Id, FormDriver?.Id, FormDriverName);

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

        // A paid trip keeps the date, distance and car it was paid back for.
        var paidTrip = IsPaid ? _editing : null;
        var car = paidTrip != null ? MileageLog.CarOf(data, paidTrip) : SelectedCar();
        if (car == null)
            return;

        // A personal car is always driven by its owner, so the box is not asked.
        string? driverId = null;
        var driverName = string.Empty;
        if (car.Kind == CarKind.Personal)
        {
            driverId = string.IsNullOrEmpty(car.OwnerEmployeeId) ? null : car.OwnerEmployeeId;
            driverName = MileageLog.OwnerName(data, car);
        }
        else if (HasDriverChoice && FormDriver is { } driver)
        {
            if (driver.Id == null)
            {
                driverName = FormDriverName.Trim();
                if (driverName.Length == 0)
                    FormDriverError = "Enter who drove.".Translate();
            }
            else if (driver.Id.Length > 0)
            {
                driverId = driver.Id;
                driverName = data.Employees.FirstOrDefault(e => e.Id == driver.Id)?.Name ?? driver.Name;
            }
        }
        else if (_editing != null)
        {
            driverId = _editing.DriverEmployeeId;
            driverName = _editing.DriverName;
        }
        if (FormDriverError != null)
            return;

        var date = FormDate.Value.Date;

        if (_editing is { } trip)
        {
            if (paidTrip != null)
            {
                date = trip.Date;
                distance = trip.Distance;
            }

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
            Note("Car", MileageLog.CarOf(data, before)?.Name, car.Name);
            Note("Driver", MileageLog.DriverName(data, before), driverName.Length == 0 ? "You" : driverName);

            if (changes.Count > 0 || before.CarId != car.Id || before.DriverEmployeeId != driverId || before.DriverName != driverName)
            {
                App.EventLogService?.SetPendingChanges(changes);
                trip.Date = date;
                trip.WhereTo = whereTo;
                trip.Purpose = purpose;
                trip.Distance = distance;
                trip.CarId = car.Id;
                trip.DriverEmployeeId = driverId;
                trip.DriverName = driverName;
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
                CarId = car.Id,
                DriverEmployeeId = driverId,
                DriverName = driverName,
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

            if (MileagePayback.IsPaid(data, trip))
            {
                await App.ShowWarningDialogAsync("Cannot Delete".Translate(), "This trip has been paid back.".Translate());
                return;
            }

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
