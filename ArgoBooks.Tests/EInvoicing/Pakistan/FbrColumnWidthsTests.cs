using ArgoBooks.Controls.ColumnWidths;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>The invoices table makes room for FBR's numbers only for a Pakistani company, and every other country's widths stay as they were.</summary>
public sealed class FbrColumnWidthsTests
{
    private sealed class Probe : InvoicesTableColumnWidths
    {
        public (double Star, double Min) Def(string column) => (Columns[column].StarValue, Columns[column].MinWidth);

        public double[] Widths => [IdColumnWidth, CustomerColumnWidth, IssueDateColumnWidth, DueDateColumnWidth, AmountColumnWidth, StatusColumnWidth, EInvoiceColumnWidth];
    }

    private static Probe Table(bool eInvoiceColumn)
    {
        var table = new Probe();
        table.ShowEInvoiceColumn(eInvoiceColumn);
        table.SetAvailableWidth(1400);
        return table;
    }

    [Fact]
    public void ShowingTheEInvoiceColumn_LeavesTheOtherColumnsAsTheyAre()
    {
        var table = Table(eInvoiceColumn: true);

        // The base class raises each registered minimum by a quarter.
        Assert.Equal((0.8, 100d), table.Def("Id"));
        Assert.Equal((1.4, 175d), table.Def("Customer"));
        Assert.Equal((0.9, 112.5), table.Def("IssueDate"));
        Assert.Equal((0.9, 112.5), table.Def("DueDate"));
    }

    [Fact]
    public void APakistaniCompany_GetsAWiderNumberColumn_AndLeavingItPutsEveryWidthBack()
    {
        var usual = Table(eInvoiceColumn: true);
        var table = Table(eInvoiceColumn: true);

        table.FitFbrNumbers(true);

        Assert.Equal((1.4, 160d), table.Def("Id"));
        Assert.True(table.IdColumnWidth >= 160 && table.IdColumnWidth > usual.IdColumnWidth);

        table.FitFbrNumbers(false);

        Assert.Equal(usual.Widths, table.Widths);
        Assert.Equal((1.4, 175d), table.Def("Customer"));
    }
}
