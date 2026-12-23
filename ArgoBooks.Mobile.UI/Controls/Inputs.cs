using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>Two to four mutually exclusive options on a soft track, with a sliding thumb ("All / Money in / Money out").</summary>
public class SegmentedControl : TemplatedControl
{
    public static readonly StyledProperty<IReadOnlyList<string>?> ItemsProperty =
        AvaloniaProperty.Register<SegmentedControl, IReadOnlyList<string>?>(nameof(Items));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<SegmentedControl, int>(nameof(SelectedIndex), 0, defaultBindingMode: BindingMode.TwoWay);

    private UniformGrid? _segments;
    private Border? _thumb;

    public IReadOnlyList<string>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _segments = e.NameScope.Find<UniformGrid>("PART_Segments");
        _thumb = e.NameScope.Find<Border>("PART_Thumb");
        if (_segments is not null)
            _segments.SizeChanged += (_, _) => PlaceThumb(animate: false);
        Rebuild();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty)
            Rebuild();
        else if (change.Property == SelectedIndexProperty)
        {
            UpdateSelection();
            PlaceThumb(animate: true);
        }
    }

    private void Rebuild()
    {
        if (_segments is null)
            return;
        _segments.Children.Clear();
        var items = Items ?? [];
        _segments.Columns = Math.Max(1, items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var label = new TextBlock
            {
                Text = items[i],
                Classes = { "callout" },
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var segment = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            segment.Bind(ThemeProperty, this.GetResourceObservable("PlainButton"));
            segment.Click += (_, _) =>
            {
                if (SelectedIndex != index)
                    MobileApp.Haptic(HapticKind.Tick);
                SelectedIndex = index;
            };
            _segments.Children.Add(segment);
        }
        UpdateSelection();
        PlaceThumb(animate: false);
    }

    private void UpdateSelection()
    {
        if (_segments is null)
            return;
        for (var i = 0; i < _segments.Children.Count; i++)
        {
            if (_segments.Children[i] is Button { Content: TextBlock label })
            {
                var selected = i == SelectedIndex;
                label.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Medium;
                label.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(selected ? "TextPrimaryBrush" : "TextSecondaryBrush"));
            }
        }
    }

    private void PlaceThumb(bool animate)
    {
        if (_segments is null || _thumb is null)
            return;
        var count = Math.Max(1, _segments.Children.Count);
        var width = _segments.Bounds.Width / count;
        _thumb.Width = Math.Max(0, width);
        _thumb.IsVisible = SelectedIndex >= 0 && SelectedIndex < count && width > 0;
        _thumb.Transitions = animate && Motion.Enabled
            ? [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = Motion.Standard }]
            : null;
        _thumb.RenderTransform = TransformOperations.Parse($"translateX({(width * Math.Max(0, SelectedIndex)).ToString(CultureInfo.InvariantCulture)}px)");
    }
}

/// <summary>The big amount display and calculator keypad; it never opens the phone's keyboard.</summary>
public class AmountPad : TemplatedControl
{
    public const decimal MaxValue = 9_999_999.99m;

    public static readonly StyledProperty<decimal> ValueProperty =
        AvaloniaProperty.Register<AmountPad, decimal>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<int> DecimalPlacesProperty =
        AvaloniaProperty.Register<AmountPad, int>(nameof(DecimalPlaces), 2);

    public static readonly StyledProperty<string> CurrencySymbolProperty =
        AvaloniaProperty.Register<AmountPad, string>(nameof(CurrencySymbol), "$");

    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<AmountPad, string?>(nameof(Caption));

    /// <summary>A unit after the number, such as "km" for a distance; set CurrencySymbol empty with it.</summary>
    public static readonly StyledProperty<string?> SuffixProperty =
        AvaloniaProperty.Register<AmountPad, string?>(nameof(Suffix));

    public static readonly StyledProperty<string> DisplayTextProperty =
        AvaloniaProperty.Register<AmountPad, string>(nameof(DisplayText), "0");

    public static readonly StyledProperty<bool> ShowKeypadProperty =
        AvaloniaProperty.Register<AmountPad, bool>(nameof(ShowKeypad), true);

    private string _typed = string.Empty;
    private bool _updatingValue;
    private Grid? _keys;
    private DispatcherTimer? _clearTimer;

