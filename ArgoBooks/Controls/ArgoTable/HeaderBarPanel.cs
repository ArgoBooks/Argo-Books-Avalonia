using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Controls.ArgoTable;

/// <summary>
/// Lays out a table header from three children: the title on the left, the buttons on the right, and a page's
/// status just left of the buttons. When the status doesn't fit between them it moves to a row of its own, centred.
/// </summary>
public class HeaderBarPanel : Panel
{
    private const double RowGap = 12;

    private bool _statusOnOwnRow;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(Size.Infinity);
        if (Children.Count != 3)
            return default;

        var (title, status, buttons) = (Children[0].DesiredSize, Children[1].DesiredSize, Children[2].DesiredSize);
        // A hidden status still measures as wide as its margin, so it is judged by its height.
        _statusOnOwnRow = status.Height > 0 && title.Width + status.Width + buttons.Width > availableSize.Width;

        var rowHeight = RowHeight(title, status, buttons);
        var height = _statusOnOwnRow ? rowHeight + RowGap + status.Height : rowHeight;
        var width = double.IsInfinity(availableSize.Width) ? title.Width + status.Width + buttons.Width : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 3)
            return finalSize;

        var (title, status, buttons) = (Children[0].DesiredSize, Children[1].DesiredSize, Children[2].DesiredSize);
        var rowHeight = RowHeight(title, status, buttons);

        Children[0].Arrange(new Rect(0, (rowHeight - title.Height) / 2, title.Width, title.Height));
        var buttonsX = Math.Max(title.Width, finalSize.Width - buttons.Width);
        Children[2].Arrange(new Rect(buttonsX, (rowHeight - buttons.Height) / 2, buttons.Width, buttons.Height));

        var statusWidth = Math.Min(status.Width, finalSize.Width);
        Children[1].Arrange(_statusOnOwnRow
            ? new Rect((finalSize.Width - statusWidth) / 2, rowHeight + RowGap, statusWidth, status.Height)
            : new Rect(buttonsX - status.Width, (rowHeight - status.Height) / 2, status.Width, status.Height));
        return finalSize;
    }

    private double RowHeight(Size title, Size status, Size buttons) =>
        Math.Max(Math.Max(title.Height, buttons.Height), _statusOnOwnRow ? 0 : status.Height);
}
