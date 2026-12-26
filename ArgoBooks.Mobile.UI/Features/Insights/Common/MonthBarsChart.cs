using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>One bar: its short label under the plot, the value, and the callout's title and line.</summary>
public sealed record BarPoint(string Label, double Value, string Title, string Detail);

/// <summary>One series of columns, such as the distance driven each month; tap a column for its figures.</summary>
public class MonthBarsChart : Panel
{
    public static readonly StyledProperty<IReadOnlyList<BarPoint>?> PointsProperty =
        AvaloniaProperty.Register<MonthBarsChart, IReadOnlyList<BarPoint>?>(nameof(Points));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<MonthBarsChart, int>(nameof(SelectedIndex), -1, defaultBindingMode: BindingMode.TwoWay);

    private const double LabelGap = 8;
    private const double LabelHeight = 16;
    private const double GutterGap = 8;

    private readonly List<TextBlock> _axis = [];
    private readonly List<TextBlock> _labels = [];
    private readonly Border _callout;
    private readonly StackPanel _calloutRows;
    private readonly Surface _surface;
    private List<double> _ticks = [];
    private Rect _plot;
    private double _groupWidth;
    private double _max;

    public MonthBarsChart()
    {
        Height = 184;
        Background = Brushes.Transparent;
        _surface = new Surface(this);
        _calloutRows = new StackPanel { Spacing = 2 };
        _callout = new Border
        {
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            Child = _calloutRows,
            IsVisible = false,
            IsHitTestVisible = false
        };
        _callout.Bind(Border.BackgroundProperty, this.GetResourceObservable("SurfaceRaisedBrush"));
        _callout.Bind(Border.BoxShadowProperty, this.GetResourceObservable("ShadowMenu"));
        ActualThemeVariantChanged += (_, _) => _surface.InvalidateVisual();
        PointerReleased += OnTapped;
        Rebuild();
    }