    public decimal Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int DecimalPlaces
    {
        get => GetValue(DecimalPlacesProperty);
        set => SetValue(DecimalPlacesProperty, value);
    }

    public string CurrencySymbol
    {
        get => GetValue(CurrencySymbolProperty);
        set => SetValue(CurrencySymbolProperty, value);
    }

    public string? Suffix
    {
        get => GetValue(SuffixProperty);
        set => SetValue(SuffixProperty, value);
    }

    public string? Caption
    {
        get => GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    public string DisplayText
    {
        get => GetValue(DisplayTextProperty);
        private set => SetValue(DisplayTextProperty, value);
    }

    public bool ShowKeypad
    {
        get => GetValue(ShowKeypadProperty);
        set => SetValue(ShowKeypadProperty, value);
    }

    /// <summary>Types one key: "0" to "9", "." or "back".</summary>
    public void Press(string key)
    {
        var next = _typed;
        if (key == "back")
            next = next.Length > 0 ? next[..^1] : next;
        else if (key == ".")
        {
            if (DecimalPlaces == 0 || next.Contains('.'))
                return;
            next = (next.Length == 0 ? "0" : next) + ".";
        }
        else if (key.Length == 1 && char.IsDigit(key[0]))
        {
            var dot = next.IndexOf('.');
            if (dot >= 0 && next.Length - dot - 1 >= DecimalPlaces)
                return;
            next = next == "0" ? key : next + key;
        }
        if (decimal.TryParse(next.Length == 0 ? "0" : next.TrimEnd('.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value > MaxValue)
        {
            MobileApp.Haptic(HapticKind.Reject);
            return;
        }
        MobileApp.Haptic(HapticKind.Tick);
        _typed = next;
        Commit();
    }

    public void Clear()
    {
        _typed = string.Empty;
        Commit();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _keys = e.NameScope.Find<Grid>("PART_Keys");
        BuildKeys();
        UpdateDisplay();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty && !_updatingValue)
        {
            var whole = Value == decimal.Truncate(Value) || DecimalPlaces == 0;
            _typed = Value == 0 ? string.Empty : Value.ToString(whole ? "0" : "0." + new string('0', DecimalPlaces), CultureInfo.InvariantCulture);
            UpdateDisplay();
        }
        else if (change.Property == DecimalPlacesProperty)
            BuildKeys();
    }

    private void Commit()
    {
        _updatingValue = true;
        Value = decimal.TryParse(_typed.TrimEnd('.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0;
        _updatingValue = false;
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        if (_typed.Length == 0)
        {
            DisplayText = DecimalPlaces > 0 ? "0." + new string('0', DecimalPlaces) : "0";
            PseudoClasses.Set(":empty", true);
            return;
        }
        PseudoClasses.Set(":empty", false);
        var dot = _typed.IndexOf('.');
        var whole = dot < 0 ? _typed : _typed[..dot];
        var grouped = decimal.Parse(whole.Length == 0 ? "0" : whole, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.InvariantCulture);
        DisplayText = dot < 0 ? grouped : grouped + _typed[dot..];
    }

    private void BuildKeys()
    {
        if (_keys is null)
            return;
        _keys.Children.Clear();
        string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", DecimalPlaces > 0 ? "." : string.Empty, "0", "back"];
        for (var i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            if (key.Length == 0)
                continue;
            var button = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            button.Bind(ThemeProperty, this.GetResourceObservable("KeypadKey"));
            if (key == "back")
            {
                button.Content = new PathIcon { Data = Icons.Backspace, Width = 24, Height = 24 };
                button.AddHandler(PointerPressedEvent, (_, _) => StartClearTimer(), handledEventsToo: true);
                button.AddHandler(PointerReleasedEvent, (_, _) => _clearTimer?.Stop(), handledEventsToo: true);
            }
            else
            {
                button.Content = key == "." ? "." : key;
            }
            button.Click += (_, _) => Press(key);
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            _keys.Children.Add(button);
        }
    }

    private void StartClearTimer()
    {
        _clearTimer?.Stop();
        _clearTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _clearTimer.Tick += (_, _) =>
        {
            _clearTimer?.Stop();
            MobileApp.Haptic(HapticKind.LongPress);
            Clear();
        };
        _clearTimer.Start();
    }
}
