using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>A slim bar of what customers owe by age, from current on the left to over 90 days on the right, for the "Who owes you" tile.</summary>
public sealed class AgingStrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<decimal>?> AmountsProperty =
        AvaloniaProperty.Register<AgingStrip, IReadOnlyList<decimal>?>(nameof(Amounts));

    static AgingStrip()
    {
        AffectsRender<AgingStrip>(AmountsProperty);
    }

    public AgingStrip()
    {
        Height = 8;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<decimal>? Amounts
    {
        get => GetValue(AmountsProperty);
        set => SetValue(AmountsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var radius = bounds.Height / 2;
        var amounts = Amounts ?? [];
        var total = amounts.Where(a => a > 0).Sum();
        context.DrawRectangle(ThemeBrushes.Get(this, "FillSubtleBrush"), null, new RoundedRect(bounds, radius));
        if (total <= 0 || bounds.Width <= 0)
            return;

        // Only the bar's two outer ends are rounded; the segments inside are split by 2 dp gaps.
        using (context.PushClip(new RoundedRect(bounds, radius)))
        {
            var shown = amounts.Select((a, i) => (Amount: a, Index: i)).Where(s => s.Amount > 0).ToList();
            var gaps = 2d * (shown.Count - 1);
            var width = Math.Max(0, bounds.Width - gaps);
            var x = 0d;
            foreach (var (amount, index) in shown)
            {
                var w = Math.Max(2d, width * (double)(amount / total));
                context.DrawRectangle(ThemeBrushes.Get(this, "Aging" + Math.Min(index, 4) + "Brush"), null, new Rect(x, 0, Math.Min(w, bounds.Width - x), bounds.Height));
                x += w + 2;
            }
        }
    }
}

/// <summary>Icons and tile colours for Home's rows, picked in the view so the view models stay free of drawing types.</summary>
public sealed class HomeIconConverter : IValueConverter
{
    public static readonly HomeIconConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        NeedsLookKind.OverdueInvoices => Icons.ReceiptLong,
        NeedsLookKind.Drafts => Icons.DocumentScanner,
        NeedsLookKind.NeedsAttention => Icons.WarningOutline,
        NeedsLookKind.SalesTax => Icons.Tax,
        SearchKind.Customers => Icons.Person,
        SearchKind.Suppliers => Icons.Store,
        SearchKind.Products => Icons.Inventory,
        SearchKind.Invoices => Icons.ReceiptLong,
        SearchKind.Transactions => Icons.SwapVert,
        SearchKind.Quotes => Icons.RequestQuote,
        SearchKind.Trips => Icons.DirectionsCar,
        "scan" => Icons.DocumentScanner,
        "expense" => Icons.ShoppingBag,
        "revenue" => Icons.Payments,
        "invoice" => Icons.RequestQuote,
        "trip" => Icons.DirectionsCar,
        true => Icons.ArrowUp,
        false => Icons.ArrowDown,
        _ => null
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The avatar tint each quick action uses, the same as in the quick-add sheet.</summary>
public sealed class QuickActionTintConverter : IValueConverter
{
    public static readonly QuickActionTintConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        "expense" => 0,
        "revenue" => 4,
        "invoice" => 1,
        "trip" => 5,
        _ => -1
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Turns a change's tone into the hero's colour classes.</summary>
public static class HomeConverters
{
    public static readonly IValueConverter IsGood = new FuncValueConverter<DeltaTone, bool>(tone => tone == DeltaTone.Good);

    public static readonly IValueConverter IsNotGood = new FuncValueConverter<DeltaTone, bool>(tone => tone == DeltaTone.NotGood);
}

/// <summary>Search rows show initials for people and companies, and an icon tile for products and trips.</summary>
public sealed class SearchIconConverter : IValueConverter
{
    public static readonly SearchIconConverter Instance = new();

    public static readonly IValueConverter Tint = new FuncValueConverter<SearchHit?, int>(hit => hit?.Kind == SearchKind.Trips ? 5 : 2);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is SearchHit { ShowsIcon: true } hit ? HomeIconConverter.Instance.Convert(hit.Kind, targetType, parameter, culture) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
