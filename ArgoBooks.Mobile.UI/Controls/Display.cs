using System.Windows.Input;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Controls;

public enum PillKind { Neutral, Success, Info, Warning, Critical, Partial }

/// <summary>A small coloured status label ("Overdue", "Paid", "Waiting to send"), with an optional icon or spinner.</summary>
public class StatusPill : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<StatusPill, string?>(nameof(Text));

    public static readonly StyledProperty<PillKind> KindProperty =
        AvaloniaProperty.Register<StatusPill, PillKind>(nameof(Kind));

    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<StatusPill, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<bool> IsBusyProperty =
        AvaloniaProperty.Register<StatusPill, bool>(nameof(IsBusy));

    /// <summary>Sets the words, colour and icon from a pending item's state, using the engine's StatusLabel.</summary>
    public static readonly StyledProperty<PendingItem?> PendingProperty =
        AvaloniaProperty.Register<StatusPill, PendingItem?>(nameof(Pending));

    public StatusPill()
    {
        UpdateKind();
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public PillKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsBusy
    {
        get => GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public PendingItem? Pending
    {
        get => GetValue(PendingProperty);
        set => SetValue(PendingProperty, value);
    }

    /// <summary>The pill colour, icon and spinner for each pending state (research/06 3.5).</summary>
    public static (PillKind Kind, Geometry? Icon, bool Busy) StyleFor(PendingState state) => state switch
    {
        PendingState.Draft => (PillKind.Neutral, null, false),
        PendingState.Ready => (PillKind.Warning, Icons.Schedule, false),
        PendingState.Sending => (PillKind.Info, null, true),
        PendingState.Sent => (PillKind.Info, null, false),
        PendingState.Booked => (PillKind.Success, Icons.Check, false),
        _ => (PillKind.Warning, Icons.WarningOutline, false)
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
            UpdateKind();
        else if (change.Property == IconProperty)
            PseudoClasses.Set(":has-icon", Icon is not null);
        else if (change.Property == IsBusyProperty)
            PseudoClasses.Set(":busy", IsBusy);
        else if (change.Property == PendingProperty && Pending is { } item)
        {
            var (kind, icon, busy) = StyleFor(item.State);
            Text = item.StatusLabel;
            Kind = kind;
            Icon = icon;
            IsBusy = busy;
        }
    }

    private void UpdateKind()
    {
        PseudoClasses.Set(":neutral", Kind == PillKind.Neutral);
        PseudoClasses.Set(":success", Kind == PillKind.Success);
        PseudoClasses.Set(":info", Kind == PillKind.Info);
        PseudoClasses.Set(":warning", Kind == PillKind.Warning);
        PseudoClasses.Set(":critical", Kind == PillKind.Critical);
        PseudoClasses.Set(":partial", Kind == PillKind.Partial);
    }
}

/// <summary>A round initials avatar whose tint comes from the name, so a customer has the same colour everywhere.</summary>
public class Avatar : TemplatedControl
{
    public static readonly StyledProperty<string?> DisplayNameProperty =
        AvaloniaProperty.Register<Avatar, string?>(nameof(DisplayName));

    public static readonly StyledProperty<string?> InitialsProperty =
        AvaloniaProperty.Register<Avatar, string?>(nameof(Initials));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<Avatar, double>(nameof(Size), 40);

    /// <summary>0 to 5 picks a tint; -1 picks one from the name.</summary>
    public static readonly StyledProperty<int> TintProperty =
        AvaloniaProperty.Register<Avatar, int>(nameof(Tint), -1);

    public static readonly StyledProperty<string> ShownTextProperty =
        AvaloniaProperty.Register<Avatar, string>(nameof(ShownText), "?");

    public Avatar()
    {
        ApplySize();
        ApplyTint();
    }

    public string? DisplayName
    {
        get => GetValue(DisplayNameProperty);
        set => SetValue(DisplayNameProperty, value);
    }

    public string? Initials
    {
        get => GetValue(InitialsProperty);
        set => SetValue(InitialsProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public int Tint
    {
        get => GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    public string ShownText
    {
        get => GetValue(ShownTextProperty);
        private set => SetValue(ShownTextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SizeProperty)
            ApplySize();
        else if (change.Property == DisplayNameProperty || change.Property == InitialsProperty || change.Property == TintProperty)
        {
            ShownText = Initials ?? Names.Initials(DisplayName);
            ApplyTint();
        }
    }

    private void ApplySize()
    {
        Width = Size;
        Height = Size;
        CornerRadius = new CornerRadius(Size / 2);
        FontSize = Math.Round(Size * 0.38);
    }

    private void ApplyTint()
    {
        var tint = Tint >= 0 ? Tint % 6 : Names.TintIndex(DisplayName ?? Initials);
        for (var i = 0; i < 6; i++)
            PseudoClasses.Set(":tint" + i, i == tint);
    }
}

/// <summary>A rounded square with an icon, used where a row has no person or company to show.</summary>
public class IconTile : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<IconTile, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<IconTile, double>(nameof(Size), 40);

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<IconTile, double>(nameof(IconSize), 20);

    /// <summary>0 to 5 picks an identity tint; -1 uses the brand blue.</summary>
    public static readonly StyledProperty<int> TintProperty =
        AvaloniaProperty.Register<IconTile, int>(nameof(Tint), -1);

    public static readonly StyledProperty<bool> IsRoundProperty =
        AvaloniaProperty.Register<IconTile, bool>(nameof(IsRound));

    public IconTile()
    {
        ApplySize();
        ApplyTint();
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double IconSize
    {
        get => GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public int Tint
    {
        get => GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    public bool IsRound
    {
        get => GetValue(IsRoundProperty);
        set => SetValue(IsRoundProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SizeProperty || change.Property == IsRoundProperty)
            ApplySize();
        else if (change.Property == TintProperty)
            ApplyTint();
    }

    private void ApplySize()
    {
        Width = Size;
        Height = Size;
        CornerRadius = new CornerRadius(IsRound ? Size / 2 : Math.Round(Size * 0.3));
    }

    private void ApplyTint()
    {
        PseudoClasses.Set(":brand", Tint < 0);
        for (var i = 0; i < 6; i++)
            PseudoClasses.Set(":tint" + i, Tint >= 0 && Tint % 6 == i);
    }
}

/// <summary>An amount in the company's currency that follows "hide amounts"; money in shows "+" and green when Format is Signed.</summary>
public class MoneyText : TextBlock
{
    public static readonly StyledProperty<decimal?> AmountProperty =
        AvaloniaProperty.Register<MoneyText, decimal?>(nameof(Amount));

    public static readonly StyledProperty<MoneyStyle> FormatProperty =
        AvaloniaProperty.Register<MoneyText, MoneyStyle>(nameof(Format));

    public static readonly StyledProperty<MoneyDirection> DirectionProperty =
        AvaloniaProperty.Register<MoneyText, MoneyDirection>(nameof(Direction));

    public static readonly StyledProperty<CurrencyInfo?> CurrencyProperty =
        AvaloniaProperty.Register<MoneyText, CurrencyInfo?>(nameof(Currency));

    /// <summary>False shows the amount even while "hide amounts" is on, such as on a form the user is filling in.</summary>
    public static readonly StyledProperty<bool> IsPrivateProperty =
        AvaloniaProperty.Register<MoneyText, bool>(nameof(IsPrivate), true);

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public decimal? Amount
    {
        get => GetValue(AmountProperty);
        set => SetValue(AmountProperty, value);
    }

    public MoneyStyle Format
    {
        get => GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public MoneyDirection Direction
    {
        get => GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
    }

    public CurrencyInfo? Currency
    {
        get => GetValue(CurrencyProperty);
        set => SetValue(CurrencyProperty, value);
    }

    public bool IsPrivate
    {
        get => GetValue(IsPrivateProperty);
        set => SetValue(IsPrivateProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AmountProperty || change.Property == FormatProperty || change.Property == DirectionProperty
            || change.Property == CurrencyProperty || change.Property == IsPrivateProperty)
            Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DisplaySettings.Current.Changed += OnDisplayChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DisplaySettings.Current.Changed -= OnDisplayChanged;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    private void Refresh()
    {
        Classes.Set("money-in", Format == MoneyStyle.Signed && Direction == MoneyDirection.In && Amount > 0);
        Classes.Set("tnum", Format != MoneyStyle.Headline);
        if (Amount is not { } amount)
        {
            Text = string.Empty;
            return;
        }
        Text = IsPrivate && DisplaySettings.Current.HideAmounts
            ? Money.HiddenText
            : Money.Format(amount, Format, Direction, Currency);
    }
}

/// <summary>A card or section heading with an optional "See all" action.</summary>
public class SectionHeader : TemplatedControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SectionHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<SectionHeader, string?>(nameof(ActionText));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<SectionHeader, ICommand?>(nameof(Command));

    public static readonly StyledProperty<object?> CommandParameterProperty =
        AvaloniaProperty.Register<SectionHeader, object?>(nameof(CommandParameter));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }
}

/// <summary>A list's date heading ("Today", "Mon 21 Dec") with the day's total on the right.</summary>
public class DateHeader : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<DateHeader, string?>(nameof(Text));

    public static readonly StyledProperty<string?> TrailingTextProperty =
        AvaloniaProperty.Register<DateHeader, string?>(nameof(TrailingText));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? TrailingText
    {
        get => GetValue(TrailingTextProperty);
        set => SetValue(TrailingTextProperty, value);
    }
}

/// <summary>What a screen shows when it has nothing yet: an icon, a title, one line of help and one action.</summary>
public class EmptyState : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<EmptyState, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Message));

    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(ActionText));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<EmptyState, ICommand?>(nameof(Command));

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }
}

