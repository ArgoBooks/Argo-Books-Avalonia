using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>A trip as the list shows it, from the books or still on its way from this phone.</summary>
public sealed record TripEntry(string Id, DateOnly Date, string WhereTo, string Purpose, decimal Distance, string? CarName, PendingItem? Pending)
{
    /// <summary>False for a trip the computer refused or one not sent yet, which is listed but not added into the distances.</summary>
    public bool Counts => Pending?.State is not (PendingState.Rejected or PendingState.Draft);
}

/// <summary>A trip row: where to, what for and in which car, the distance and the day.</summary>
public sealed record TripRow(string Id, string Title, string Subtitle, string DistanceText, string DayText, PendingItem? Pending)
{
    public bool HasDivider { get; init; }
}

/// <summary>A month's trips in one card, with the month's distance and count in its heading.</summary>
public sealed record TripMonth(string Title, string Summary, IReadOnlyList<TripRow> Rows);

/// <summary>The top of the mileage page: this year's distance and the month chart.</summary>
public sealed record MileageSummary(string YearLabel, string DistanceText, string TripsText, IReadOnlyList<BarPoint> Months, string ChartTitle);

/// <summary>Mileage: this year's distance and trips by month, every trip grouped by month, and Log a trip when the computer can take trips.</summary>
public sealed partial class MileageViewModel : InsightsViewModel
{
    public MileageViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    /// <summary>The summary first, then one card per month, newest first; the list virtualizes per month.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> Items { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasTrips { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial bool ShowOff { get; private set; }

    /// <summary>Whether Log a trip shows: the company keeps mileage and its computer takes trips from the phone.</summary>
    [ObservableProperty]
    public partial bool CanLog { get; private set; }

    public string EmptyMessage => CanLog
        ? "Trips you log here or on your computer show up here.".Translate()
        : "Trips you log on your computer show up here. Update Argo Books on your computer to log trips from this phone too.".Translate();

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void LogTrip() => Open(Routes.NewTrip);

    [RelayCommand]
    private void OpenTrip(TripRow? row)
    {
        if (row is not null)
            Open(Routes.Trip(row.Id));
    }

