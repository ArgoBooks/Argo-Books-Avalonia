using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services.Nonprofit;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>The nonprofit's statement by fund, in the company's own currency since a nonprofit's gifts and grants are all received in it.</summary>
    private AccountingTableData GetStatementOfActivitiesData()
    {
        if (companyData == null)
            return new AccountingTableData { Title = "Statement of Activities" };
        var (from, to) = NonprofitPeriod();
        return StatementTable(NonprofitStatement.Build(companyData, from, to, _translationProvider));
    }

    /// <summary>A US nonprofit's expenses by nature and function, read beside its statement of activities.</summary>
    private AccountingTableData GetFunctionalExpensesData()
    {
        if (companyData == null)
            return new AccountingTableData { Title = "Statement of Functional Expenses" };
        var (from, to) = NonprofitPeriod();
        return StatementTable(NonprofitStatement.ExpensesByFunction(companyData, from, to, _translationProvider));
    }

    private (DateTime From, DateTime To) NonprofitPeriod()
    {
        var from = filters.StartDate?.Date ?? new DateTime(DateTime.Today.Year - 1, 1, 1);
        return (from, filters.EndDate?.Date ?? from.AddYears(1).AddDays(-1));
    }

    private AccountingTableData StatementTable(NonprofitStatementTable statement)
    {
        var currency = GetCurrencyCode();
        var valueWidth = statement.Columns.Count == 3 ? 0.18 : 0.15;

        var data = new AccountingTableData
        {
            Title = statement.Title,
            Subtitle = $"{statement.Period}. Amounts in {currency}",
            ColumnHeaders = ["", .. statement.Columns],
            ColumnWidthRatios = [1 - valueWidth * statement.Columns.Count, .. statement.Columns.Select(_ => valueWidth)]
        };

        string Money(decimal amount)
        {
            var shown = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            return shown == 0 ? "-" : shown < 0 ? $"({CurrencyInfo.FormatAmount(-shown, currency)})" : CurrencyInfo.FormatAmount(shown, currency);
        }

        foreach (var row in statement.Rows)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = row.Label,
                IndentLevel = row.Kind == StatementRowKind.Line ? 1 : 0,
                RowType = row.Kind switch
                {
                    StatementRowKind.Section => AccountingRowType.SectionHeader,
                    StatementRowKind.Subtotal => AccountingRowType.SubtotalRow,
                    StatementRowKind.Total => AccountingRowType.TotalRow,
                    StatementRowKind.GrandTotal => AccountingRowType.GrandTotalRow,
                    _ => AccountingRowType.DataRow
                },
                Values = row.Kind == StatementRowKind.Section ? [.. statement.Columns.Select(_ => "")] : [.. row.Values.Select(Money)]
            });
        }
        return data;
    }
}
