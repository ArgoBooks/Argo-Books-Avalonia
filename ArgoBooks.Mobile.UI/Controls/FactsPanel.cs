using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>A fact that always takes a whole row, such as a long note; a fact shown from data implements it.</summary>
public interface IWideFact
{
    bool Wide { get; }
}

/// <summary>Lays facts out two to a row when both fit at the minimum column width, one to a row otherwise, with a divider between rows.</summary>
public class FactsPanel : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<FactsPanel, double>(nameof(MinColumnWidth), 160);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<FactsPanel, double>(nameof(ColumnSpacing), 16);

    /// <summary>The space above and below each divider.</summary>
    public static readonly StyledProperty<double> RowGapProperty =
        AvaloniaProperty.Register<FactsPanel, double>(nameof(RowGap), 12);

    public static readonly StyledProperty<IBrush?> DividerBrushProperty =
        AvaloniaProperty.Register<FactsPanel, IBrush?>(nameof(DividerBrush));

    private readonly List<(Control First, Control? Second, double Height)> _rows = [];
    private readonly List<double> _dividers = [];

    // A panel can't draw for itself, so the dividers come from a layer kept after the facts and outside Children.
    private readonly DividerLayer _layer = new();

    static FactsPanel()
    {
        AffectsMeasure<FactsPanel>(MinColumnWidthProperty, ColumnSpacingProperty, RowGapProperty);
        AffectsArrange<FactsPanel>(DividerBrushProperty);
    }

    public FactsPanel()
    {
        VisualChildren.Add(_layer);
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

    public double RowGap
    {
        get => GetValue(RowGapProperty);
        set => SetValue(RowGapProperty, value);
    }

    public IBrush? DividerBrush
    {
        get => GetValue(DividerBrushProperty);
        set => SetValue(DividerBrushProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _rows.Clear();
        var width = double.IsInfinity(availableSize.Width) ? MinColumnWidth * 2 + ColumnSpacing : availableSize.Width;
        var half = (width - ColumnSpacing) / 2;
        var twoColumns = half >= MinColumnWidth;
        var visible = Children.Where(c => c.IsVisible).ToList();

        // A short fact may pair with one of the next two when the one right after it is too long to sit beside it.
        var placed = new bool[visible.Count];
        for (var i = 0; i < visible.Count; i++)
        {
            if (placed[i])
                continue;
            placed[i] = true;
            var first = visible[i];
            var partner = -1;
            if (twoColumns && FitsHalf(first, half))
            {
                for (var j = i + 1; j < visible.Count && j <= i + 2 && partner < 0; j++)
                {
                    if (!placed[j] && FitsHalf(visible[j], half))
                        partner = j;
                }
            }
            if (partner >= 0)
            {
                placed[partner] = true;
                var second = visible[partner];
                first.Measure(new Size(half, double.PositiveInfinity));
                second.Measure(new Size(half, double.PositiveInfinity));
                _rows.Add((first, second, Math.Max(first.DesiredSize.Height, second.DesiredSize.Height)));
            }
            else
            {
                first.Measure(new Size(width, double.PositiveInfinity));
                _rows.Add((first, null, first.DesiredSize.Height));
            }
        }
        foreach (var hidden in Children.Where(c => !c.IsVisible))
            hidden.Measure(default);
        _layer.Measure(availableSize);

        var height = _rows.Sum(r => r.Height) + Math.Max(0, _rows.Count - 1) * (RowGap * 2 + 1);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _dividers.Clear();
        var half = (finalSize.Width - ColumnSpacing) / 2;
        var y = 0d;
        for (var r = 0; r < _rows.Count; r++)
        {
            var (first, second, height) = _rows[r];
            if (second is null)
            {
                first.Arrange(new Rect(0, y, finalSize.Width, height));
            }
            else
            {
                first.Arrange(new Rect(0, y, half, height));
                second.Arrange(new Rect(half + ColumnSpacing, y, half, height));
            }
            y += height;
            if (r < _rows.Count - 1)
            {
                _dividers.Add(y + RowGap);
                y += RowGap * 2 + 1;
            }
        }
        _layer.Lines = _dividers.ToArray();
        _layer.Brush = DividerBrush ?? ThemeBrushes.Get(this, "DividerBrush");
        _layer.Arrange(new Rect(finalSize));
        _layer.InvalidateVisual();
        return finalSize;
    }

    protected override void ChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        base.ChildrenChanged(sender, e);
        VisualChildren.Remove(_layer);
        VisualChildren.Add(_layer);
    }

    private static bool FitsHalf(Control child, double half)
    {
        if (child.DataContext is IWideFact { Wide: true })
            return false;
        child.Measure(Size.Infinity);
        return child.DesiredSize.Width <= half;
    }

    private sealed class DividerLayer : Control
    {
        public DividerLayer() => IsHitTestVisible = false;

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
