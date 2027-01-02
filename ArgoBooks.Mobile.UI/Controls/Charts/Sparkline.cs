using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Controls.Charts;

/// <summary>A small trend line in a muted colour, ending in a dot in the series colour.</summary>
public class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));

    /// <summary>The end dot's colour; the line stays muted so the tile's number leads.</summary>
    public static readonly StyledProperty<IBrush?> DotBrushProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(DotBrush));

    static Sparkline()
    {
        AffectsRender<Sparkline>(ValuesProperty, DotBrushProperty);
    }

    public Sparkline()
    {
        Height = 32;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? DotBrush
    {
        get => GetValue(DotBrushProperty);
        set => SetValue(DotBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var values = Values;
        if (values is null || values.Count < 2 || Bounds.Width <= 12 || Bounds.Height <= 12)
            return;
        const double pad = 6;
        var min = values.Min();
        var max = values.Max();
        var range = max - min;
        var width = Bounds.Width - pad * 2;
        var height = Bounds.Height - pad * 2;
        Point At(int i) => new(
            pad + width * i / (values.Count - 1),
            pad + (range <= 0 ? height / 2 : height - (values[i] - min) / range * height));

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(At(0), false);
            for (var i = 1; i < values.Count; i++)
                g.LineTo(At(i));
            g.EndFigure(false);
        }
        var muted = ThemeBrushes.Get(this, "ChartMutedBrush");
        context.DrawGeometry(null, new Pen(muted, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);

        var end = At(values.Count - 1);
        context.DrawEllipse(ThemeBrushes.Get(this, "SurfaceBrush"), null, end, 5, 5);
        context.DrawEllipse(DotBrush ?? ThemeBrushes.Get(this, "ChartProfitBrush"), null, end, 3, 3);
    }
}

/// <summary>A thin horizontal meter: a soft track with a filled share.</summary>
public class MeterBar : Control
{
    public static readonly StyledProperty<double> FractionProperty =
        AvaloniaProperty.Register<MeterBar, double>(nameof(Fraction));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<MeterBar, IBrush?>(nameof(Fill));

    static MeterBar()
    {
        AffectsRender<MeterBar>(FractionProperty, FillProperty);
    }

    public MeterBar()
    {
        Height = 6;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var h = Bounds.Height;
        var radius = h / 2;
        context.DrawRectangle(ThemeBrushes.Get(this, "FillSubtleBrush"), null, new RoundedRect(new Rect(Bounds.Size), radius));
        var fraction = Math.Clamp(Fraction, 0, 1);
        if (fraction <= 0)
            return;
        var width = Math.Max(h, Bounds.Width * fraction);
        context.DrawRectangle(Fill ?? ThemeBrushes.Get(this, "ChartProfitBrush"), null, new RoundedRect(new Rect(0, 0, width, h), radius));
    }
}

/// <summary>One line of a meter list: name, an optional pill and the amount, the meter, then the share ("32% of spending").</summary>
public class MeterRow : Avalonia.Controls.Primitives.TemplatedControl
{
    public static readonly StyledProperty<string?> PillTextProperty =
        AvaloniaProperty.Register<MeterRow, string?>(nameof(PillText));

    public static readonly StyledProperty<PillKind> PillKindProperty =
        AvaloniaProperty.Register<MeterRow, PillKind>(nameof(PillKind), PillKind.Critical);

    /// <summary>A token brush key for the bar, such as Aging3Brush, looked up again when the theme changes.</summary>
    public static readonly StyledProperty<string?> FillKeyProperty =
        AvaloniaProperty.Register<MeterRow, string?>(nameof(FillKey));

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<MeterRow, string?>(nameof(Label));

    public static readonly StyledProperty<decimal?> AmountProperty =
        AvaloniaProperty.Register<MeterRow, decimal?>(nameof(Amount));

    public static readonly StyledProperty<double> FractionProperty =
        AvaloniaProperty.Register<MeterRow, double>(nameof(Fraction));

    public static readonly StyledProperty<string?> ShareTextProperty =
        AvaloniaProperty.Register<MeterRow, string?>(nameof(ShareText));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<MeterRow, IBrush?>(nameof(Fill));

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

    /// <summary>The bar's length against the largest row, from 0 to 1.</summary>
    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public string? ShareText
    {
        get => GetValue(ShareTextProperty);
        set => SetValue(ShareTextProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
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

    public string? FillKey
    {
        get => GetValue(FillKeyProperty);
        set => SetValue(FillKeyProperty, value);
    }

    public MeterRow()
    {
        ActualThemeVariantChanged += (_, _) => ApplyFillKey();
        AttachedToVisualTree += (_, _) => ApplyFillKey();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FillKeyProperty)
            ApplyFillKey();
    }

    private void ApplyFillKey()
    {
        if (FillKey is { Length: > 0 } key)
            Fill = ThemeBrushes.Get(this, key);
    }
}
