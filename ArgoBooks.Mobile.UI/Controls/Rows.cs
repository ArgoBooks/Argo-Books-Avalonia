using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Controls;

public enum DeltaTone { Neutral, Good, NotGood }

/// <summary>The standard list row: avatar or icon tile, title and subtitle, then an amount with a status pill or date.</summary>
public class ListRow : Button
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(Title));

    public static readonly StyledProperty<string?> SubtitleProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(Subtitle));

    /// <summary>The name the avatar's initials and tint come from; the title when left empty.</summary>
    public static readonly StyledProperty<string?> LeadingNameProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(LeadingName));

    /// <summary>Shows an icon tile instead of an avatar.</summary>
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<ListRow, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<int> IconTintProperty =
        AvaloniaProperty.Register<ListRow, int>(nameof(IconTint), -1);

    public static readonly StyledProperty<bool> ShowLeadingProperty =
        AvaloniaProperty.Register<ListRow, bool>(nameof(ShowLeading), true);

    public static readonly StyledProperty<decimal?> AmountProperty =
        AvaloniaProperty.Register<ListRow, decimal?>(nameof(Amount));

    public static readonly StyledProperty<MoneyDirection> DirectionProperty =
        AvaloniaProperty.Register<ListRow, MoneyDirection>(nameof(Direction));

    /// <summary>A trailing value that is not money, such as "12 km" or "3 items".</summary>
    public static readonly StyledProperty<string?> ValueTextProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(ValueText));

    /// <summary>The small grey line under the amount, such as a date.</summary>
    public static readonly StyledProperty<string?> MetaProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(Meta));

    public static readonly StyledProperty<string?> PillTextProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(PillText));

    public static readonly StyledProperty<PillKind> PillKindProperty =
        AvaloniaProperty.Register<ListRow, PillKind>(nameof(PillKind));

    public static readonly StyledProperty<Geometry?> PillIconProperty =
        AvaloniaProperty.Register<ListRow, Geometry?>(nameof(PillIcon));

    public static readonly StyledProperty<bool> PillBusyProperty =
        AvaloniaProperty.Register<ListRow, bool>(nameof(PillBusy));

    /// <summary>Shows a phone-made item's state pill in the short list words (Waiting, Added); StatusPill keeps the long ones.</summary>
    public static readonly StyledProperty<PendingItem?> PendingProperty =
        AvaloniaProperty.Register<ListRow, PendingItem?>(nameof(Pending));

    public static readonly StyledProperty<bool> HasReceiptProperty =
        AvaloniaProperty.Register<ListRow, bool>(nameof(HasReceipt));

    public static readonly StyledProperty<bool> ShowChevronProperty =
        AvaloniaProperty.Register<ListRow, bool>(nameof(ShowChevron));

    public static readonly StyledProperty<object?> TrailingContentProperty =
        AvaloniaProperty.Register<ListRow, object?>(nameof(TrailingContent));

    public static readonly StyledProperty<string?> AvatarNameProperty =
        AvaloniaProperty.Register<ListRow, string?>(nameof(AvatarName));

    public string? AvatarName
    {
        get => GetValue(AvatarNameProperty);
        private set => SetValue(AvatarNameProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Subtitle
    {
        get => GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public string? LeadingName
    {
        get => GetValue(LeadingNameProperty);
        set => SetValue(LeadingNameProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public int IconTint
    {
        get => GetValue(IconTintProperty);
        set => SetValue(IconTintProperty, value);
    }

    public bool ShowLeading
    {
        get => GetValue(ShowLeadingProperty);
        set => SetValue(ShowLeadingProperty, value);
    }

    public decimal? Amount
    {
        get => GetValue(AmountProperty);
        set => SetValue(AmountProperty, value);
    }

    public MoneyDirection Direction
    {
        get => GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
    }

    public string? ValueText
    {
        get => GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public string? Meta
    {
        get => GetValue(MetaProperty);
        set => SetValue(MetaProperty, value);
    }

    public string? PillText
    {
        get => GetValue(PillTextProperty);
        set => SetValue(PillTextProperty, value);
    }

    public PillKind PillKind
    {
        get => GetValue(PillKindProperty);
        set => SetValue(PillKindProperty, value);
    }

    public Geometry? PillIcon
    {
        get => GetValue(PillIconProperty);
        set => SetValue(PillIconProperty, value);
    }

    public bool PillBusy
    {
        get => GetValue(PillBusyProperty);
        set => SetValue(PillBusyProperty, value);
    }

    public PendingItem? Pending
    {
        get => GetValue(PendingProperty);
        set => SetValue(PendingProperty, value);
    }

    public bool HasReceipt
    {
        get => GetValue(HasReceiptProperty);
        set => SetValue(HasReceiptProperty, value);
    }

    public bool ShowChevron
    {
        get => GetValue(ShowChevronProperty);
        set => SetValue(ShowChevronProperty, value);
    }

    public object? TrailingContent
    {
        get => GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PendingProperty && Pending is { } item)
        {
            var (kind, icon, busy) = StatusPill.StyleFor(item.State);
            PillText = PendingText.Short(item);
            PillKind = kind;
            PillIcon = icon;
            PillBusy = busy;
        }
        else if (change.Property == IconProperty || change.Property == ShowLeadingProperty)
        {
            PseudoClasses.Set(":icon", Icon is not null);
        }
        if (change.Property == TitleProperty || change.Property == LeadingNameProperty)
            AvatarName = LeadingName ?? Title;
    }
}

/// <summary>A KPI tile: label, headline amount, change against last period and a sparkline. Tap opens the detail.</summary>
public class KpiTile : Button
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<KpiTile, string?>(nameof(Label));

    public static readonly StyledProperty<decimal?> AmountProperty =
        AvaloniaProperty.Register<KpiTile, decimal?>(nameof(Amount));

    /// <summary>A value that is not money, such as "39%"; used when Amount is empty.</summary>
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<KpiTile, string?>(nameof(Value));

    public static readonly StyledProperty<string?> DeltaTextProperty =
        AvaloniaProperty.Register<KpiTile, string?>(nameof(DeltaText));

    public static readonly StyledProperty<DeltaTone> DeltaToneProperty =
        AvaloniaProperty.Register<KpiTile, DeltaTone>(nameof(DeltaTone));

    /// <summary>True for an up arrow, false for down, null for none.</summary>
    public static readonly StyledProperty<bool?> DeltaUpProperty =
        AvaloniaProperty.Register<KpiTile, bool?>(nameof(DeltaUp));

    public static readonly StyledProperty<IReadOnlyList<double>?> TrendProperty =
        AvaloniaProperty.Register<KpiTile, IReadOnlyList<double>?>(nameof(Trend));

    /// <summary>The series colour for the sparkline's end dot, such as ChartMoneyInBrush.</summary>
    public static readonly StyledProperty<IBrush?> TrendBrushProperty =
        AvaloniaProperty.Register<KpiTile, IBrush?>(nameof(TrendBrush));

    public static readonly StyledProperty<string?> PillTextProperty =
        AvaloniaProperty.Register<KpiTile, string?>(nameof(PillText));

    public static readonly StyledProperty<PillKind> PillKindProperty =
        AvaloniaProperty.Register<KpiTile, PillKind>(nameof(PillKind), PillKind.Warning);

    public static readonly StyledProperty<Geometry?> DeltaIconProperty =
        AvaloniaProperty.Register<KpiTile, Geometry?>(nameof(DeltaIcon));

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public decimal? Amount
    {
        get => GetValue(AmountProperty);
        set => SetValue(AmountProperty, value);
    }

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string? DeltaText
    {
        get => GetValue(DeltaTextProperty);
        set => SetValue(DeltaTextProperty, value);
    }

    public DeltaTone DeltaTone
    {
        get => GetValue(DeltaToneProperty);
        set => SetValue(DeltaToneProperty, value);
    }

    public bool? DeltaUp
    {
        get => GetValue(DeltaUpProperty);
        set => SetValue(DeltaUpProperty, value);
    }

    public IReadOnlyList<double>? Trend
    {
        get => GetValue(TrendProperty);
        set => SetValue(TrendProperty, value);
    }

    public IBrush? TrendBrush
    {
        get => GetValue(TrendBrushProperty);
        set => SetValue(TrendBrushProperty, value);
    }

    public string? PillText
    {
        get => GetValue(PillTextProperty);
        set => SetValue(PillTextProperty, value);
    }

    public PillKind PillKind
    {
        get => GetValue(PillKindProperty);
        set => SetValue(PillKindProperty, value);
    }

    public Geometry? DeltaIcon
    {
        get => GetValue(DeltaIconProperty);
        private set => SetValue(DeltaIconProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DeltaUpProperty)
            DeltaIcon = DeltaUp switch { true => Icons.ArrowUp, false => Icons.ArrowDown, _ => null };
        else if (change.Property == DeltaToneProperty)
        {
            PseudoClasses.Set(":good", DeltaTone == DeltaTone.Good);
            PseudoClasses.Set(":notgood", DeltaTone == DeltaTone.NotGood);
        }
        else if (change.Property == AmountProperty)
            PseudoClasses.Set(":money", Amount is not null);
    }
}

/// <summary>A labelled form field: label above, the input, then help text or a message under it.</summary>
public class FormField : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<FormField, string?>(nameof(Label));

    public static readonly StyledProperty<string?> HelperTextProperty =
        AvaloniaProperty.Register<FormField, string?>(nameof(HelperText));

    /// <summary>What to fix, in plain words ("Add an amount to save"); shown in red with an icon.</summary>
    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<FormField, string?>(nameof(Message));

    public static readonly StyledProperty<bool> IsRequiredProperty =
        AvaloniaProperty.Register<FormField, bool>(nameof(IsRequired));

    public static readonly DirectProperty<FormField, string?> ShownLabelProperty =
        AvaloniaProperty.RegisterDirect<FormField, string?>(nameof(ShownLabel), f => f.ShownLabel);

    private string? _shownLabel;

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? HelperText
    {
        get => GetValue(HelperTextProperty);
        set => SetValue(HelperTextProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    /// <summary>Puts a * after the label, for a field the form can't be saved without.</summary>
    public bool IsRequired
    {
        get => GetValue(IsRequiredProperty);
        set => SetValue(IsRequiredProperty, value);
    }

    /// <summary>The label as the field shows it, with the * when the field is required.</summary>
    public string? ShownLabel
    {
        get => _shownLabel;
        private set => SetAndRaise(ShownLabelProperty, ref _shownLabel, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty || change.Property == IsRequiredProperty)
            ShownLabel = IsRequired && !string.IsNullOrEmpty(Label) ? Label + Features.Capture.Strings.RequiredMark : Label;
        else if (change.Property == MessageProperty)
            PseudoClasses.Set(":invalid", !string.IsNullOrEmpty(Message));
        else if (change.Property == HelperTextProperty)
            PseudoClasses.Set(":helper", !string.IsNullOrEmpty(HelperText));
    }
}

/// <summary>A button that looks like a field, for choosing a date, category or customer from a sheet.</summary>
public class PickerField : Button
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<PickerField, string?>(nameof(Text));

    public static readonly StyledProperty<string?> PlaceholderProperty =
        AvaloniaProperty.Register<PickerField, string?>(nameof(Placeholder));

    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<PickerField, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<bool> IsInvalidProperty =
        AvaloniaProperty.Register<PickerField, bool>(nameof(IsInvalid));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsInvalid
    {
        get => GetValue(IsInvalidProperty);
        set => SetValue(IsInvalidProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
            PseudoClasses.Set(":empty", string.IsNullOrEmpty(Text));
        else if (change.Property == IconProperty)
            PseudoClasses.Set(":has-icon", Icon is not null);
        else if (change.Property == IsInvalidProperty)
            PseudoClasses.Set(":invalid", IsInvalid);
    }

    public PickerField()
    {
        PseudoClasses.Set(":empty", true);
    }
}
