using ArgoBooks.Mobile.UI.Controls;
using System.Globalization;
using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>Log a trip: distance on the number pad, date, where to, purpose and car; saving makes a trip.add for the computer.</summary>
public sealed partial class NewTripViewModel : InsightsViewModel
{
    private readonly PendingItem? _editing;
    private bool _tried;
    private bool _changed;
    private bool _loading;

    public NewTripViewModel(PendingItem? editing = null, IBooksHub? hub = null) : base(hub)
    {
        _editing = editing;
        _loading = true;
        Date = DateText.Today;
        if (editing is not null && PendingTrips.Read(editing) is { } data)
        {
            Date = data.Date;
            WhereTo = data.WhereTo;
            Purpose = data.Purpose;
            Distance = data.Distance;
            CarId = data.CarId;
        }
        _loading = false;
        Rebuild();
    }

    public string Title => _editing is null ? "Log a trip".Translate() : "Edit trip".Translate();

    [ObservableProperty]
    public partial DateOnly Date { get; set; }

    [ObservableProperty]
    public partial string WhereTo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Purpose { get; set; } = string.Empty;

    [ObservableProperty]
    public partial decimal Distance { get; set; }

    /// <summary>The car picked, or null for the business's main car, which the computer chooses.</summary>
    [ObservableProperty]
    public partial string? CarId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText))]
    public partial string? WhereToMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText))]
    public partial string? PurposeMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText))]
    public partial string? DistanceMessage { get; private set; }

    /// <summary>Why the last save did not happen, in the engine's plain words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveBlockedText))]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial bool HasCars { get; private set; }

    [ObservableProperty]
    public partial string CarText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string UnitText { get; private set; } = "km";

    [ObservableProperty]
    public partial IReadOnlyList<string> PurposeSuggestions { get; private set; } = [];

    /// <summary>Set when the computer can't take trips yet, so the trip waits on this phone.</summary>
    [ObservableProperty]
    public partial string? UpdateNote { get; private set; }

    /// <summary>Set when the trip being edited is already on its way and can no longer change.</summary>
    [ObservableProperty]
    public partial string? LockedNote { get; private set; }

    public bool CanSave => LockedNote is null;

    /// <summary>Why the last press of Save didn't save, beside the button, from the same checks as the messages under each field.</summary>
    public string? SaveBlockedText => WhereToMessage ?? PurposeMessage ?? DistanceMessage ?? Problem;

    public static string DistanceLabel => "Distance".Translate() + Strings.RequiredMark;

    public static string DistancePrompt => "Tap to enter the distance".Translate() + Strings.RequiredMark;

    public string DateLabel => InsightsFormat.FieldDate(Date);

    public string DistanceText => Distance.ToString("#,##0.0", CultureInfo.InvariantCulture);

    public bool HasDistance => Distance > 0;

    /// <summary>Whether anything was typed or picked, so leaving asks first.</summary>
    public bool IsDirty => _changed;

    /// <summary>True once the trip is saved, for tests.</summary>
    public bool Saved { get; private set; }

    protected override void OnBooksChanged() => Rebuild();

    partial void OnDateChanged(DateOnly value) => Changed(nameof(DateLabel));

    partial void OnWhereToChanged(string value) => Changed(null);

    partial void OnPurposeChanged(string value) => Changed(null);

    partial void OnDistanceChanged(decimal value)
    {
        OnPropertyChanged(nameof(HasDistance));
        Changed(nameof(DistanceText));
    }

    partial void OnCarIdChanged(string? value)
    {
        Changed(null);
        Rebuild();
    }

    private void Changed(string? derived)
    {
        if (derived is not null)
            OnPropertyChanged(derived);
        if (_loading)
            return;
        _changed = true;
        if (_tried)
            Check();
    }

    /// <summary>The messages for a trip, each saying what to do, or nulls when it can be saved.</summary>
    public static (string? WhereTo, string? Purpose, string? Distance) Validate(string? whereTo, string? purpose, decimal distance) =>
    (
        string.IsNullOrWhiteSpace(whereTo) ? "Enter where you went.".Translate() : null,
        string.IsNullOrWhiteSpace(purpose) ? "Enter what the trip was for.".Translate() : null,
        Math.Round(distance, 1, MidpointRounding.AwayFromZero) <= 0 ? "Enter a distance above zero.".Translate() : null
    );

    /// <summary>The trip as the computer takes it: trimmed words and the distance to one decimal place, as the computer keeps it.</summary>
    public TripAddData BuildData() => new()
    {
        Date = Date,
        WhereTo = WhereTo.Trim(),
        Purpose = Purpose.Trim(),
        Distance = Math.Round(Distance, 1, MidpointRounding.AwayFromZero),
        CarId = string.IsNullOrEmpty(CarId) ? null : CarId
    };

    private bool Check()
    {
        (WhereToMessage, PurposeMessage, DistanceMessage) = Validate(WhereTo, Purpose, Distance);
        return WhereToMessage is null && PurposeMessage is null && DistanceMessage is null;
    }

    [RelayCommand]
    private void UsePurpose(string? purpose)
    {
        if (!string.IsNullOrWhiteSpace(purpose))
            Purpose = purpose;
    }

    [RelayCommand]
    private async Task PickDateAsync()
    {
        var today = DateText.Today;
        if (await DateSheet.PickAsync("Date".Translate(), Date, today, today) is { } day)
            Date = day;
    }

    [RelayCommand]
    private async Task PickDistanceAsync()
    {
        if (await DistanceSheet.PickAsync(Distance, Snapshot?.Company.MileageUnit) is { } distance)
            Distance = distance;
    }

    [RelayCommand]
    private async Task PickCarAsync()
    {
        if (Snapshot is not { } books || books.Lists.Cars.Count == 0)
            return;
        var main = MileageViewModel.MainCar(books);
        var choices = books.Lists.Cars
            .OrderByDescending(c => c.Id == main?.Id)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new Choice(c.Id, c.Name, CarKindText(c, c.Id == main?.Id)))
            .ToList();
        if (await ChoiceSheet.PickAsync("Car".Translate(), choices, CarId ?? main?.Id) is { } picked)
            CarId = picked == main?.Id && CarId is null ? null : picked;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving || !CanSave)
            return;
        _tried = true;
        Problem = null;
        if (!Check())
            return;
        if (Books is not { } books)
        {
            Problem = "Pair this phone with a company first.".Translate();
            return;
        }

        IsSaving = true;
        try
        {
            var op = books.CreateOp(PhoneOpKinds.TripAdd, BuildData());
            if (_editing is not null)
                op.OpId = _editing.Id;
            var outcome = await SaveOutcome.RunAsync(() => books.SaveAsync(op, []));
            if (outcome.Cancelled)
                return;
            if (!outcome.Saved)
            {
                Problem = outcome.Message;
                return;
            }
            Saved = true;
            _changed = false;
            if (MobileApp.HasRoot)
            {
                MobileApp.Navigator.CloseModal();
                MobileApp.Snackbars.Show(SavedText(books));
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        // Without the app around it (tests, the renderer) there is nobody to ask, so the trip is let go.
        if (IsDirty && MobileApp.HasRoot
            && !await ConfirmSheet.AskAsync(new ConfirmRequest("Discard this trip?".Translate(), "What you entered here won't be kept.".Translate(), "Discard".Translate()) { CancelText = "Keep editing".Translate() }))
            return;
        _changed = false;
        if (MobileApp.HasRoot)
            MobileApp.Navigator.CloseModal();
    }

    private string SavedText(IBooks books) =>
        !books.Supports(PhoneOpKinds.TripAdd) ? "Trip saved. It waits on this phone until your computer is updated.".Translate()
            : books.Status.Online ? "Trip saved. It goes to your computer next.".Translate()
            : "Trip saved. It sends when you're back online.".Translate();

    private static string CarKindText(SnapCar car, bool isMain)
    {
        var kind = string.Equals(car.Kind, "Personal", StringComparison.OrdinalIgnoreCase)
            ? string.IsNullOrWhiteSpace(car.OwnerName) ? "Personal car".Translate() : "{0}'s own car".TranslateFormat(car.OwnerName)
            : "Business car".Translate();
        return isMain ? "{0} · Your main car".TranslateFormat(kind) : kind;
    }

    private void Rebuild()
    {
        UpdateNotice();
        var books = Snapshot;
        UnitText = InsightsFormat.UnitShort(books?.Company.MileageUnit);
        HasCars = books?.Lists.Cars.Count > 0;
        if (books is not null)
        {
            var car = string.IsNullOrEmpty(CarId) ? MileageViewModel.MainCar(books) : books.Lists.Cars.FirstOrDefault(c => c.Id == CarId);
            CarText = car?.Name ?? "My car".Translate();
            PurposeSuggestions = books.Lists.Trips
                .Where(t => !string.IsNullOrWhiteSpace(t.Purpose))
                .GroupBy(t => t.Purpose.Trim(), StringComparer.CurrentCultureIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Max(t => t.Date))
                .Select(g => g.First().Purpose.Trim())
                .Take(3)
                .ToList();
        }
        UpdateNote = Books is { } b && books is not null && !b.Supports(PhoneOpKinds.TripAdd)
            ? "Update Argo Books on your computer so it can add trips from this phone. Trips wait here until then.".Translate()
            : null;
        LockedNote = _editing is { CanEdit: false } && Books?.FindPending(_editing.Id) is { CanEdit: false }
            ? "This trip is already on its way to your computer, so it can't be changed here.".Translate()
            : null;
        OnPropertyChanged(nameof(CanSave));
    }
}
