using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>Where a row sits in its card, which decides its rounded corners and whether a divider follows it.</summary>
public enum SegmentPosition { Single, First, Middle, Last }

/// <summary>One row of a card that a virtualized list draws row by row, so a group's rows still read as one rounded card with its shadow.</summary>
public class CardSegment : ContentControl
{
    public static readonly StyledProperty<SegmentPosition> PositionProperty =
        AvaloniaProperty.Register<CardSegment, SegmentPosition>(nameof(Position));

    public CardSegment()
    {
        UpdatePosition();
    }

    public SegmentPosition Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PositionProperty)
            UpdatePosition();
    }

    private void UpdatePosition()
    {
        PseudoClasses.Set(":single", Position == SegmentPosition.Single);
        PseudoClasses.Set(":first", Position == SegmentPosition.First);
        PseudoClasses.Set(":middle", Position == SegmentPosition.Middle);
        PseudoClasses.Set(":last", Position == SegmentPosition.Last);
    }

    /// <summary>The position of item index within a group of count rows.</summary>
    public static SegmentPosition For(int index, int count) =>
        count <= 1 ? SegmentPosition.Single
        : index == 0 ? SegmentPosition.First
        : index == count - 1 ? SegmentPosition.Last
        : SegmentPosition.Middle;
}

/// <summary>Label and value pairs in two columns when each gets at least MinColumnWidth, else one, with a divider between rows.</summary>
public class FactsGrid : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<FactsGrid, double>(nameof(MinColumnWidth), 160);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<FactsGrid, double>(nameof(ColumnSpacing), 16);

    /// <summary>The space on each side of the divider between two rows.</summary>
    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<FactsGrid, double>(nameof(RowSpacing), 12);

    public static readonly StyledProperty<IBrush?> DividerBrushProperty =
        AvaloniaProperty.Register<FactsGrid, IBrush?>(nameof(DividerBrush));

    // Panels cannot draw for themselves, so the dividers come from a child that lies under the facts.
    private readonly DividerLayer _layer = new() { IsHitTestVisible = false };

    static FactsGrid()
    {
        AffectsMeasure<FactsGrid>(MinColumnWidthProperty, ColumnSpacingProperty, RowSpacingProperty);
    }

    public FactsGrid()
    {
        Children.Add(_layer);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    public IBrush? DividerBrush
    {
        get => GetValue(DividerBrushProperty);
        set => SetValue(DividerBrushProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DividerBrushProperty)
        {
            _layer.Brush = DividerBrush;
            _layer.InvalidateVisual();
        }
    }

    private List<Control> Facts => Children.Where(c => c != _layer && c.IsVisible).ToList();

    private int ColumnsFor(double width) =>
        double.IsInfinity(width) || width >= MinColumnWidth * 2 + ColumnSpacing ? 2 : 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Facts;
        var columns = ColumnsFor(availableSize.Width);
        var columnWidth = double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, (availableSize.Width - ColumnSpacing * (columns - 1)) / columns);
        double height = 0, widest = 0;
        for (var start = 0; start < shown.Count; start += columns)
        {
            double rowHeight = 0;
            for (var i = start; i < Math.Min(start + columns, shown.Count); i++)
            {
                shown[i].Measure(new Size(columnWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, shown[i].DesiredSize.Height);
                widest = Math.Max(widest, shown[i].DesiredSize.Width);
            }
            height += rowHeight + (start == 0 ? 0 : RowSpacing * 2 + 1);
        }
        _layer.Measure(availableSize);
        var width = double.IsInfinity(availableSize.Width) ? widest * columns + ColumnSpacing * (columns - 1) : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var dividers = new List<double>();
        var shown = Facts;
        var columns = ColumnsFor(finalSize.Width);
        var columnWidth = Math.Max(0, (finalSize.Width - ColumnSpacing * (columns - 1)) / columns);
        double y = 0;
        for (var start = 0; start < shown.Count; start += columns)
        {
            if (start > 0)
            {
                dividers.Add(y + RowSpacing);
                y += RowSpacing * 2 + 1;
            }
            var end = Math.Min(start + columns, shown.Count);
            var rowHeight = shown.Skip(start).Take(end - start).Max(c => c.DesiredSize.Height);
            for (var i = start; i < end; i++)
                shown[i].Arrange(new Rect((i - start) * (columnWidth + ColumnSpacing), y, columnWidth, rowHeight));
            y += rowHeight;
        }
        _layer.Lines = dividers;
        _layer.Arrange(new Rect(finalSize));
        _layer.InvalidateVisual();
        return finalSize;
    }

    private sealed class DividerLayer : Control
    {
        public IBrush? Brush { get; set; }

        public IReadOnlyList<double> Lines { get; set; } = [];

        public override void Render(DrawingContext context)
        {
            if (Brush is not { } brush)
                return;
            foreach (var y in Lines)
                context.FillRectangle(brush, new Rect(0, y, Bounds.Width, 1));
        }
    }
}