    public IReadOnlyList<BarPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PointsProperty)
            Rebuild();
        else if (change.Property == SelectedIndexProperty)
            UpdateSelection();
    }

    private void Rebuild()
    {
        Children.Clear();
        Children.Add(_surface);
        _axis.Clear();
        _labels.Clear();
        var points = Points ?? [];
        _ticks = Ticks(points.Count == 0 ? 0 : points.Max(p => p.Value), out _max);
        foreach (var tick in _ticks)
            _axis.Add(Label(tick.ToString("#,##0", CultureInfo.InvariantCulture), "TextTertiaryBrush"));
        foreach (var point in points)
            _labels.Add(Label(point.Label, "TextTertiaryBrush"));
        Children.AddRange(_axis);
        Children.AddRange(_labels);
        Children.Add(_callout);
        UpdateSelection();
        InvalidateMeasure();
        _surface.InvalidateVisual();
    }

    private TextBlock Label(string text, string brushKey)
    {
        var block = new TextBlock { Text = text, Classes = { "label", "regular", "tnum" } };
        block.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(brushKey));
        return block;
    }

    private void UpdateSelection()
    {
        var points = Points ?? [];
        for (var i = 0; i < _labels.Count; i++)
        {
            var selected = i == SelectedIndex;
            _labels[i].FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            _labels[i].Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(selected ? "TextPrimaryBrush" : "TextTertiaryBrush"));
        }
        _calloutRows.Children.Clear();
        if (SelectedIndex < 0 || SelectedIndex >= points.Count)
        {
            _callout.IsVisible = false;
            _surface.InvalidateVisual();
            return;
        }
        var point = points[SelectedIndex];
        _calloutRows.Children.Add(new TextBlock { Text = point.Title, Classes = { "caption", "semibold" } });
        _calloutRows.Children.Add(new TextBlock { Text = point.Detail, Classes = { "caption", "secondary", "tnum" } });
        _callout.IsVisible = true;
        InvalidateArrange();
        _surface.InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(Size.Infinity);
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? Height : availableSize.Height;
        return new Size(width, double.IsNaN(height) ? 184 : height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _surface.Arrange(new Rect(finalSize));
        var gutter = _axis.Count == 0 ? 0 : _axis.Max(a => a.DesiredSize.Width) + GutterGap;
        var bottom = finalSize.Height - LabelHeight - LabelGap;
        _plot = new Rect(gutter, 8, Math.Max(0, finalSize.Width - gutter), Math.Max(0, bottom - 8));
        _groupWidth = _plot.Width / Math.Max(1, _labels.Count);

        for (var i = 0; i < _axis.Count; i++)
        {
            var y = Y(_ticks[i]);
            var label = _axis[i];
            label.Arrange(new Rect(gutter - GutterGap - label.DesiredSize.Width, y - label.DesiredSize.Height / 2, label.DesiredSize.Width, label.DesiredSize.Height));
        }
        for (var i = 0; i < _labels.Count; i++)
        {
            var label = _labels[i];
            var center = _plot.X + _groupWidth * (i + 0.5);
            label.Arrange(new Rect(center - label.DesiredSize.Width / 2, bottom + LabelGap, label.DesiredSize.Width, label.DesiredSize.Height));
        }
        if (_callout.IsVisible && SelectedIndex >= 0)
        {
            var size = _callout.DesiredSize;
            var center = _plot.X + _groupWidth * (SelectedIndex + 0.5);
            var right = center + _groupWidth / 2 + 4;
            var left = right + size.Width <= finalSize.Width ? right : center - _groupWidth / 2 - 4 - size.Width;
            _callout.Arrange(new Rect(Math.Max(0, left), _plot.Y, size.Width, size.Height));
        }
        _surface.InvalidateVisual();
        return finalSize;
    }

    private void Draw(DrawingContext context)
    {
        var points = Points ?? [];
        var grid = new Pen(ThemeBrushes.Get(this, "ChartGridBrush"), 1);
        foreach (var tick in _ticks)
        {
            var y = Math.Round(Y(tick)) + 0.5;
            context.DrawLine(grid, new Point(_plot.X, y), new Point(_plot.Right, y));
        }
        if (points.Count == 0)
            return;
        if (SelectedIndex >= 0 && SelectedIndex < points.Count)
        {
            var band = new Rect(_plot.X + _groupWidth * SelectedIndex + 2, _plot.Y - 6, _groupWidth - 4, _plot.Height + 6);
            context.DrawRectangle(ThemeBrushes.Get(this, "FillSubtleBrush"), null, new RoundedRect(band, 6));
        }
        var fill = ThemeBrushes.Get(this, "ChartProfitBrush");
        var width = Math.Min(16, Math.Max(4, _groupWidth * 0.5));
        var zero = Y(0);
        for (var i = 0; i < points.Count; i++)
        {
            var y = Y(points[i].Value);
            var height = zero - y;
            if (height < 0.5)
                continue;
            var x = _plot.X + _groupWidth * (i + 0.5) - width / 2;
            var radius = Math.Min(4, height);
            context.DrawRectangle(fill, null, new RoundedRect(new Rect(x, y, width, height), new CornerRadius(radius, radius, 0, 0)));
        }
    }

    private double Y(double value) => _max <= 0 ? _plot.Bottom : _plot.Bottom - value / _max * _plot.Height;

    private void OnTapped(object? sender, PointerReleasedEventArgs e)
    {
        var count = Points?.Count ?? 0;
        if (count == 0 || _groupWidth <= 0)
            return;
        var index = (int)Math.Floor((e.GetPosition(this).X - _plot.X) / _groupWidth);
        if (index < 0 || index >= count)
            return;
        SelectedIndex = SelectedIndex == index ? -1 : index;
        MobileApp.Haptic(HapticKind.Tick);
    }

    // Three or four round gridlines from zero, the top one at or above the tallest column.
    private static List<double> Ticks(double high, out double max)
    {
        if (high <= 0)
            high = 100;
        var step = Nice(high / 3);
        max = Math.Ceiling(high / step) * step;
        var ticks = new List<double>();
        for (var t = 0.0; t <= max + step / 2; t += step)
            ticks.Add(t);
        return ticks;
    }

    private static double Nice(double rough)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(rough, 1))));
        var fraction = rough / magnitude;
        var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 2.5 ? 2.5 : fraction <= 5 ? 5 : 10;
        return nice * magnitude;
    }

    // Panel.Render is sealed, so the columns are drawn by a child that fills the chart and sits under the labels.
    private sealed class Surface(MonthBarsChart chart) : Control
    {
        public override void Render(DrawingContext context) => chart.Draw(context);
    }
}
