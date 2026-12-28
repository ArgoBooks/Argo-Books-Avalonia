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
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Cars window and the car form (Add car, Edit car).
/// </summary>
public partial class CarModalsViewModel : ViewModelBase
{
    /// <summary>Raised whenever a car or its readings are added, changed or removed, including by undo.</summary>
    public event EventHandler? CarsChanged;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>The year whose odometer readings the window and the form show.</summary>
    private int _year = DateTime.Today.Year;

    private void RaiseCarsChanged()
    {
        if (IsCarsOpen)
            LoadCars();
        CarsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Record(string description, Action undo, Action redo)
    {
        var data = Data;
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                undo();
                data?.MarkAsModified();
                RaiseCarsChanged();
            },
            () =>
            {
                redo();
                data?.MarkAsModified();
                RaiseCarsChanged();
            }));
        data?.MarkAsModified();
        RaiseCarsChanged();
    }

    #region Cars Window

    [ObservableProperty]
    private bool _isCarsOpen;

    [ObservableProperty]
    private string _carsTitle = string.Empty;

    public ObservableCollection<CarDisplayItem> Cars { get; } = [];

    [ObservableProperty]
    private bool _hasCars;

    public void OpenCars(int year)
    {
        _year = year;
        CarsTitle = "Cars, {0}".TranslateFormat(year);
        LoadCars();
        IsCarsOpen = true;
    }

    private void LoadCars()
    {
        Cars.Clear();
        if (Data is { } data)
        {
            var unit = MileageLog.UnitFor(data);
            foreach (var car in data.Cars)
                Cars.Add(new CarDisplayItem(data, car, _year, unit));
        }
        HasCars = Cars.Count > 0;
    }

    [RelayCommand]
    private void CloseCars() => IsCarsOpen = false;

    [RelayCommand]
    private void AddCar() => OpenAddCar(_year);

    [RelayCommand]
    private void EditRow(CarDisplayItem? item)
    {
        if (item != null)
            OpenEditCar(item.Car, _year);
    }

    [RelayCommand]
    private async Task DeleteRow(CarDisplayItem? item)
    {
        if (item != null)
            await DeleteCar(item.Car);
    }

    #endregion

    #region Add / Edit Form

    [ObservableProperty]
    private bool _isFormOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    private bool _isEditMode;

    public string FormTitle => IsEditMode ? "Edit car".Translate() : "Add car".Translate();

    [ObservableProperty]
    private string _formName = string.Empty;

    [ObservableProperty]
    private string? _formNameError;

    [ObservableProperty]
    private bool _formIsBusiness = true;

    [ObservableProperty]
    private decimal? _formOdometerStart;

    [ObservableProperty]
    private decimal? _formOdometerEnd;

    [ObservableProperty]
    private string _odometerStartLabel = string.Empty;

    [ObservableProperty]
    private string _odometerEndLabel = string.Empty;

    /// <summary>The unit's name as it reads after a number other than one, for the odometer boxes.</summary>
    [ObservableProperty]
    private string _unitText = string.Empty;

    /// <summary>The choice for someone else's car, which names the company's unit.</summary>
    [ObservableProperty]
    private string _personalKindText = string.Empty;

    /// <summary>The active employees, then "Someone not on payroll", whose ID is null.</summary>
    public ObservableCollection<NamedOption> OwnerOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwnerNotOnPayroll))]
    private NamedOption? _formOwnerEmployee;

    public bool IsOwnerNotOnPayroll => FormOwnerEmployee is { Id: null };

    [ObservableProperty]
    private string _formOwnerName = string.Empty;

    [ObservableProperty]
    private string? _formOwnerError;

    /// <summary>Whether the company's published mileage rate depends on what the car runs on, as New Zealand's, Ireland's and France's do.</summary>
    [ObservableProperty]
    private bool _showFuel;

    /// <summary>Petrol, diesel, hybrid and electric, each with the fuel's name as its ID.</summary>
    public ObservableCollection<NamedOption> FuelOptions { get; } = [];

    [ObservableProperty]
    private NamedOption? _formFuel;

    /// <summary>Whether the company's published mileage rate depends on the car's engine size or fiscal horsepower, as Ireland's and France's do.</summary>
    [ObservableProperty]
    private bool _showSize;

    [ObservableProperty]
    private string _sizeLabel = string.Empty;

    [ObservableProperty]
    private string _sizeHint = string.Empty;

    /// <summary>The country's sizes, smallest first, each with the size's name as its ID.</summary>
    public ObservableCollection<NamedOption> SizeOptions { get; } = [];

    [ObservableProperty]
    private NamedOption? _formSize;

    /// <summary>False once the car has trips, since its trips were counted or priced as the kind it was.</summary>
    [ObservableProperty]
    private bool _canChangeKind = true;

    /// <summary>False once the car has trips, since those trips are owed to the person it belonged to.</summary>
    [ObservableProperty]
    private bool _canChangeOwner = true;

    /// <summary>The car being edited, or null while adding one.</summary>
    private Car? _editing;

    private Action? _afterSave;

    public void OpenAddCar(int year, Action? afterSave = null)
    {
        _editing = null;
        _afterSave = afterSave;
        PrepareForm(year, null);
        FormName = string.Empty;
        FormIsBusiness = true;
        FormOdometerStart = null;
        FormOdometerEnd = null;
        FormOwnerEmployee = DefaultOwner();
        FormOwnerName = string.Empty;
        FormFuel = FuelOption(null);
        FormSize = SizeOption(null);
        CanChangeKind = true;
        CanChangeOwner = true;
        IsEditMode = false;
        _original = Capture();
        IsFormOpen = true;
    }

    public void OpenEditCar(Car car, int year)
    {
        var data = Data;
        _editing = car;
        _afterSave = null;
        PrepareForm(year, car);
        FormName = car.Name;
        FormIsBusiness = car.Kind == CarKind.Business;

        var readings = data == null ? null : MileageLog.ReadingsFor(data, car.Id, year);
        FormOdometerStart = readings?.OdometerStart;
        FormOdometerEnd = readings?.OdometerEnd;

        if (car.Kind == CarKind.Personal)
        {
            var ownerId = string.IsNullOrEmpty(car.OwnerEmployeeId) ? null : car.OwnerEmployeeId;
            FormOwnerEmployee = OwnerOptions.FirstOrDefault(o => o.Id == ownerId);
            FormOwnerName = ownerId == null ? car.OwnerName : string.Empty;
        }
        else
        {
            FormOwnerEmployee = DefaultOwner();
            FormOwnerName = string.Empty;
        }

        FormFuel = FuelOption(car.Fuel);
        FormSize = SizeOption(car.Size);

        var hasTrips = data?.Trips.Any(t => t.CarId == car.Id) == true;
        CanChangeKind = !hasTrips;
        CanChangeOwner = !hasTrips;
        IsEditMode = true;
        _original = Capture();
        IsFormOpen = true;
    }

    private void PrepareForm(int year, Car? car)
    {
        var data = Data;
        _year = year;
        var unit = data == null ? DistanceUnit.Kilometres : MileageLog.UnitFor(data);
        UnitText = MileageLog.UnitText(unit, 0m);
        OdometerStartLabel = "Odometer at the start of {0}".TranslateFormat(year);
        OdometerEndLabel = "Odometer at the end of {0}".TranslateFormat(year);
        PersonalKindText = unit == DistanceUnit.Kilometres
            ? "Someone else's, paid back per km".Translate()
            : "Someone else's, paid back per mile".Translate();

        OwnerOptions.Clear();
        if (data != null)
        {
            foreach (var employee in data.Employees
                         .Where(e => !e.IsArchived || e.Id == car?.OwnerEmployeeId)
                         .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
                OwnerOptions.Add(new NamedOption { Id = employee.Id, Name = employee.Name });

            // An owner no longer in the employee list still shows, so the form names who the car's trips are owed to.
            if (car is { OwnerEmployeeId: { Length: > 0 } ownerId } && OwnerOptions.All(o => o.Id != ownerId))
                OwnerOptions.Add(new NamedOption { Id = ownerId, Name = car.OwnerName });
        }
        OwnerOptions.Add(new NamedOption { Id = null, Name = "Someone not on payroll".Translate() });

        var country = data?.Settings.Company.Country;
        var banded = data == null ? null : MileageRates.BandedRates(country);
        ShowFuel = data != null && (MileageRates.CountryRates(country)?.DependsOnFuel == true || banded?.DependsOnFuel == true);
        FuelOptions.Clear();
        FuelOptions.Add(new NamedOption { Id = nameof(CarFuel.Petrol), Name = "Petrol".Translate() });
        FuelOptions.Add(new NamedOption { Id = nameof(CarFuel.Diesel), Name = "Diesel".Translate() });
        FuelOptions.Add(new NamedOption { Id = nameof(CarFuel.Hybrid), Name = "Petrol hybrid".Translate() });
        FuelOptions.Add(new NamedOption { Id = nameof(CarFuel.Electric), Name = "Electric".Translate() });

        _defaultSize = banded?.SizeOf(null);
        SizeOptions.Clear();
        foreach (var size in banded?.Sizes ?? [])
            SizeOptions.Add(new NamedOption { Id = size.ToString(), Name = SizeName(size) });
        ShowSize = SizeOptions.Count > 0;
        var byEngine = banded?.SizeBy == BandedMileageRates.EngineSize;
        SizeLabel = byEngine ? "Engine size".Translate() : "Fiscal horsepower (CV)".Translate();
        SizeHint = !ShowSize ? string.Empty : banded?.Country switch
        {
            "IE" => "Electric cars are paid the 1,201 to 1,500cc rate. A hybrid goes by its engine size.".Translate(),
            "FR" => "Shown in box P.6 of the registration certificate. Electric cars are paid 20% more.".Translate(),
            "PL" => "Poland sets no rate for electric or hydrogen cars, so their trips use the rate you type when paying back. Pick Electric for either. A hybrid goes by its petrol engine's size.".Translate(),
            _ => string.Empty
        };

        ClearErrors();
    }

    private NamedOption FuelOption(CarFuel? fuel) => FuelOptions.First(o => o.Id == (fuel ?? CarFuel.Petrol).ToString());

    /// <summary>The size a car with none set is paid as, which the form shows picked so the rate it gets is plain.</summary>
    private CarSize? _defaultSize;

    private NamedOption? SizeOption(CarSize? size) =>
        SizeOptions.FirstOrDefault(o => o.Id == size?.ToString()) ?? SizeOptions.FirstOrDefault(o => o.Id == _defaultSize?.ToString());

    private static string SizeName(CarSize size) => size switch
    {
        CarSize.EngineUpTo1200 => "Up to 1,200cc".Translate(),
        CarSize.Engine1201To1500 => "1,201 to 1,500cc".Translate(),
        CarSize.Engine1501AndOver => "1,501cc and over".Translate(),
        CarSize.Cv3OrLess => "3 CV or less".Translate(),
        CarSize.Cv4 => "{0} CV".TranslateFormat(4),
        CarSize.Cv5 => "{0} CV".TranslateFormat(5),
        CarSize.Cv6 => "{0} CV".TranslateFormat(6),
        CarSize.Cv7OrMore => "7 CV or more".Translate(),
        CarSize.EngineUpTo900 => "Up to 900 cm³".Translate(),
        _ => "Over 900 cm³".Translate()
    };

    // With no one on payroll the only choice is picked already, so the list needn't be opened.
    private NamedOption? DefaultOwner() => OwnerOptions.Count == 1 ? OwnerOptions[0] : null;

    private void ClearErrors()
    {
        FormNameError = null;
        FormOwnerError = null;
    }

    private sealed record FormState(string Name, bool IsBusiness, decimal? Start, decimal? End, NamedOption? Owner, string OwnerName, NamedOption? Fuel, NamedOption? Size);

    // The form as it opened, so closing it only asks to discard when something was changed.
    private FormState? _original;

    private FormState Capture() => new(FormName, FormIsBusiness, FormOdometerStart, FormOdometerEnd, FormOwnerEmployee, FormOwnerName, FormFuel, FormSize);

    [RelayCommand]
    public async Task RequestCloseFormAsync()
    {
        if (Capture() != _original && !(IsEditMode ? await ConfirmDiscardEditsAsync() : await ConfirmDiscardNewAsync()))
            return;
        IsFormOpen = false;
    }

    [RelayCommand]
    private void SaveForm()
    {
        var data = Data;
        ClearErrors();
        if (data == null)
            return;

        var name = FormName.Trim();
        if (name.Length == 0)
            FormNameError = "Enter a name for the car.".Translate();

        var kind = _editing != null && !CanChangeKind
            ? _editing.Kind
            : FormIsBusiness ? CarKind.Business : CarKind.Personal;

        string? ownerId = null;
        var ownerName = string.Empty;
        if (kind == CarKind.Personal)
        {
            if (_editing != null && !CanChangeOwner)
            {
                ownerId = _editing.OwnerEmployeeId;
                ownerName = MileageLog.OwnerName(data, _editing);
            }
            else if (FormOwnerEmployee is not { } owner)
            {
                FormOwnerError = "Choose who to pay back for this car.".Translate();
            }
            else if (owner.Id == null)
            {
                ownerName = FormOwnerName.Trim();
                if (ownerName.Length == 0)
                    FormOwnerError = "Enter the name of the person to pay back.".Translate();
            }
            else
            {
                ownerId = owner.Id;
                ownerName = data.Employees.FirstOrDefault(e => e.Id == owner.Id)?.Name ?? owner.Name;
            }
        }

        if (FormNameError != null || FormOwnerError != null)
            return;

        // The fuel is only asked for where the rate depends on it, so elsewhere the car keeps what it had.
        var fuel = ShowFuel && kind == CarKind.Personal && Enum.TryParse<CarFuel>(FormFuel?.Id, out var picked) ? picked : _editing?.Fuel;
        var size = ShowSize && kind == CarKind.Personal && Enum.TryParse<CarSize>(FormSize?.Id, out var pickedSize) ? pickedSize : _editing?.Size;

        var start = FormOdometerStart is { } s ? MileageLog.RoundDistance(s) : (decimal?)null;
        var end = FormOdometerEnd is { } e ? MileageLog.RoundDistance(e) : (decimal?)null;

        if (_editing is { } car)
        {
            var before = car.Clone();
            var changes = new Dictionary<string, FieldChange>();
            void Note(string field, string? oldValue, string? newValue)
            {
                if (oldValue != newValue)
                    changes[field] = new FieldChange { OldValue = oldValue, NewValue = newValue };
            }
            Note("Name", before.Name, name);
            Note("Kind", before.Kind.ToString(), kind.ToString());
            Note("Paid to", before.OwnerName, ownerName);
            Note("Fuel", before.Fuel?.ToString(), fuel?.ToString());
            Note("Size", before.Size?.ToString(), size?.ToString());

            if (kind == CarKind.Business)
            {
                var row = MileageLog.ReadingsFor(data, car.Id, _year);
                Note($"Odometer at the start of {_year}", ReadingText(row?.OdometerStart), ReadingText(start));
                Note($"Odometer at the end of {_year}", ReadingText(row?.OdometerEnd), ReadingText(end));
            }

            if (changes.Count > 0 || before.OwnerEmployeeId != ownerId)
            {
                App.EventLogService?.SetPendingChanges(changes);
                car.Name = name;
                car.Kind = kind;
                car.OwnerEmployeeId = ownerId;
                car.OwnerName = ownerName;
                car.Fuel = fuel;
                car.Size = size;
                car.UpdatedAt = DateTime.UtcNow;
                var after = car.Clone();
                var readings = kind == CarKind.Business ? ChangeReadings(data, car.Id, _year, start, end) : null;
                Record($"Edit mileage car '{name}'",
                    () =>
                    {
                        CopyCar(before, car);
                        readings?.Undo();
                    },
                    () =>
                    {
                        CopyCar(after, car);
                        readings?.Redo();
                    });
            }

            IsFormOpen = false;
            return;
        }

        var added = new Car
        {
            Id = new IdGenerator(data).NextCarId(),
            Name = name,
            Kind = kind,
            OwnerEmployeeId = ownerId,
            OwnerName = ownerName,
            Fuel = fuel,
            Size = size,
            CreatedAt = DateTime.UtcNow
        };
        data.Cars.Add(added);
        var addedReadings = kind == CarKind.Business ? ChangeReadings(data, added.Id, _year, start, end) : null;
        Record($"Add mileage car '{name}'",
            () =>
            {
                addedReadings?.Undo();
                data.Cars.RemoveRecord(added);
            },
            () =>
            {
                data.Cars.RestoreRecord(added);
                addedReadings?.Redo();
            });

        IsFormOpen = false;
        _afterSave?.Invoke();
    }

    private static string? ReadingText(decimal? reading) => reading?.ToString(CultureInfo.InvariantCulture);

    private static void CopyCar(Car from, Car to)
    {
        to.Name = from.Name;
        to.Kind = from.Kind;
        to.OwnerEmployeeId = from.OwnerEmployeeId;
        to.OwnerName = from.OwnerName;
        to.Fuel = from.Fuel;
        to.Size = from.Size;
        to.UpdatedAt = from.UpdatedAt;
    }

    private sealed record ReadingsChange(Action Undo, Action Redo);

    /// <summary>
    /// Writes the car's readings for the year into its first readings row, making the row when a reading is first entered and taking it out when both are cleared.
    /// </summary>
    private static ReadingsChange? ChangeReadings(CompanyData data, string carId, int year, decimal? start, decimal? end)
    {
        var existing = MileageLog.ReadingsFor(data, carId, year);
        if (existing?.OdometerStart == start && existing?.OdometerEnd == end)
            return null;

        var row = existing ?? new MileageYear { Year = year, CarId = carId };
        var before = existing?.Clone();
        var after = start == null && end == null
            ? null
            : new MileageYear { Year = year, CarId = carId, OdometerStart = start, OdometerEnd = end };
        var index = existing == null ? data.MileageYears.Count : data.MileageYears.IndexOf(existing);

        // The row goes back where it was, since a second row for the same car and year would otherwise be read first.
        void Apply(MileageYear? state)
        {
            if (state == null)
            {
                data.MileageYears.Remove(row);
                return;
            }

            if (!data.MileageYears.Contains(row))
                data.MileageYears.Insert(Math.Min(index, data.MileageYears.Count), row);
            row.OdometerStart = state.OdometerStart;
            row.OdometerEnd = state.OdometerEnd;
        }

        Apply(after);
        return new ReadingsChange(() => Apply(before), () => Apply(after));
    }

    #endregion

    #region Delete

    /// <summary>Deletes a car with no trips, together with its readings for every year, as one undo step.</summary>
    public async Task DeleteCar(Car car)
    {
        try
        {
            var data = Data;
            if (data == null) return;

            if (data.Trips.Any(t => t.CarId == car.Id))
            {
                await App.ShowWarningDialogAsync("Cannot Delete".Translate(), "Delete this car's trips or move them to another car first.".Translate());
                return;
            }

            if (!await ConfirmDeleteAsync("Delete car?".Translate(), "Delete {0}?".TranslateFormat(car.Name)))
                return;

            var readings = data.MileageYears.Where(y => y.CarId == car.Id).ToList();

            void Remove()
            {
                data.Cars.RemoveRecord(car);
                foreach (var row in readings)
                    data.MileageYears.Remove(row);
            }

            void Restore()
            {
                data.Cars.RestoreRecord(car);
                foreach (var row in readings.Where(r => !data.MileageYears.Contains(r)))
                    data.MileageYears.Add(row);
            }

            Remove();
            Record($"Delete mileage car '{car.Name}'", Restore, Remove);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Mileage.DeleteCar");
        }
    }

    #endregion
}