/// <summary>A one-line notice across the top of a screen ("Your computer last sent updates on Mon 21 Dec."), with an optional action and close.</summary>
public class Banner : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Banner, string?>(nameof(Text));

    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<Banner, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<PillKind> KindProperty =
        AvaloniaProperty.Register<Banner, PillKind>(nameof(Kind), PillKind.Warning);

    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<Banner, string?>(nameof(ActionText));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<Banner, ICommand?>(nameof(Command));

    public static readonly StyledProperty<bool> CanDismissProperty =
        AvaloniaProperty.Register<Banner, bool>(nameof(CanDismiss));

    private TextBlock? _text;
    private Button? _action;

    public Banner()
    {
        UpdateKind();
    }

    public event EventHandler? Dismissed;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public PillKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public bool CanDismiss
    {
        get => GetValue(CanDismissProperty);
        set => SetValue(CanDismissProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _text = e.NameScope.Find<TextBlock>("PART_Text");
        _action = e.NameScope.Find<Button>("PART_Action");
        if (e.NameScope.Find<Button>("PART_Dismiss") is { } dismiss)
            dismiss.Click += (_, _) =>
            {
                IsVisible = false;
                Dismissed?.Invoke(this, EventArgs.Empty);
            };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
            UpdateKind();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        PseudoClasses.Set(":stacked", NeedsOwnActionLine(availableSize.Width));
        return base.MeasureOverride(availableSize);
    }

    // Decided from the side-by-side width alone, so the layout never flips back and forth.
    private bool NeedsOwnActionLine(double width)
    {
        if (string.IsNullOrEmpty(ActionText) || string.IsNullOrEmpty(Text) || _text is null || _action is null || !double.IsFinite(width))
            return false;
        _action.Measure(Size.Infinity);
        var textWidth = width - 16 - (Icon is null ? 0 : 30) - 8 - _action.DesiredSize.Width - (CanDismiss ? 40 : 0);
        if (textWidth <= 0)
            return true;
        using var layout = new TextLayout(Text, new Typeface(_text.FontFamily, _text.FontStyle, _text.FontWeight), _text.FontSize, null,
            TextAlignment.Left, TextWrapping.Wrap, maxWidth: textWidth, lineHeight: _text.LineHeight);
        return layout.TextLines.Count > 2;
    }

    private void UpdateKind()
    {
        PseudoClasses.Set(":warning", Kind == PillKind.Warning);
        PseudoClasses.Set(":info", Kind is PillKind.Info or PillKind.Neutral);
        PseudoClasses.Set(":critical", Kind == PillKind.Critical);
        PseudoClasses.Set(":success", Kind == PillKind.Success);
    }
}

