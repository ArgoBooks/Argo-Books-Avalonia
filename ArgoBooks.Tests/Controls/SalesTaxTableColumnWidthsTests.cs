using ArgoBooks.Controls.ColumnWidths;
using Xunit;

namespace ArgoBooks.Tests.Controls;

/// <summary>
/// Tests that the Sales Tax table's nine columns fit an ordinary window rather than scrolling sideways.
/// </summary>
public class SalesTaxTableColumnWidthsTests
{
    // The table's width in a 1800 px wide window on a 150% display, with the sidebar collapsed.
    private const double TableWidth = 1041;
    private const double Insets = 48;

    [Fact]
    public void FitsTableAtOrdinaryWindowWidth()
    {
        var widths = new SalesTaxTableColumnWidths();
        widths.SetAvailableWidth(TableWidth);

        Assert.False(widths.NeedsHorizontalScroll);

        double columnsWidth = widths.PeriodColumnWidth + widths.CollectedColumnWidth
            + widths.RefundedColumnWidth + widths.ClaimedBackColumnWidth
            + widths.ReverseChargeColumnWidth + widths.NetColumnWidth
            + widths.DueColumnWidth + widths.StatusColumnWidth + widths.ActionsColumnWidth;

        Assert.True(Math.Abs(TableWidth - Insets - columnsWidth) < 1,
            $"Expected the columns to fill the table, they total {columnsWidth:F0} of {TableWidth - Insets:F0}");
    }

    [Fact]
    public void ShrinksColumnsWhenWindowNarrows()
    {
        var widths = new SalesTaxTableColumnWidths();
        widths.SetAvailableWidth(1300);
        var wideCollected = widths.CollectedColumnWidth;

        widths.SetAvailableWidth(TableWidth);

        Assert.True(widths.CollectedColumnWidth < wideCollected,
            $"Expected Collected to shrink from {wideCollected:F0}, got {widths.CollectedColumnWidth:F0}");
    }
}
