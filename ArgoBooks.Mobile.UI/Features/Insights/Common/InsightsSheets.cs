using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>The number pad for a distance, with one decimal place as the computer keeps it; closes with the distance.</summary>
public sealed class DistanceSheet : StackPanel
{
    public DistanceSheet(decimal value, string? unit)
    {
        Spacing = 8;
        var pad = new AmountPad
        {
            DecimalPlaces = 1,
            CurrencySymbol = string.Empty,
            Suffix = InsightsFormat.UnitShort(unit),
            Caption = InsightsFormat.IsMiles(unit) ? "Distance in miles".Translate() : "Distance in kilometres".Translate(),
            Value = value,
            Margin = new Thickness(-8, 0)
        };
        var done = new Button { Content = "Done".Translate(), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0) };
        done.Bind(ThemeProperty, this.GetResourceObservable("PrimaryButton"));
        done.Click += (_, _) => MobileApp.Sheets.Close(pad.Value);
        Children.Add(pad);
        Children.Add(done);
    }

    public static async Task<decimal?> PickAsync(decimal value, string? unit)
    {
        if (!MobileApp.HasRoot)
            return null;
        var picked = await MobileApp.Sheets.ShowAsync(new DistanceSheet(value, unit), new SheetOptions { Title = "Distance".Translate() });
        return picked is decimal distance ? distance : null;
    }
}

/// <summary>The period every insights screen remembers, so moving between reports keeps the same one.</summary>
internal static class PeriodMemory
{
    private const string Key = "insights.period";

    public static string Load(string fallback = SnapPeriodKeys.ThisYear) =>
        MobileApp.HasPlatform && MobileApp.Preferences.GetString(Key) is { Length: > 0 } saved ? saved : fallback;

    public static void Save(string period)
    {
        if (MobileApp.HasPlatform)
            MobileApp.Preferences.SetString(Key, period);
    }
}
