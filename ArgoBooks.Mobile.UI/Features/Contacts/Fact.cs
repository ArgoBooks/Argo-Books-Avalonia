using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One fact in a facts card: a caption label, the value, and an optional quiet note under it.</summary>
public sealed record Fact(string Label, string Value, string? Note = null);

/// <summary>The facts of a detail page in two columns when both fit at 160 each, one otherwise, with a divider between rows.</summary>
public sealed class FactsGrid : Control
{
    public static readonly StyledProperty<IReadOnlyList<Fact>?> FactsProperty =
        AvaloniaProperty.Register<FactsGrid, IReadOnlyList<Fact>?>(nameof(Facts));

    private const double MinColumn = 160;
    private const double Gap = 16;

    private readonly List<Control> _cells = [];
    private readonly List<double> _dividers = [];

    public IReadOnlyList<Fact>? Facts
    {
        get => GetValue(FactsProperty);
        set => SetValue(FactsProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FactsProperty)
            Fill();
    }

    private void Fill()
    {
        foreach (var cell in _cells)
        {
            VisualChildren.Remove(cell);
            LogicalChildren.Remove(cell);
        }
        _cells.Clear();
        foreach (var fact in Facts ?? [])
        {
            var cell = new StackPanel { Spacing = 2, Margin = new Thickness(0, 12) };
            cell.Children.Add(Text(fact.Label, "caption", "secondary"));
            cell.Children.Add(Text(fact.Value, "body"));
            if (!string.IsNullOrEmpty(fact.Note))
                cell.Children.Add(Text(fact.Note, "caption", "tertiary"));
            _cells.Add(cell);
            VisualChildren.Add(cell);
            LogicalChildren.Add(cell);
        }
        InvalidateMeasure();
    }

    private static TextBlock Text(string text, params string[] classes)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left };
        block.Classes.AddRange(classes);
        return block;
    }

    private static int ColumnsFor(double width) => double.IsFinite(width) && width >= MinColumn * 2 + Gap ? 2 : 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnsFor(availableSize.Width);
        var cellWidth = columns == 2 ? (availableSize.Width - Gap) / 2 : availableSize.Width;
        double height = 0;
        for (var i = 0; i < _cells.Count; i += columns)
        {
            double row = 0;
            for (var j = i; j < Math.Min(i + columns, _cells.Count); j++)
            {
                _cells[j].Measure(new Size(cellWidth, double.PositiveInfinity));
                row = Math.Max(row, _cells[j].DesiredSize.Height);
            }
            height += row + (i > 0 ? 1 : 0);
        }
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : _cells.Select(c => c.DesiredSize.Width).DefaultIfEmpty().Max();
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnsFor(finalSize.Width);
        var cellWidth = columns == 2 ? (finalSize.Width - Gap) / 2 : finalSize.Width;
        _dividers.Clear();
        double y = 0;
        for (var i = 0; i < _cells.Count; i += columns)
        {
            if (i > 0)
            {
                _dividers.Add(y);
                y += 1;
            }
            double row = 0;
            for (var j = i; j < Math.Min(i + columns, _cells.Count); j++)
                row = Math.Max(row, _cells[j].DesiredSize.Height);
            for (var j = i; j < Math.Min(i + columns, _cells.Count); j++)
                _cells[j].Arrange(new Rect((j - i) * (cellWidth + Gap), y, cellWidth, row));
            y += row;
        }
        InvalidateVisual();
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_dividers.Count == 0 || !this.TryFindResource("DividerBrush", ActualThemeVariant, out var found) || found is not IBrush brush)
            return;
        foreach (var y in _dividers)
            context.FillRectangle(brush, new Rect(0, y, Bounds.Width, 1));
    }
}
