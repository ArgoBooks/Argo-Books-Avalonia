using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Styling;

namespace ArgoBooks.Mobile.UI;

public enum ThemePreference { System, Light, Dark }

/// <summary>How amounts and dates are shown: the company's currency, hide amounts, date order and the theme.</summary>
public sealed class DisplaySettings
{
    private const string HideAmountsKey = "display.hide_amounts";
    private const string ThemeKey = "display.theme";

    private IPreferences? _preferences;
    private CurrencyInfo _currency = CurrencyInfo.Default;
    private bool _hideAmounts;
    private bool _dayFirst = true;
    private ThemePreference _theme;

    public static DisplaySettings Current { get; } = new();

    /// <summary>Raised on the UI thread when anything here changes, so money and dates redraw.</summary>
    public event EventHandler? Changed;

    public CurrencyInfo Currency
    {
        get => _currency;
        set => Set(ref _currency, value);
    }

    public bool HideAmounts
    {
        get => _hideAmounts;
        set
        {
            if (Set(ref _hideAmounts, value))
                _preferences?.SetBool(HideAmountsKey, value);
        }
    }

    /// <summary>True for "21 Dec", false for "Dec 21", following the company's date format.</summary>
    public bool DayFirst
    {
        get => _dayFirst;
        set => Set(ref _dayFirst, value);
    }

    public ThemePreference Theme
    {
        get => _theme;
        set
        {
            if (!Set(ref _theme, value))
                return;
            _preferences?.SetInt(ThemeKey, (int)value);
            ApplyTheme();
        }
    }

    /// <summary>Takes the currency and date order from the company the phone shows.</summary>
    public void ApplyCompany(SnapCompany company)
    {
        Currency = CurrencyInfo.From(company.Currency);
        DayFirst = !company.DateFormat.StartsWith("MM", StringComparison.OrdinalIgnoreCase);
    }

    internal void Load(IPreferences preferences)
    {
        _preferences = preferences;
        _hideAmounts = preferences.GetBool(HideAmountsKey, false);
        _theme = (ThemePreference)Math.Clamp(preferences.GetInt(ThemeKey, 0), 0, 2);
    }

    internal void ApplyTheme()
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = _theme switch
            {
                ThemePreference.Light => ThemeVariant.Light,
                ThemePreference.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }
    }

    private bool Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
