using ArgoBooks.Mobile.UI.Formatting;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Controls.Charts;

/// <summary>One month of the cash flow chart, with the snapshot's figures.</summary>
public sealed record CashFlowPoint(string Label, decimal MoneyIn, decimal MoneyOut, string? Title = null)
{
    public decimal Net => MoneyIn - MoneyOut;
}

/// <summary>Money in and money out as paired columns per month with the net as a line; tap a month for its figures.</summary>
public class CashFlowChart : Panel
{
    public static readonly StyledProperty<IReadOnlyList<CashFlowPoint>?> PointsProperty =
        AvaloniaProperty.Register<CashFlowChart, IReadOnlyList<CashFlowPoint>?>(nameof(Points));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<CashFlowChart, int>(nameof(SelectedIndex), -1, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ShowNetLineProperty =
        AvaloniaProperty.Register<CashFlowChart, bool>(nameof(ShowNetLine), true);

    private const double LegendHeight = 16;
    private const double LegendGap = 16;
    private const double MonthGap = 8;
    private const double MonthHeight = 16;
    private const double GutterGap = 8;

    private readonly List<TextBlock> _legend = [];
    private readonly List<TextBlock> _axis = [];
    private readonly List<TextBlock> _months = [];
    private readonly Border _callout;
    private readonly StackPanel _calloutRows;
    private readonly Surface _surface;
    private List<decimal> _ticks = [];
    private Rect _plot;
    private double _groupWidth;
    private decimal _min;
    private decimal _max;

    public CashFlowChart()
    {
        Height = 232;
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

    public IReadOnlyList<CashFlowPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public bool ShowNetLine
    {
        get => GetValue(ShowNetLineProperty);
        set => SetValue(ShowNetLineProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PointsProperty || change.Property == ShowNetLineProperty)
            Rebuild();
        else if (change.Property == SelectedIndexProperty)
            UpdateSelection();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DisplaySettings.Current.Changed += OnDisplayChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DisplaySettings.Current.Changed -= OnDisplayChanged;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Rebuild);

    private void Rebuild()
    {
        Children.Clear();
        Children.Add(_surface);
        _legend.Clear();
        _axis.Clear();
        _months.Clear();
        var points = Points ?? [];

        string[] legend = ShowNetLine ? ["Money in".Translate(), "Money out".Translate(), "Net".Translate()] : ["Money in".Translate(), "Money out".Translate()];
        foreach (var name in legend)
            _legend.Add(Label(name, "TextSecondaryBrush"));

        var hidden = DisplaySettings.Current.HideAmounts;
        _ticks = Ticks(points, out _min, out _max);
        foreach (var tick in _ticks)
            _axis.Add(Label(hidden ? "\u2022\u2022\u2022" : Money.Format(tick, MoneyStyle.Compact), "TextTertiaryBrush"));

        foreach (var point in points)
        {
            var month = Label(point.Label, "TextTertiaryBrush");
            month.HorizontalAlignment = HorizontalAlignment.Center;
            _months.Add(month);
        }

        Children.AddRange(_legend);
        Children.AddRange(_axis);
        Children.AddRange(_months);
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
        for (var i = 0; i < _months.Count; i++)
        {
            var selected = i == SelectedIndex;
            _months[i].FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            _months[i].Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(selected ? "TextPrimaryBrush" : "TextTertiaryBrush"));
        }

        _calloutRows.Children.Clear();
        if (SelectedIndex < 0 || SelectedIndex >= points.Count)
        {
            _callout.IsVisible = false;
            _surface.InvalidateVisual();
            return;
        }
        var point = points[SelectedIndex];
        var title = new TextBlock { Text = point.Title ?? point.Label, Classes = { "caption", "semibold" }, Margin = new Thickness(0, 0, 0, 2) };
        _calloutRows.Children.Add(title);
        _calloutRows.Children.Add(CalloutRow("In".Translate(), point.MoneyIn, "ChartMoneyInBrush"));
        _calloutRows.Children.Add(CalloutRow("Out".Translate(), point.MoneyOut, "ChartMoneyOutBrush"));
        _calloutRows.Children.Add(CalloutRow("Net".Translate(), point.Net, "ChartProfitBrush"));
        _callout.IsVisible = true;
        InvalidateArrange();
        _surface.InvalidateVisual();
    }

    private Grid CalloutRow(string name, decimal amount, string brushKey)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        dot.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, this.GetResourceObservable(brushKey));
        var label = new TextBlock { Text = name, Classes = { "label", "regular", "secondary" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var value = new MoneyText { Amount = amount, Classes = { "caption", "semibold" }, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(value, 2);
        row.Children.Add(dot);
        row.Children.Add(label);
        row.Children.Add(value);
        return row;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(Size.Infinity);
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? 232 : availableSize.Height;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _surface.Arrange(new Rect(finalSize));
        var gutter = _axis.Count == 0 ? 0 : _axis.Max(a => a.DesiredSize.Width) + GutterGap;
        var top = LegendHeight + LegendGap;
        var bottom = finalSize.Height - MonthHeight - MonthGap;
        _plot = new Rect(gutter, top + 6, Math.Max(0, finalSize.Width - gutter), Math.Max(0, bottom - top - 6));
        var count = Math.Max(1, _months.Count);
        _groupWidth = _plot.Width / count;

        // Legend: dots are drawn in Render; labels sit 6 to the right of each dot.
        var x = 0.0;
        foreach (var label in _legend)
        {
            label.Arrange(new Rect(x + 14, (LegendHeight - label.DesiredSize.Height) / 2, label.DesiredSize.Width, label.DesiredSize.Height));
            x += 14 + label.DesiredSize.Width + 16;
        }

        for (var i = 0; i < _axis.Count; i++)
        {
            var y = Y(_ticks[i]);
            var label = _axis[i];
            label.Arrange(new Rect(gutter - GutterGap - label.DesiredSize.Width, y - label.DesiredSize.Height / 2, label.DesiredSize.Width, label.DesiredSize.Height));
        }

        for (var i = 0; i < _months.Count; i++)
        {
            var label = _months[i];
            var center = _plot.X + _groupWidth * (i + 0.5);
            label.Arrange(new Rect(center - label.DesiredSize.Width / 2, bottom + MonthGap, label.DesiredSize.Width, label.DesiredSize.Height));
        }

        if (_callout.IsVisible && SelectedIndex >= 0)
        {
            var size = _callout.DesiredSize;
            var center = _plot.X + _groupWidth * (SelectedIndex + 0.5);
            var side = center + _groupWidth / 2 + 4;
            var left = side + size.Width <= finalSize.Width ? side : center - _groupWidth / 2 - 4 - size.Width;
            _callout.Arrange(new Rect(Math.Max(0, left), _plot.Y, size.Width, size.Height));
        }
        _surface.InvalidateVisual();
        return finalSize;
    }

    private void Draw(DrawingContext context)
    {
        var points = Points ?? [];
        var inBrush = ThemeBrushes.Get(this, "ChartMoneyInBrush");
        var outBrush = ThemeBrushes.Get(this, "ChartMoneyOutBrush");
        var netBrush = ThemeBrushes.Get(this, "ChartProfitBrush");
        var surface = ThemeBrushes.Get(this, "SurfaceBrush");
        var grid = new Pen(ThemeBrushes.Get(this, "ChartGridBrush"), 1);

        // Legend swatches.
        IBrush[] swatches = [inBrush, outBrush, netBrush];
        for (var i = 0; i < _legend.Count; i++)
        {
            var label = _legend[i];
            var cy = LegendHeight / 2;
            var cx = label.Bounds.X - 10;
            if (i == 2)
                context.DrawLine(new Pen(netBrush, 2, lineCap: PenLineCap.Round), new Point(cx - 4, cy), new Point(cx + 4, cy));
            else
                context.DrawEllipse(swatches[i], null, new Point(cx, cy), 4, 4);
        }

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

        var barWidth = Math.Min(12, Math.Max(3, (_groupWidth - 2) * 0.32));
        var zero = Y(0);
        for (var i = 0; i < points.Count; i++)
        {
            var center = _plot.X + _groupWidth * (i + 0.5);
            DrawBar(context, inBrush, center - 1 - barWidth, barWidth, points[i].MoneyIn, zero);
            DrawBar(context, outBrush, center + 1, barWidth, points[i].MoneyOut, zero);
        }

        if (ShowNetLine && points.Count > 1)
        {
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                for (var i = 0; i < points.Count; i++)
                {
                    var p = new Point(_plot.X + _groupWidth * (i + 0.5), Y(points[i].Net));
                    if (i == 0)
                        g.BeginFigure(p, false);
                    else
                        g.LineTo(p);
                }
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(netBrush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
            for (var i = 0; i < points.Count; i++)
            {
                var p = new Point(_plot.X + _groupWidth * (i + 0.5), Y(points[i].Net));
                context.DrawEllipse(surface, null, p, 6, 6);
                context.DrawEllipse(netBrush, null, p, 4, 4);
            }
        }
    }

    // Panel.Render is sealed, so the bars and lines are drawn by a child that fills the chart and sits under the labels.
    private sealed class Surface(CashFlowChart chart) : Control
    {
        public override void Render(DrawingContext context) => chart.Draw(context);
    }

    private void DrawBar(DrawingContext context, IBrush brush, double x, double width, decimal value, double zero)
    {
        var y = Y(value);
        var height = Math.Abs(zero - y);
        if (height < 0.5)
            return;
        var radius = Math.Min(4, height);
        var rect = value >= 0 ? new Rect(x, y, width, height) : new Rect(x, zero, width, height);
        var corners = value >= 0 ? new CornerRadius(radius, radius, 0, 0) : new CornerRadius(0, 0, radius, radius);
        context.DrawRectangle(brush, null, new RoundedRect(rect, corners));
    }

    private double Y(decimal value)
    {
        if (_max == _min)
            return _plot.Bottom;
        return _plot.Bottom - (double)((value - _min) / (_max - _min)) * _plot.Height;
    }

    private void OnTapped(object? sender, PointerReleasedEventArgs e)
    {
        var count = Points?.Count ?? 0;
        if (count == 0 || _groupWidth <= 0)
            return;
        var x = e.GetPosition(this).X - _plot.X;
        var index = (int)Math.Floor(x / _groupWidth);
        if (index < 0 || index >= count)
            return;
        SelectedIndex = SelectedIndex == index ? -1 : index;
        MobileApp.Haptic(Platform.HapticKind.Tick);
    }

    // Three or four round gridlines from zero up; a small loss only stretches the plot a little below zero.
    private static List<decimal> Ticks(IReadOnlyList<CashFlowPoint> points, out decimal min, out decimal max)
    {
        var high = points.Count == 0 ? 0 : points.Max(p => Math.Max(Math.Max(p.MoneyIn, p.MoneyOut), p.Net));
        var low = points.Count == 0 ? 0 : Math.Min(0, points.Min(p => Math.Min(p.Net, Math.Min(p.MoneyIn, p.MoneyOut))));
        if (high <= 0)
            high = low < 0 ? -low : 1000;
        var step = Nice(high / 3);
        max = Math.Ceiling(high / step) * step;
        min = low >= 0 ? 0 : -low <= step / 2 ? low - step / 8 : Math.Floor(low / step) * step;
        var ticks = new List<decimal>();
        for (var t = Math.Ceiling(min / step) * step; t <= max + step / 2; t += step)
            ticks.Add(t);
        return ticks;
    }

    private static decimal Nice(decimal rough)
    {
        var exponent = Math.Floor(Math.Log10((double)Math.Max(rough, 1)));
        var magnitude = (decimal)Math.Pow(10, exponent);
        var fraction = rough / magnitude;
        var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 2.5m ? 2.5m : fraction <= 5 ? 5 : 10;
        return nice * magnitude;
    }
}

/// <summary>One age group of what customers owe.</summary>
public sealed record AgingBucket(string Label, decimal Amount);

/// <summary>Who owes you by age: a thin bar split into age groups (one blue, darker as they age) with a legend listing each group in order.</summary>
public class AgingBar : StackPanel
{
    public static readonly StyledProperty<IReadOnlyList<AgingBucket>?> BucketsProperty =
        AvaloniaProperty.Register<AgingBar, IReadOnlyList<AgingBucket>?>(nameof(Buckets));

    private readonly SegmentBar _bar = new();

    public AgingBar()
    {
        Spacing = 0;
        Children.Add(_bar);
    }

    public IReadOnlyList<AgingBucket>? Buckets
    {
        get => GetValue(BucketsProperty);
        set => SetValue(BucketsProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BucketsProperty)
            Rebuild();
    }

    private void Rebuild()
    {
        Children.Clear();
        var buckets = Buckets ?? [];
        _bar.Buckets = buckets;
        _bar.Margin = new Thickness(0, 4, 0, 12);
        Children.Add(_bar);
        for (var i = 0; i < buckets.Count; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 32 };
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            dot.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, this.GetResourceObservable("Aging" + Math.Min(i, 4) + "Brush"));
            var label = new TextBlock { Text = buckets[i].Label, Classes = { "callout" }, VerticalAlignment = VerticalAlignment.Center };
            var amount = new MoneyText { Amount = buckets[i].Amount, Classes = { "callout", "semibold" }, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(label, 1);
            Grid.SetColumn(amount, 2);
            row.Children.Add(dot);
            row.Children.Add(label);
            row.Children.Add(amount);
            Children.Add(row);
        }
    }

    private sealed class SegmentBar : Control
    {
        private IReadOnlyList<AgingBucket> _buckets = [];

        public SegmentBar()
        {
            Height = 8;
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        }

        public IReadOnlyList<AgingBucket> Buckets
        {
            get => _buckets;
            set
            {
                _buckets = value;
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext context)
        {
            var total = _buckets.Where(b => b.Amount > 0).Sum(b => b.Amount);
            var width = Bounds.Width;
            var height = Bounds.Height;
            if (total <= 0 || width <= 0)
            {
                context.DrawRectangle(ThemeBrushes.Get(this, "FillSubtleBrush"), null, new RoundedRect(new Rect(Bounds.Size), height / 2));
                return;
            }
            // The whole bar is clipped to a pill so only its two outer ends are rounded; segments are split by 2 dp gaps.
            using (context.PushClip(new RoundedRect(new Rect(Bounds.Size), height / 2)))
            {
                var parts = _buckets.Select((b, i) => (b, i)).Where(p => p.b.Amount > 0).ToList();
                var gaps = (parts.Count - 1) * 2.0;
                var x = 0.0;
                foreach (var (bucket, index) in parts)
                {
                    var w = (width - gaps) * (double)(bucket.Amount / total);
                    context.DrawRectangle(ThemeBrushes.Get(this, "Aging" + Math.Min(index, 4) + "Brush"), null, new Rect(x, 0, Math.Max(1, w), height));
                    x += w + 2;
                }
            }
        }
    }
}
