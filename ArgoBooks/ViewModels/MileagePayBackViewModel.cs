using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Pay back window, which pays someone everything they are owed for driving their own car as one expense.
/// </summary>
public partial class MileagePayBackViewModel : ViewModelBase
{
    /// <summary>Raised when a payment is recorded, undone or redone.</summary>
    public event EventHandler? PaymentsChanged;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Set while the window fills its fields, so each change doesn't work out the list again.</summary>
    private bool _loading;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private DateTimeOffset? _paymentDate = new DateTimeOffset(DateTime.Today);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecord))]
    private string? _paymentDateError;

    /// <summary>Whether the company's tax authority publishes no rate, or none for its electric cars, so the rate is the one it types.</summary>
    [ObservableProperty]
    private bool _showRate;

    [ObservableProperty]
    private string _rateLabel = string.Empty;

    [ObservableProperty]
    private decimal? _rate;

    public ObservableCollection<PayBackPersonItem> People { get; } = [];

    [ObservableProperty]
    private bool _hasPeople;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecord))]
    private PayBackPersonItem? _selectedPerson;

    /// <summary>The chosen person's trips, with the ones that have no rate showing none.</summary>
    public ObservableCollection<PayBackTripItem> Trips { get; } = [];

    /// <summary>Notes on the chosen person's amounts: each year of trips with no rate, and a limit the amounts cannot allow for.</summary>
    public ObservableCollection<string> NoRateNotes { get; } = [];

    [ObservableProperty]
    private string _totalText = string.Empty;

    // A person whose trips all lack a rate would be paid nothing, so there is nothing to record.
    public bool CanRecord => SelectedPerson is { Amount: > 0 } && PaymentDateError == null;

    public void Open()
    {
        MileageRates.CheckForUpdateOnce();
        var country = Data?.Settings.Company.Country;

        _loading = true;
        // Where the country sets no rate for electric cars, the typed rate is asked for only once the company has one to pay back.
        var electricOnly = MileageRates.BandedRates(country)?.NoElectricRate == true
                           && Data?.Cars.Any(c => c.Kind == CarKind.Personal && c.Fuel == CarFuel.Electric) == true;
        ShowRate = electricOnly
                   || (!CraFormat.IsCanada(country) && !CraFormat.IsUnitedStates(country) && !MileageRates.HasPublishedRate(country));
        RateLabel = electricOnly ? "Rate per km for electric cars".Translate() : "Rate per km".Translate();
        Rate = Data?.Settings.MileageRate;
        SelectedPerson = null;
        PaymentDate = new DateTimeOffset(DateTime.Today);
        _loading = false;

        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void ChoosePerson(PayBackPersonItem? person) => SelectedPerson = person;

    partial void OnPaymentDateChanged(DateTimeOffset? value)
    {
        if (!_loading)
            Refresh();
    }

    // Written as it is typed, the way the company's own details are, so the list prices the trips at once.
    partial void OnRateChanged(decimal? value)
    {
        var rate = value is > 0 ? value : null;
        if (_loading || Data is not { } data || data.Settings.MileageRate == rate)
            return;

        data.Settings.MileageRate = rate;
        App.CompanyManager?.MarkChangedWithoutUndo();
        Refresh();
    }

    partial void OnSelectedPersonChanged(PayBackPersonItem? value)
    {
        foreach (var person in People)
            person.IsSelected = person == value;

        Trips.Clear();
        NoRateNotes.Clear();
        TotalText = string.Empty;
        if (value == null || Data is not { } data)
            return;

        var unit = MileageLog.UnitFor(data);
        var trips = value.Owed.Trips.Select(p => new PayBackTripItem(p.Trip, p.Amount, unit))
            .Concat(value.Owed.Unpriced.Select(t => new PayBackTripItem(t, null, unit)))
            .OrderBy(t => t.Trip.Date)
            .ThenBy(t => t.Trip.CreatedAt);
        foreach (var trip in trips)
            Trips.Add(trip);

        var banded = MileageRates.BandedRates(data.Settings.Company.Country);
        var electric = value.Owed.Unpriced.Where(t => banded?.HasNoRateFor(t.Date, MileageLog.CarOf(data, t)?.Fuel) == true).ToList();
        if (electric.Count > 0)
            NoRateNotes.Add("There's no official rate for electric cars here. Type a rate per km for electric cars to pay their trips.".Translate());
        foreach (var year in value.Owed.Unpriced.Except(electric).Select(t => t.Date.Year).Distinct().Order())
            NoRateNotes.Add("There's no rate for {0} yet.".TranslateFormat(year));

        // The trips show only business driving, so a limit that counts private driving as well is said rather than worked out.
        if (MileageRates.CountryRates(data.Settings.Company.Country) is { TierCountsAllTravel: true } rates
            && value.Owed.Trips.Select(p => rates.RateOn(p.Trip.Date, MileageLog.CarOf(data, p.Trip)?.Fuel)?.TierLimit).FirstOrDefault(l => l != null) is { } limit)
            NoRateNotes.Add("The first rate covers the business share of the first {0} a car travels in the tax year, private driving included. These amounts count business trips only, so they are too high for a car also driven privately."
                .TranslateFormat(MileageLog.FormatDistance(limit, rates.DistanceUnit)));

        TotalText = CurrencyService.Format(value.Amount);
    }

    /// <summary>Works out who is owed up to the payment date again, keeping the chosen person.</summary>
    private void Refresh()
    {
        var data = Data;
        PaymentDateError = FiledPeriodText.FormError(data, PaymentDate);

        var chosen = SelectedPerson?.Key;
        People.Clear();
        if (data != null && PaymentDate is { } date)
        {
            var unit = MileageLog.UnitFor(data);
            foreach (var person in MileagePayback.Owed(data, date.DateTime.Date))
                People.Add(new PayBackPersonItem(person, unit));
        }
        HasPeople = People.Count > 0;

        // With one person owed there is nobody else to pick.
        SelectedPerson = People.FirstOrDefault(p => p.Key == chosen) ?? (People.Count == 1 ? People[0] : null);
    }

    [RelayCommand]
    private void RecordPayment()
    {
        if (SelectedPerson is not { } chosen)
            return;

        // Worked out again for the payment date, since a trip may have been paid or added since the list was drawn.
        Refresh();

        // Only the person the user picked is paid, even when the refresh has picked someone else.
        if (Data is not { } data || PaymentDate is not { } picked || PaymentDateError != null
            || People.FirstOrDefault(p => p.Key == chosen.Key) is not { Amount: > 0 } found)
            return;

        var person = found.Owed;
        var payment = MileagePayback.RecordPayment(data, person, picked.DateTime.Date);
        App.UndoRedoManager.RecordAction(new DelegateAction($"Add mileage payment to '{person.Name}'",
            () =>
            {
                MileagePayback.Undo(data, payment);
                data.MarkAsModified();
                PaymentsChanged?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                MileagePayback.Redo(data, payment);
                data.MarkAsModified();
                PaymentsChanged?.Invoke(this, EventArgs.Empty);
            }));
        data.MarkAsModified();
        PaymentsChanged?.Invoke(this, EventArgs.Empty);

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.MileagePaidBack, "expense");
        App.AddNotification("Success".Translate(),
            "Paid back {0} to {1}.".TranslateFormat(CurrencyService.Format(person.Amount), person.Name), NotificationType.Success);
        IsOpen = false;
    }
}

