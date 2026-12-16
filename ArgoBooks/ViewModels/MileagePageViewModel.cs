using System.Collections.ObjectModel;
using System.ComponentModel;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.Utilities;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Mileage page, which lists a year's trips with the business use worked out from the odometer readings.
/// </summary>
public partial class MileagePageViewModel : SortablePageViewModelBase
{
    private readonly MileageModalsViewModel? _modals;
    private readonly CarModalsViewModel? _carModals;
    private readonly MileagePayBackViewModel? _payBack;

    /// <summary>
    /// Column widths manager for the table (shared across page navigations).
    /// </summary>
    public MileageTableColumnWidths ColumnWidths => App.MileageColumnWidths;

    #region Column Visibility

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("Mileage", new Dictionary<string, bool>
    {
        ["Date"] = true,
        ["Car"] = true,
        ["Driver"] = true,
        ["WhereTo"] = true,
        ["Purpose"] = true,
        ["Distance"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showDateColumn = ColumnDefaults.Load("Date");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CarColumnVisible))]
    private bool _showCarColumn = ColumnDefaults.Load("Car");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DriverColumnVisible))]
    private bool _showDriverColumn = ColumnDefaults.Load("Driver");

    [ObservableProperty]
    private bool _showWhereToColumn = ColumnDefaults.Load("WhereTo");

    [ObservableProperty]
    private bool _showPurposeColumn = ColumnDefaults.Load("Purpose");

    [ObservableProperty]
    private bool _showDistanceColumn = ColumnDefaults.Load("Distance");

    /// <summary>Whether the company has two or more cars, so a trip's car is worth a column.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CarColumnVisible))]
    private bool _hasSeveralCars;

    /// <summary>Whether some trip in the year was driven by someone other than the user.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DriverColumnVisible))]
    private bool _hasOtherDrivers;

    public bool CarColumnVisible => ShowCarColumn && HasSeveralCars;

    public bool DriverColumnVisible => ShowDriverColumn && HasOtherDrivers;

    // The base class tells the column widths what the menu chose, so the columns with nothing to show are hidden again afterwards.
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(CarColumnVisible) or nameof(DriverColumnVisible))
            SyncOptionalColumns();
    }

    private void SyncOptionalColumns()
    {
        ColumnWidths.SetColumnVisibility("Car", CarColumnVisible);
        ColumnWidths.SetColumnVisibility("Driver", DriverColumnVisible);
    }

    #endregion

    #region Year

    /// <summary>The years with trips or readings and the current year, newest first.</summary>
    public ObservableCollection<int> AvailableYears { get; } = [];

    /// <summary>Nullable because the year list pushes null back while it is being refilled.</summary>
    [ObservableProperty]
    private int? _selectedYear;

    /// <summary>Set while <see cref="AvailableYears"/> is being replaced.</summary>
    private bool _refillingYears;

    partial void OnSelectedYearChanged(int? value)
    {
        if (value.HasValue && !_refillingYears)
        {
            CurrentPage = 1;
            LoadTrips();
        }
    }

    /// <summary>Shows the year asked for, if any, and reads the trips again, since the page is kept between visits.</summary>
    public void Open(int? year)
    {
        MileageRates.CheckForUpdateOnce();
        if (year is { } chosen && chosen != SelectedYear)
            SelectedYear = chosen;
        else
            LoadTrips();
    }

    private void RefillYears(CompanyData data)
    {
        var years = MileageLog.Years(data).ToList();

        // A year asked for from elsewhere may have nothing in it yet, and the list can only select a year it holds.
        if (SelectedYear is { } chosen && !years.Contains(chosen))
            years = years.Append(chosen).OrderDescending().ToList();

        if (years.SequenceEqual(AvailableYears))
            return;

        var keep = SelectedYear ?? DateTime.Today.Year;
        _refillingYears = true;
        AvailableYears.Clear();
        foreach (var year in years)
            AvailableYears.Add(year);

        SelectedYear = null;
        SelectedYear = keep;
        _refillingYears = false;
    }

    #endregion

    #region Statistics

    [ObservableProperty]
    private string _businessLabel = string.Empty;

    [ObservableProperty]
    private string _totalLabel = string.Empty;

    [ObservableProperty]
    private string _businessDistanceText = string.Empty;

    [ObservableProperty]
    private string _totalDistanceText = string.Empty;

    [ObservableProperty]
    private string _businessUseText = string.Empty;

    /// <summary>Shown under the total and business use cards while there is no total.</summary>
    [ObservableProperty]
    private string _readingsHint = string.Empty;

    /// <summary>Whether the company has someone's own car, whose trips are paid back to them.</summary>
    [ObservableProperty]
    private bool _showOwedCard;

    [ObservableProperty]
    private string _owedText = string.Empty;

    [ObservableProperty]
    private string _owedPeopleText = string.Empty;

    /// <summary>Whether someone is owed, counting trips with no rate yet, since the Pay back window is where a company outside Canada and the US types its rate.</summary>
    [ObservableProperty]
    private bool _canPayBack;

    [ObservableProperty]
    private bool _hasCars;

    [ObservableProperty]
    private string _emptyTitle = string.Empty;

    [ObservableProperty]
    private string _addButtonText = string.Empty;

    [ObservableProperty]
    private string _addButtonTooltip = string.Empty;

    [ObservableProperty]
    private bool _canExport;

    private void UpdateStatistics(CompanyData data, MileageSummary summary)
    {
        bool km = summary.Unit == DistanceUnit.Kilometres;
        BusinessLabel = km ? "Business km".Translate() : "Business miles".Translate();
        TotalLabel = km ? "Total km".Translate() : "Total miles".Translate();

        BusinessDistanceText = MileageLog.FormatDistance(summary.BusinessDistance, summary.Unit);
        TotalDistanceText = summary.TotalDistance is { } total ? MileageLog.FormatDistance(total, summary.Unit) : "—";
        BusinessUseText = summary.BusinessPercent is { } percent ? MileageLog.FormatNumber(percent) + "%" : "—";
        // Only a business car has readings, so a company that just pays staff back has none to add.
        ReadingsHint = summary.HasReadings || data.Cars.All(c => c.Kind != CarKind.Business)
            ? string.Empty
            : "Add the odometer readings in Cars.".Translate();

        ShowOwedCard = data.Cars.Any(c => c.Kind == CarKind.Personal);
        // Someone whose trips have no rate yet still counts, since the table shows them as owed.
        var owed = ShowOwedCard ? MileagePayback.Owed(data, DateTime.Today) : [];
        OwedText = CurrencyService.Format(owed.Sum(p => p.Amount));
        OwedPeopleText = owed.Count == 1 ? "{0} person".TranslateFormat(owed.Count) : "{0} people".TranslateFormat(owed.Count);
        CanPayBack = owed.Count > 0;

        HasCars = data.Cars.Count > 0;
        EmptyTitle = HasCars ? "No trips in {0}".TranslateFormat(summary.Year) : "Add your car to start your mileage log".Translate();
        AddButtonText = HasCars ? "Add Trip".Translate() : "Add car".Translate();
        AddButtonTooltip = HasCars ? "Record a trip you drove for the business".Translate() : "Add the car you drive for work".Translate();
        CanExport = MileageLog.TripsIn(data, summary.Year).Count > 0;
    }

    #endregion

    #region Table

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            FilterTrips();
        });

    private readonly List<TripDisplayItem> _allTrips = [];

    /// <summary>Trips for display in the table.</summary>
    public BatchObservableCollection<TripDisplayItem> Trips { get; } = [];

    protected override void OnSortOrPageChanged() => FilterTrips();

    #endregion

    public MileagePageViewModel(MileageModalsViewModel? modals = null, CarModalsViewModel? carModals = null,
        MileagePayBackViewModel? payBack = null)
    {
        _modals = modals;
        _carModals = carModals;
        _payBack = payBack;
        SelectedYear = DateTime.Today.Year;

        EnableDeferredUndoRefresh(p => p == PageNames.Mileage, LoadTrips);

        if (_modals != null)
        {
            _modals.TripsChanged += OnTripsChanged;
            _modals.TripSaved += OnTripSaved;
        }
        if (_carModals != null)
            _carModals.CarsChanged += OnTripsChanged;
        if (_payBack != null)
            _payBack.PaymentsChanged += OnTripsChanged;
    }

    /// <summary>Unsubscribes from the modals so this page stops reacting once another company is opened.</summary>
    public override void Cleanup()
    {
        base.Cleanup();
        if (_modals != null)
        {
            _modals.TripsChanged -= OnTripsChanged;
            _modals.TripSaved -= OnTripSaved;
        }
        if (_carModals != null)
            _carModals.CarsChanged -= OnTripsChanged;
        if (_payBack != null)
            _payBack.PaymentsChanged -= OnTripsChanged;
    }

    private void OnTripsChanged(object? sender, EventArgs e) => LoadTrips();

    // A trip saved into another year would otherwise seem to vanish from the table.
    private void OnTripSaved(object? sender, int year)
    {
        if (year != SelectedYear)
            SelectedYear = year;
    }

    // The card labels and the empty title are translated as they are set, so a new language needs them set again.
    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e) => LoadTrips();

    #region Data Loading

    /// <summary>Reads the chosen year's trips and business use again.</summary>
    public void LoadTrips()
    {
        _allTrips.Clear();

        if (App.CompanyManager?.CompanyData is not { } data)
        {
            Trips.Clear();
            return;
        }

        RefillYears(data);
        var year = SelectedYear ?? DateTime.Today.Year;
        var summary = MileageLog.For(data, year);

        _allTrips.AddRange(MileageLog.TripsIn(data, year).Select(t => new TripDisplayItem(data, t, summary.Unit)));
        HasSeveralCars = data.Cars.Count > 1;
        HasOtherDrivers = _allTrips.Any(t => !t.IsDrivenByYou);
        SyncOptionalColumns();
        UpdateStatistics(data, summary);
        FilterTrips();
    }

    private void FilterTrips()
    {
        var list = _allTrips;

        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, t => [t.WhereTo, t.Purpose, t.CarText, t.DriverText]).ToList();

        Trips.ReplaceAll(Paginate(list, "trip", "trips"));
    }

    #endregion

    #region Commands

    /// <summary>Adds a trip, or the first car when there is none yet, since every trip is in a car.</summary>
    [RelayCommand]
    private void AddTrip()
    {
        if (HasCars)
            _modals?.OpenAddModal();
        else
            _carModals?.OpenAddCar(SelectedYear ?? DateTime.Today.Year, () => _modals?.OpenAddModal());
    }

    [RelayCommand]
    private void OpenCars() => _carModals?.OpenCars(SelectedYear ?? DateTime.Today.Year);

    [RelayCommand]
    private void PayBack() => _payBack?.Open();

    [RelayCommand]
    private void EditTrip(TripDisplayItem? item)
    {
        if (item != null) _modals?.OpenEditModal(item.Trip);
    }

    [RelayCommand]
    private async Task DeleteTrip(TripDisplayItem? item)
    {
        if (item != null && _modals != null)
            await _modals.DeleteTrip(item.Trip);
    }

    /// <summary>Saves the year's trips and readings as a PDF to keep or hand to an accountant.</summary>
    [RelayCommand]
    private async Task ExportPdfAsync()
    {
        if (!CanExport || App.CompanyManager?.CompanyData is not { } data || SelectedYear is not { } year)
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        try
        {
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the mileage log".Translate(),
                SuggestedFileName = MileagePdfRenderer.FileName(year),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });

            if (file == null)
                return;

            var report = MileageLog.Report(data, year);
            var company = data.Settings.Company;
            byte[] bytes = await Task.Run(() => MileagePdfRenderer.Render(report, company));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);

            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.MileageLogExported);
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Mileage.Pdf");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }

    #endregion
}

