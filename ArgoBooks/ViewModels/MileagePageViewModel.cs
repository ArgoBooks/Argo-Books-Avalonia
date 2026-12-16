using System.Collections.ObjectModel;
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
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Mileage page, which lists a year's business trips with the vehicle's odometer readings for that year.
/// </summary>
public partial class MileagePageViewModel : SortablePageViewModelBase
{
    private readonly MileageModalsViewModel? _modals;

    /// <summary>
    /// Column widths manager for the table (shared across page navigations).
    /// </summary>
    public MileageTableColumnWidths ColumnWidths => App.MileageColumnWidths;

    #region Column Visibility

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("Mileage", new Dictionary<string, bool>
    {
        ["Date"] = true,
        ["WhereTo"] = true,
        ["Purpose"] = true,
        ["Distance"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showDateColumn = ColumnDefaults.Load("Date");

    [ObservableProperty]
    private bool _showWhereToColumn = ColumnDefaults.Load("WhereTo");

    [ObservableProperty]
    private bool _showPurposeColumn = ColumnDefaults.Load("Purpose");

    [ObservableProperty]
    private bool _showDistanceColumn = ColumnDefaults.Load("Distance");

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

    /// <summary>Shown under the odometer box when the readings are unusable or the trips don't fit inside them.</summary>
    [ObservableProperty]
    private string _readingsProblem = string.Empty;

    /// <summary>The unit's name as it reads after a number other than one, for the odometer boxes.</summary>
    [ObservableProperty]
    private string _unitText = string.Empty;

    [ObservableProperty]
    private string _emptyTitle = string.Empty;

    [ObservableProperty]
    private bool _canExport;

    private void UpdateStatistics(MileageSummary summary)
    {
        bool km = summary.Unit == DistanceUnit.Kilometres;
        BusinessLabel = km ? "Business km".Translate() : "Business miles".Translate();
        TotalLabel = km ? "Total km".Translate() : "Total miles".Translate();
        UnitText = MileageLog.UnitText(summary.Unit, 0m);

        BusinessDistanceText = MileageLog.FormatDistance(summary.BusinessDistance, summary.Unit);
        TotalDistanceText = summary.TotalDistance is { } total ? MileageLog.FormatDistance(total, summary.Unit) : "—";
        BusinessUseText = summary.BusinessPercent is { } percent ? MileageLog.FormatNumber(percent) + "%" : "—";
        ReadingsHint = summary.HasReadings ? string.Empty : "Add the odometer readings below.".Translate();
        ReadingsProblem = summary.TripsExceedReadings
            ? "Your trips add up to more than the odometer readings show for {0}.".TranslateFormat(summary.Year)
            : summary.HasReadings && summary.TotalDistance is null
                ? "The reading at the end of the year needs to be higher than the one at the start.".Translate()
                : string.Empty;

        EmptyTitle = "No trips in {0}".TranslateFormat(summary.Year);
        CanExport = summary.TripCount > 0;
    }

    #endregion

    #region Odometer

    [ObservableProperty]
    private string _vehicle = string.Empty;

    [ObservableProperty]
    private decimal? _odometerStart;

    [ObservableProperty]
    private decimal? _odometerEnd;

    /// <summary>Set while the page puts the stored values in the boxes, so they are not read back as typed.</summary>
    private bool _showingReadings;

    /// <summary>The year the boxes hold, which a change is stored against.</summary>
    private int? _readingsYear;

    partial void OnVehicleChanged(string value) => ReadingTyped();

    partial void OnOdometerStartChanged(decimal? value) => ReadingTyped();

    partial void OnOdometerEndChanged(decimal? value) => ReadingTyped();

    /// <summary>Waits until the box has finished handing over its text, so putting the kept value back reaches the box.</summary>
    private void ReadingTyped()
    {
        if (!_showingReadings)
            Dispatcher.UIThread.Post(CommitReadings);
    }

    private void ShowReadings(int year, MileageYear? stored)
    {
        _showingReadings = true;
        _readingsYear = year;
        Vehicle = stored?.Vehicle ?? string.Empty;
        OdometerStart = stored?.OdometerStart;
        OdometerEnd = stored?.OdometerEnd;
        _showingReadings = false;
    }

    /// <summary>Stores the vehicle and readings for the year, each change as one undo step.</summary>
    private void CommitReadings()
    {
        if (App.CompanyManager?.CompanyData is not { } data || _readingsYear is not { } year)
            return;

        var stored = MileageLog.YearOf(data, year);
        var vehicle = Vehicle.Trim();
        var start = Reading(OdometerStart, stored?.OdometerStart);
        var end = Reading(OdometerEnd, stored?.OdometerEnd);

        if (vehicle == (stored?.Vehicle ?? string.Empty) && start == stored?.OdometerStart && end == stored?.OdometerEnd)
        {
            ShowReadings(year, stored);
            return;
        }

        // The year's row is only made once something in it changes, so undoing that first change takes the row away again.
        var row = stored ?? new MileageYear { Year = year };
        var before = stored?.Clone();
        if (stored == null)
            data.MileageYears.Add(row);

        row.Vehicle = vehicle;
        row.OdometerStart = start;
        row.OdometerEnd = end;
        var after = row.Clone();

        void Apply(MileageYear? state)
        {
            if (state == null)
            {
                data.MileageYears.Remove(row);
            }
            else
            {
                if (!data.MileageYears.Contains(row))
                    data.MileageYears.Add(row);
                row.Vehicle = state.Vehicle;
                row.OdometerStart = state.OdometerStart;
                row.OdometerEnd = state.OdometerEnd;
            }
            data.MarkAsModified();
        }

        data.MarkAsModified();
        App.UndoRedoManager.RecordAction(new DelegateAction($"Edit mileage year '{year}'", () => Apply(before), () => Apply(after)));
        LoadTrips();
    }

    /// <summary>An emptied box clears the reading, and a negative one keeps the stored reading.</summary>
    private static decimal? Reading(decimal? typed, decimal? stored) => typed switch
    {
        null => null,
        < 0 => stored,
        { } value => MileageLog.RoundDistance(value)
    };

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

    public MileagePageViewModel(MileageModalsViewModel? modals = null)
    {
        _modals = modals;
        SelectedYear = DateTime.Today.Year;

        EnableDeferredUndoRefresh(p => p == PageNames.Mileage, LoadTrips);

        if (_modals != null)
        {
            _modals.TripsChanged += OnTripsChanged;
            _modals.TripSaved += OnTripSaved;
        }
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

    /// <summary>Reads the chosen year's trips and readings again.</summary>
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

        _allTrips.AddRange(MileageLog.TripsIn(data, year).Select(t => new TripDisplayItem(t, summary.Unit)));
        UpdateStatistics(summary);
        ShowReadings(year, MileageLog.YearOf(data, year));
        FilterTrips();
    }

    private void FilterTrips()
    {
        var list = _allTrips;

        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, t => [t.WhereTo, t.Purpose]).ToList();

        Trips.ReplaceAll(Paginate(list, "trip", "trips"));
    }

    #endregion

    #region Commands

    [RelayCommand]
    private void AddTrip() => _modals?.OpenAddModal();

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

            var summary = MileageLog.For(data, year);
            var readings = MileageLog.YearOf(data, year)?.Clone();
            var trips = MileageLog.TripsIn(data, year).Select(t => t.Clone()).ToList();
            var company = data.Settings.Company;
            byte[] bytes = await Task.Run(() => MileagePdfRenderer.Render(summary, readings, trips, company));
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
public class TripDisplayItem(Trip trip, DistanceUnit unit)
{
    public Trip Trip { get; } = trip;

    public string DateText => DateFormatService.Format(Trip.Date);

    public string WhereTo => Trip.WhereTo;

    public string Purpose => Trip.Purpose;

    public string DistanceText { get; } = MileageLog.FormatDistance(trip.Distance, unit);
}