/// <summary>
/// One person owed in the Pay back window.
/// </summary>
public partial class PayBackPersonItem : ObservableObject
{
    public PayBackPersonItem(PersonOwed owed, DistanceUnit unit)
    {
        Owed = owed;

        // The same person is found again after the date changes by their employee ID, or by their name when they are not on payroll.
        Key = owed.EmployeeId is { } id ? "id:" + id : "name:" + owed.Name.ToLowerInvariant();

        var count = owed.Trips.Count + owed.Unpriced.Count;
        TripsText = count == 1 ? "{0} trip".TranslateFormat(count) : "{0} trips".TranslateFormat(count);
        DistanceText = MileageLog.FormatDistance(owed.Distance + owed.Unpriced.Sum(t => t.Distance), unit);
        AmountText = CurrencyService.Format(owed.Amount);
    }

    /// <summary>What the person is owed up to the payment date the list was worked out for.</summary>
    public PersonOwed Owed { get; }

    public string Key { get; }

    public string Name => Owed.Name;

    public decimal Amount => Owed.Amount;

    public string TripsText { get; }

    public string DistanceText { get; }

    public string AmountText { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// One trip of the person chosen in the Pay back window.
/// </summary>
public class PayBackTripItem(Trip trip, decimal? amount, DistanceUnit unit)
{
    public Trip Trip { get; } = trip;

    public string DateText => DateFormatService.Format(Trip.Date);

    public string WhereTo => Trip.WhereTo;

    public string DistanceText { get; } = MileageLog.FormatDistance(trip.Distance, unit);

    /// <summary>The trip's amount, or a dash when there is no rate for its date.</summary>
    public string AmountText { get; } = amount is { } value ? CurrencyService.Format(value) : "—";
}