public enum SyncChipState { UpToDate, Updating, Offline, Stale, Waiting, Disconnected, NeedsUpdate, OlderCopy }

/// <summary>"9:41" beside the title; turns into an amber pill when offline, more than a day old, disconnected, out of date or showing a choice of copies. Tap refreshes.</summary>
public class SyncChip : Button
{
    public static readonly StyledProperty<SyncChipState> StateProperty =
        AvaloniaProperty.Register<SyncChip, SyncChipState>(nameof(State));

    public static readonly StyledProperty<DateTimeOffset?> UpdatedAtProperty =
        AvaloniaProperty.Register<SyncChip, DateTimeOffset?>(nameof(UpdatedAt));

    /// <summary>Sets State and UpdatedAt from the engine's status in one binding.</summary>
    public static readonly StyledProperty<SyncStatus?> StatusProperty =
        AvaloniaProperty.Register<SyncChip, SyncStatus?>(nameof(Status));

    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<SyncChip, string>(nameof(Text), string.Empty);

    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<SyncChip, Geometry?>(nameof(Icon));

    private DispatcherTimer? _timer;

    public SyncChip()
    {
        Refresh();
    }

    public SyncChipState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public DateTimeOffset? UpdatedAt
    {
        get => GetValue(UpdatedAtProperty);
        set => SetValue(UpdatedAtProperty, value);
    }

    public SyncStatus? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        private set => SetValue(TextProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        private set => SetValue(IconProperty, value);
    }

