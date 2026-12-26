using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>A label over a value on a detail page's facts card.</summary>
public sealed record Fact(string Label, string Value)
{
    public bool HasDivider { get; init; }
}

/// <summary>One trip: where, why, how far, in which car and whether the driver was paid back; a trip still on its way can be edited.</summary>
public sealed partial class TripDetailViewModel : InsightsViewModel
{
    private readonly string _id;

    public TripDetailViewModel(string id, IBooksHub? hub = null) : base(hub)
    {
        _id = id;
        Rebuild();
    }

    [ObservableProperty]
    public partial bool Found { get; private set; }

    [ObservableProperty]
    public partial bool ShowMissing { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? Subtitle { get; private set; }

    [ObservableProperty]
    public partial string DistanceText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? PillText { get; private set; }

    [ObservableProperty]
    public partial PillKind PillKind { get; private set; }

    [ObservableProperty]
    public partial Geometry? PillIcon { get; private set; }

    [ObservableProperty]
    public partial bool PillBusy { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<Fact> Facts { get; private set; } = [];

    /// <summary>The trip when it is still on this phone, or null once it is in the books.</summary>
    [ObservableProperty]
    public partial PendingItem? PendingItem { get; private set; }

    [ObservableProperty]
    public partial bool CanEdit { get; private set; }

    /// <summary>The computer's words when it could not add the trip.</summary>
    [ObservableProperty]
    public partial string? ResultText { get; private set; }

    [ObservableProperty]
    public partial string ClosingNote { get; private set; } = "Edit this on your computer.".Translate();

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void Edit()
    {
        if (PendingItem is { } item)
            Open(Routes.NewTrip + "?pending=" + Uri.EscapeDataString(item.Id), item);
    }

    private void Rebuild()
    {
        UpdateNotice();
        if (Snapshot is not { } books)
        {
            Found = ShowMissing = false;
            return;
        }

        var unit = books.Company.MileageUnit;
        var trip = books.Lists.Trips.FirstOrDefault(t => t.Id == _id)
            ?? books.Lists.Trips.FirstOrDefault(t => !string.IsNullOrEmpty(t.PhoneUid) && t.PhoneUid == _id);
        if (trip is not null)
        {
            ShowBooked(books, trip, unit);
            return;
        }

        var item = Pending.FirstOrDefault(p => p.Id == _id) ?? Books?.FindPending(_id);
        if (item is not null && PendingTrips.Read(item) is { } data)
        {
            ShowPending(books, item, data, unit);
            return;
        }

        Found = false;
        ShowMissing = true;
    }

    private void ShowBooked(PhoneSnapshot books, SnapTrip trip, string unit)
    {
        Found = true;
        ShowMissing = false;
        PendingItem = null;
        CanEdit = false;
        ResultText = null;
        ClosingNote = "Edit this on your computer.".Translate();
        Title = Heading(trip.WhereTo, trip.Purpose);
        Subtitle = string.Equals(Title, trip.Purpose, StringComparison.Ordinal) ? null : trip.Purpose;
        DistanceText = InsightsFormat.Distance(trip.Distance, unit);
        var car = books.Lists.Cars.FirstOrDefault(c => c.Id == trip.CarId);
        var personal = string.Equals(car?.Kind, "Personal", StringComparison.OrdinalIgnoreCase);
        (PillText, PillKind, PillIcon, PillBusy) = trip.IsPaid ? ("Paid back".Translate(), PillKind.Success, (Geometry?)null, false) : (null, PillKind.Neutral, null, false);

        var facts = new List<Fact>
        {
            new("Date".Translate(), DateText.Long(trip.Date)),
            new("Where to".Translate(), Blank(trip.WhereTo)),
            new("Purpose".Translate(), Blank(trip.Purpose)),
            new("Distance".Translate(), DistanceText)
        };
        if (CarText(car, trip.CarName) is { } carText)
            facts.Add(new Fact("Car".Translate(), carText));
        if (!string.IsNullOrWhiteSpace(trip.DriverName))
            facts.Add(new Fact("Driver".Translate(), trip.DriverName!));
        if (trip.IsPaid)
            facts.Add(new Fact("Paid back".Translate(), trip.PaidAmount is { } paid ? Money.Display(paid) : "Yes".Translate()));
        else if (personal)
            facts.Add(new Fact("Paid back".Translate(), "Not yet".Translate()));
        Facts = Divide(facts);
    }

    private void ShowPending(PhoneSnapshot books, PendingItem item, TripAddData data, string unit)
    {
        Found = true;
        ShowMissing = false;
        PendingItem = item;
        CanEdit = item.CanEdit;
        ResultText = item.NeedsAttention ? item.Result?.Message ?? item.Error : null;
        ClosingNote = item.CanEdit ? "You can change this trip until it goes to your computer.".Translate() : "Edit this on your computer once it arrives.".Translate();
        Title = Heading(data.WhereTo, data.Purpose);
        Subtitle = string.Equals(Title, data.Purpose, StringComparison.Ordinal) ? null : data.Purpose;
        DistanceText = InsightsFormat.Distance(data.Distance, unit);
        var (kind, icon, busy) = StatusPill.StyleFor(item.State);
        (PillText, PillKind, PillIcon, PillBusy) = (item.StatusLabel, kind, icon, busy);

        var car = string.IsNullOrEmpty(data.CarId) ? MileageViewModel.MainCar(books) : books.Lists.Cars.FirstOrDefault(c => c.Id == data.CarId);
        var facts = new List<Fact>
        {
            new("Date".Translate(), DateText.Long(data.Date)),
            new("Where to".Translate(), Blank(data.WhereTo)),
            new("Purpose".Translate(), Blank(data.Purpose)),
            new("Distance".Translate(), DistanceText)
        };
        if (CarText(car, null) is { } carText)
            facts.Add(new Fact("Car".Translate(), carText));
        Facts = Divide(facts);
    }

    private static string Heading(string whereTo, string purpose) =>
        !string.IsNullOrWhiteSpace(whereTo) ? whereTo : !string.IsNullOrWhiteSpace(purpose) ? purpose : "Trip".Translate();

    private static string Blank(string text) => string.IsNullOrWhiteSpace(text) ? "Not given".Translate() : text;

    private static string? CarText(SnapCar? car, string? fallbackName)
    {
        if (car is null)
            return string.IsNullOrWhiteSpace(fallbackName) ? null : fallbackName;
        if (string.Equals(car.Kind, "Personal", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(car.OwnerName) ? "{0} · Personal car".TranslateFormat(car.Name) : "{0} · {1}'s own car".TranslateFormat(car.Name, car.OwnerName);
        return "{0} · Business car".TranslateFormat(car.Name);
    }

    private static List<Fact> Divide(List<Fact> facts) => facts.Select((f, i) => f with { HasDivider = i > 0 }).ToList();
}