/// <summary>
/// Display model for a trip in the table.
/// </summary>
public class TripDisplayItem
{
    public TripDisplayItem(CompanyData data, Trip trip, DistanceUnit unit)
    {
        Trip = trip;
        DistanceText = MileageLog.FormatDistance(trip.Distance, unit);

        var car = MileageLog.CarOf(data, trip);
        CarText = car?.Name ?? string.Empty;
        IsDrivenByYou = car is not { Kind: CarKind.Personal }
                        && data.Employees.All(e => e.Id != trip.DriverEmployeeId)
                        && string.IsNullOrWhiteSpace(trip.DriverName);
        DriverText = IsDrivenByYou ? "You".Translate() : MileageLog.DriverName(data, trip);

        if (car is { Kind: CarKind.Personal })
        {
            IsPaid = MileagePayback.IsPaid(data, trip);
            IsOwed = !IsPaid;
        }
    }

    public Trip Trip { get; }

    public string DateText => DateFormatService.Format(Trip.Date);

    public string CarText { get; }

    public string DriverText { get; }

    public bool IsDrivenByYou { get; }

    public string WhereTo => Trip.WhereTo;

    public string Purpose => Trip.Purpose;

    public string DistanceText { get; }

    /// <summary>A trip in someone's own car that has been paid back to them.</summary>
    public bool IsPaid { get; }

    /// <summary>A trip in someone's own car still to be paid back to them.</summary>
    public bool IsOwed { get; }
}