    /// <summary>The books' trips plus this phone's trips the books don't have yet, newest first.</summary>
    public static IReadOnlyList<TripEntry> Entries(PhoneSnapshot books, IReadOnlyList<PendingItem> pending)
    {
        var booked = books.Lists.Trips
            .Select(t => new TripEntry(t.Id, t.Date, t.WhereTo, t.Purpose, t.Distance, t.CarName, null))
            .ToList();
        var known = books.Lists.Trips.Select(t => t.PhoneUid).Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        var waiting = pending
            .Where(p => p.Kind == PhoneOpKinds.TripAdd && !known.Contains(p.Id))
            .Select(p => (Item: p, Data: PendingTrips.Read(p)))
            .Where(p => p.Data is not null)
            .Select(p => new TripEntry(p.Item.Id, p.Data!.Date, p.Data.WhereTo, p.Data.Purpose, p.Data.Distance, CarName(books, p.Data.CarId), p.Item));
        return waiting.Concat(booked)
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.Pending is not null)
            .ToList();
    }

    /// <summary>The car's name, or for no car the one the computer picks: the business car of the latest trip, else the first business car.</summary>
    public static string? CarName(PhoneSnapshot books, string? carId)
    {
        if (!string.IsNullOrEmpty(carId))
            return books.Lists.Cars.FirstOrDefault(c => c.Id == carId)?.Name;
        return MainCar(books)?.Name;
    }

    public static SnapCar? MainCar(PhoneSnapshot books)
    {
        var business = books.Lists.Cars.Where(c => string.Equals(c.Kind, "Business", StringComparison.OrdinalIgnoreCase)).ToList();
        var latest = books.Lists.Trips
            .Where(t => business.Any(c => c.Id == t.CarId))
            .OrderByDescending(t => t.Date)
            .FirstOrDefault();
        return latest is null ? business.FirstOrDefault() : business.First(c => c.Id == latest.CarId);
    }

    private void Rebuild()
    {
        UpdateNotice();
        if (Snapshot is not { } books)
        {
            Items = [];
            HasTrips = ShowEmpty = ShowOff = CanLog = false;
            OnPropertyChanged(nameof(EmptyMessage));
            return;
        }

        var unit = books.Company.MileageUnit;
        var on = books.Company.Features.Mileage;
        CanLog = on && Books?.Supports(PhoneOpKinds.TripAdd) == true;
        OnPropertyChanged(nameof(EmptyMessage));
        var entries = Entries(books, Pending);
        HasTrips = entries.Count > 0;
        ShowOff = !on && !HasTrips;
        ShowEmpty = on && !HasTrips;
        if (!HasTrips)
        {
            Items = [];
            return;
        }

        var today = DateText.Today;
        var thisYear = entries.Where(e => e.Date.Year == today.Year && e.Counts).ToList();
        var months = Enumerable.Range(1, 12).Select(month =>
        {
            var inMonth = thisYear.Where(e => e.Date.Month == month).ToList();
            var first = new DateOnly(today.Year, month, 1);
            var distance = inMonth.Sum(e => e.Distance);
            return new BarPoint(
                DateText.MonthShort(first)[..1],
                (double)distance,
                DateText.Month(first),
                $"{InsightsFormat.Distance(distance, unit)} · {InsightsFormat.Count(inMonth.Count, "1 trip".Translate(), "{0} trips".Translate())}");
        }).ToList();
        var summary = new MileageSummary(
            "Driven this year".Translate(),
            InsightsFormat.Distance(thisYear.Sum(e => e.Distance), unit),
            InsightsFormat.Count(thisYear.Count, "1 trip in {1}".Translate(), "{0} trips in {1}".Translate(), today.Year.ToString(CultureInfo.InvariantCulture)),
            months,
            "By month".Translate());

        var items = new List<object> { summary };
        foreach (var month in entries.GroupBy(e => (e.Date.Year, e.Date.Month)))
        {
            var list = month.ToList();
            var counted = list.Where(e => e.Counts).ToList();
            var first = new DateOnly(month.Key.Year, month.Key.Month, 1);
            items.Add(new TripMonth(
                DateText.Month(first),
                $"{InsightsFormat.Distance(counted.Sum(e => e.Distance), unit)} · {InsightsFormat.Count(counted.Count, "1 trip".Translate(), "{0} trips".Translate())}",
                list.Select((e, i) => Row(e, unit, today) with { HasDivider = i > 0 }).ToList()));
        }
        Items = items;
    }

    private static TripRow Row(TripEntry entry, string unit, DateOnly today)
    {
        var title = !string.IsNullOrWhiteSpace(entry.WhereTo) ? entry.WhereTo : !string.IsNullOrWhiteSpace(entry.Purpose) ? entry.Purpose : "Trip".Translate();
        var parts = new[] { string.Equals(title, entry.Purpose, StringComparison.Ordinal) ? null : entry.Purpose, entry.CarName }
            .Where(p => !string.IsNullOrWhiteSpace(p));
        return new TripRow(entry.Id, title, string.Join(" · ", parts), InsightsFormat.Distance(entry.Distance, unit), DateText.Short(entry.Date, today), entry.Pending);
    }
}

/// <summary>Reads the trip a pending item carries, once per item, since the item never changes after it is made.</summary>
public static class PendingTrips
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PendingItem, TripAddData> Cache = new();

    /// <summary>The trip, or null when the item holds no readable trip.</summary>
    public static TripAddData? Read(PendingItem item)
    {
        if (item.Kind != PhoneOpKinds.TripAdd || item.Op is not { } op)
            return null;
        if (Cache.TryGetValue(item, out var known))
            return known;
        try
        {
            var data = op.DataAs<TripAddData>();
            Cache.AddOrUpdate(item, data);
            return data;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
