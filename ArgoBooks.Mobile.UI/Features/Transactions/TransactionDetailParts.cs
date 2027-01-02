using ArgoBooks.Mobile.UI.Controls;
using System.Globalization;
using System.Windows.Input;
using ArgoBooks.Mobile.UI.Formatting;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

public enum TransactionDetailState { Loading, Record, Missing }

public enum ReceiptState { None, OnComputer, OnPhone }

public enum StepState { Done, Current, Attention, Upcoming }

/// <summary>One label-and-value pair in the facts card; a fact with a route opens it when tapped.</summary>
public sealed class DetailFact : IWideFact
{
    public required string Label { get; init; }

    public required string Value { get; init; }

    public string? Route { get; init; }

    /// <summary>Asks for the whole card width, for values too long to sit beside another.</summary>
    public bool Wide { get; init; }

    public ICommand? Open { get; init; }

    public bool IsLink => Route is not null;
}

/// <summary>An item line: what it is, how many at what price, and its amount.</summary>
public sealed class DetailLine
{
    public required string Title { get; init; }

    public string? Detail { get; init; }

    public decimal? Amount { get; init; }

    public CurrencyInfo? Currency { get; init; }

    public bool ShowDivider { get; init; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);
}

/// <summary>A line under the items: subtotal, a tax, shipping or the total.</summary>
public sealed class DetailSum
{
    public required string Label { get; init; }

    public required decimal Amount { get; init; }

    public CurrencyInfo? Currency { get; init; }

    public bool IsTotal { get; init; }

    public bool IsPart => !IsTotal;
}

/// <summary>One step on the way from this phone into the books.</summary>
public sealed class DetailStep
{
    public required string Text { get; init; }

    public string? Detail { get; init; }

    public required StepState State { get; init; }

    public bool IsLast { get; init; }

    public bool IsDone => State == StepState.Done;

    public bool IsCurrent => State == StepState.Current;

    public bool IsAttention => State == StepState.Attention;

    public bool IsUpcoming => State == StepState.Upcoming;

    public bool ShowLine => !IsLast;

    public Avalonia.Thickness TextMargin => IsLast ? new(0, 2, 0, 0) : new(0, 2, 0, 16);

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public Geometry? Icon => State switch
    {
        StepState.Done => Icons.Check,
        StepState.Attention => Icons.WarningOutline,
        _ => null
    };
}

/// <summary>A photo kept with a record on this phone.</summary>
public sealed class DetailPhoto
{
    public required string Path { get; init; }

    public required int Index { get; init; }

    public required ICommand Open { get; init; }

    public bool IsImage => ReceiptPhotos.IsImage(Path);

    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Words the detail page shares between booked and phone records.</summary>
public static class DetailText
{
    public static string Quantity(decimal quantity) =>
        Money.Number(quantity, quantity == decimal.Truncate(quantity) ? 0 : 2);

    /// <summary>"2 × $13.99", or null when a single item says nothing more than its amount.</summary>
    public static string? QuantityTimesPrice(decimal quantity, decimal unitPrice, decimal amount, CurrencyInfo? currency)
    {
        if (quantity == 1 && unitPrice == amount)
            return null;
        if (quantity == 0)
            return null;
        return Quantity(quantity) + " \u00D7 " + Money.Display(unitPrice, currency: currency);
    }

    /// <summary>"GST 5%" or just "GST" when the rate is unknown.</summary>
    public static string TaxLabel(string? name, decimal? percent)
    {
        var label = string.IsNullOrWhiteSpace(name) ? "Tax".Translate() : name.Trim();
        if (percent is not { } rate || rate == 0 || label.Contains('%'))
            return label;
        return label + " " + rate.ToString("0.###", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>"Tue, Sep 8, 2025": the weekday helps people place a receipt.</summary>
    public static string Date(DateOnly date) =>
        date.ToString(DisplaySettings.Current.DayFirst ? "ddd d MMM yyyy" : "ddd, MMM d, yyyy", PhoneLanguage.Culture);

    /// <summary>Where a booked record came from, as far as the books can tell.</summary>
    public static string ReceiptSource(string? source) => source switch
    {
        "AI Scanned" => "Scanned on your computer".Translate(),
        "Mobile" => "Scanned on a phone".Translate(),
        _ => "On your computer".Translate()
    };
}