    /// <summary>The chip state for an engine status at a moment.</summary>
    public static SyncChipState StateFor(SyncStatus status, DateTime nowUtc)
    {
        // Refreshing again can't fix these three, so they win over every passing state.
        if (status.Revoked || status.NeedsPairing)
            return SyncChipState.Disconnected;
        if (status.AppNeedsUpdate)
            return SyncChipState.NeedsUpdate;
        if (status.WaitingForFirstSync)
            return SyncChipState.Waiting;
        if (status.Refreshing)
            return SyncChipState.Updating;
        if (!status.Online)
            return SyncChipState.Offline;
        if (status.OlderCopy)
            return SyncChipState.OlderCopy;
        return status.Stale || status.IsStaleAt(nowUtc) ? SyncChipState.Stale : SyncChipState.UpToDate;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StatusProperty && Status is { } status)
        {
            UpdatedAt = status.BooksUpdatedAt is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null;
            State = StateFor(status, MobileApp.Clock.Now.UtcDateTime);
        }
        else if (change.Property == StateProperty || change.Property == UpdatedAtProperty)
        {
            Refresh();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer?.Stop();
        _timer = null;
    }

    private void Refresh()
    {
        // The chip sits beside the tab title, so its words stay short enough to leave the title whole on a narrow phone.
        var updated = UpdatedAt is { } at ? RelativeTime.Since(at) : null;
        (Text, Icon) = State switch
        {
            SyncChipState.Updating => ("Updating".Translate(), (Geometry?)null),
            SyncChipState.Offline => ("Offline".Translate(), Icons.CloudOff),
            SyncChipState.Stale => (updated ?? "Not updated".Translate(), Icons.Schedule),
            SyncChipState.Waiting => ("Waiting".Translate(), Icons.Schedule),
            SyncChipState.Disconnected => ("Unpaired".Translate(), Icons.Link),
            SyncChipState.NeedsUpdate => ("Update app".Translate(), Icons.Smartphone),
            SyncChipState.OlderCopy => ("Older copy".Translate(), Icons.History),
            _ => (updated ?? "Up to date".Translate(), Icons.CloudDone)
        };
        PseudoClasses.Set(":updating", State == SyncChipState.Updating);
        PseudoClasses.Set(":alert", State is SyncChipState.Offline or SyncChipState.Stale or SyncChipState.Disconnected
            or SyncChipState.NeedsUpdate or SyncChipState.OlderCopy);
    }
}

/// <summary>A card for list rows: they run edge to edge, with row dividers between them, and are clipped to its rounded corners.</summary>
public class ListCard : ContentControl
{
}

/// <summary>A small turning arc for work in progress.</summary>
public class Spinner : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Spinner>();

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<Spinner, double>(nameof(StrokeThickness), 2);

    static Spinner()
    {
        AffectsRender<Spinner>(ForegroundProperty, StrokeThicknessProperty);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0 || Foreground is null)
            return;
        var radius = (size - StrokeThickness) / 2 - size * 0.06;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var start = new Point(center.X + radius, center.Y);
        var end = new Point(center.X + radius * Math.Cos(Math.PI * 1.5), center.Y + radius * Math.Sin(Math.PI * 1.5));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(start, false);
            g.ArcTo(end, new Size(radius, radius), 0, true, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Foreground, StrokeThickness, lineCap: PenLineCap.Round), geometry);
    }
}

/// <summary>A grey placeholder shape shown while the first copy of the books loads; it pulses gently.</summary>
public class SkeletonBlock : Control
{
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<SkeletonBlock, CornerRadius>(nameof(CornerRadius), new CornerRadius(6));

    static SkeletonBlock()
    {
        AffectsRender<SkeletonBlock>(CornerRadiusProperty);
    }

    public SkeletonBlock()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(ThemeBrushes.Get(this, "FillSubtleBrush"), null, new RoundedRect(new Rect(Bounds.Size), CornerRadius));
    }
}

/// <summary>A placeholder list row: avatar, two lines and an amount.</summary>
public class SkeletonRow : Control
{
    public SkeletonRow()
    {
        Height = 64;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var fill = ThemeBrushes.Get(this, "FillSubtleBrush");
        var w = Bounds.Width;
        context.DrawEllipse(fill, null, new Point(16 + 20, 32), 20, 20);
        var textLeft = 16 + 40 + 12;
        var amountWidth = 64;
        var textWidth = Math.Max(40, w - textLeft - 16 - amountWidth - 24);
        context.DrawRectangle(fill, null, new RoundedRect(new Rect(textLeft, 18, textWidth * 0.7, 12), 6));
        context.DrawRectangle(fill, null, new RoundedRect(new Rect(textLeft, 38, textWidth * 0.45, 10), 5));
        context.DrawRectangle(fill, null, new RoundedRect(new Rect(w - 16 - amountWidth, 18, amountWidth, 12), 6));
    }
}