/// <summary>
/// Display model for a car in the Cars window.
/// </summary>
public class CarDisplayItem
{
    public CarDisplayItem(CompanyData data, Car car, int year, DistanceUnit unit)
    {
        Car = car;
        CanDelete = !data.Trips.Any(t => t.CarId == car.Id);
        DeleteTip = CanDelete ? "Delete".Translate() : "Delete this car's trips or move them to another car first.".Translate();

        if (car.Kind == CarKind.Personal)
        {
            var owner = MileageLog.OwnerName(data, car);
            KindText = unit == DistanceUnit.Kilometres
                ? "{0}'s car, paid back per km".TranslateFormat(owner)
                : "{0}'s car, paid back per mile".TranslateFormat(owner);
            return;
        }

        KindText = "Business car".Translate();
        var readings = MileageLog.ReadingsFor(data, car.Id, year);
        ReadingsText = (readings?.OdometerStart, readings?.OdometerEnd) switch
        {
            ({ } start, { } end) => "{0} to {1}".TranslateFormat(MileageLog.FormatNumber(start), MileageLog.FormatDistance(end, unit)),
            ({ } start, null) => "{0} at the start of the year".TranslateFormat(MileageLog.FormatDistance(start, unit)),
            (null, { } end) => "{0} at the end of the year".TranslateFormat(MileageLog.FormatDistance(end, unit)),
            _ => "No odometer readings for {0}".TranslateFormat(year)
        };

        var summary = MileageLog.ForCar(data, car, year);
        Warning = summary.ReadingsBackwards
            ? "The reading at the end of the year needs to be higher than the one at the start.".Translate()
            : summary.TripsExceedReadings
                ? "Your trips in this car add up to more than its readings show.".Translate()
                : string.Empty;
    }

    public Car Car { get; }

    public string Name => Car.Name;

    public string KindText { get; }

    public string ReadingsText { get; } = string.Empty;

    public string Warning { get; } = string.Empty;

    public bool HasWarning => Warning.Length > 0;

    public bool CanDelete { get; }

    public string DeleteTip { get; }
}
