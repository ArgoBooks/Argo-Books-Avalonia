using ArgoBooks.Mobile.UI.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>One bottom-bar tab: outlined icon at rest, filled icon in a soft pill when active.</summary>
public class NavItem : Button
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<NavItem, string?>(nameof(Label));

    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<NavItem, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<Geometry?> ActiveIconProperty =
        AvaloniaProperty.Register<NavItem, Geometry?>(nameof(ActiveIcon));

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<NavItem, bool>(nameof(IsActive));

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Geometry? ActiveIcon
    {
        get => GetValue(ActiveIconProperty);
        set => SetValue(ActiveIconProperty, value);
    }

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty)
            PseudoClasses.Set(":active", IsActive);
    }

    protected override void OnClick()
    {
        MobileApp.Haptic(HapticKind.Tick);
        base.OnClick();
    }
}

/// <summary>The raised round Scan button: a tap opens the scanner, a long press opens quick add.</summary>
public class CaptureButton : Button
{
    public static readonly StyledProperty<int> BadgeCountProperty =
        AvaloniaProperty.Register<CaptureButton, int>(nameof(BadgeCount));

    public static readonly StyledProperty<string> BadgeTextProperty =
        AvaloniaProperty.Register<CaptureButton, string>(nameof(BadgeText), string.Empty);

    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(450);
    private DispatcherTimer? _holdTimer;
    private bool _held;

    public event EventHandler? LongPressed;

    public int BadgeCount
    {
        get => GetValue(BadgeCountProperty);
        set => SetValue(BadgeCountProperty, value);
    }

    public string BadgeText
    {
        get => GetValue(BadgeTextProperty);
        private set => SetValue(BadgeTextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BadgeCountProperty)
        {
            BadgeText = BadgeCount > 99 ? "99+" : BadgeCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PseudoClasses.Set(":badged", BadgeCount > 0);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _held = false;
        _holdTimer?.Stop();
        _holdTimer = new DispatcherTimer { Interval = HoldTime };
        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer?.Stop();
            _held = true;
            MobileApp.Haptic(HapticKind.LongPress);
            LongPressed?.Invoke(this, EventArgs.Empty);
        };
        _holdTimer.Start();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _holdTimer?.Stop();
        base.OnPointerReleased(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _holdTimer?.Stop();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnClick()
    {
        // A press that already opened quick add must not also open the scanner when the finger lifts.
        if (_held)
        {
            _held = false;
            return;
        }
        MobileApp.Haptic(HapticKind.Press);
        base.OnClick();
    }
}

/// <summary>The extended floating action button ("Add expense"); it shrinks to its icon while the list scrolls down.</summary>
public class ExtendedFab : Button
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<ExtendedFab, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ExtendedFab, string?>(nameof(Text));

    public static readonly StyledProperty<bool> IsExtendedProperty =
        AvaloniaProperty.Register<ExtendedFab, bool>(nameof(IsExtended), true);

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsExtended
    {
        get => GetValue(IsExtendedProperty);
        set => SetValue(IsExtendedProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExtendedProperty)
            PseudoClasses.Set(":collapsed", !IsExtended);
    }

    protected override void OnClick()
    {
        MobileApp.Haptic(HapticKind.Press);
        base.OnClick();
    }
}

/// <summary>Lays out a text and a small icon so the icon follows the text and the text trims first when space runs out.</summary>
public class InlineIconPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<InlineIconPanel, double>(nameof(Spacing), 4);

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return default;
        var icon = Children.Count > 1 && Children[1].IsVisible ? Children[1] : null;
        var iconWidth = 0.0;
        var height = 0.0;
        if (icon is not null)
        {
            icon.Measure(availableSize);
            iconWidth = icon.DesiredSize.Width + Spacing;
            height = icon.DesiredSize.Height;
        }
        Children[0].Measure(new Size(Math.Max(0, availableSize.Width - iconWidth), availableSize.Height));
        return new Size(Children[0].DesiredSize.Width + iconWidth, Math.Max(height, Children[0].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;
        var icon = Children.Count > 1 && Children[1].IsVisible ? Children[1] : null;
        var iconWidth = icon is null ? 0 : icon.DesiredSize.Width + Spacing;
        var textWidth = Math.Min(Children[0].DesiredSize.Width, Math.Max(0, finalSize.Width - iconWidth));
        Children[0].Arrange(new Rect(0, 0, textWidth, finalSize.Height));
        icon?.Arrange(new Rect(textWidth + Spacing, (finalSize.Height - icon.DesiredSize.Height) / 2, icon.DesiredSize.Width, icon.DesiredSize.Height));
        return finalSize;
    }
}
