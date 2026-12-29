using ArgoBooks.Core.Services.India;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>Each month's deposit of the TDS taken from suppliers' bills, on the same row as that month's salary TDS since one challan pays both.</summary>
public sealed class SupplierTdsDueDates : IDueDateProvider
{
    public string Id => "tds";

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if (!IndiaCompany.Is(query.Data))
            yield break;

        var months = query.Data.Expenses
            .Where(e => e.Tds is { Total: > 0 })
            .GroupBy(e => new DateTime(e.Date.Year, e.Date.Month, 1))
            .OrderBy(g => g.Key);
        foreach (var month in months)
        {
            var due = IndiaTds.DepositDue(month.Key);
            // Argo Books keeps no record of a deposit yet, so one whose day has passed can't be known to be late.
            if (due < query.Today || due > query.Until)
                continue;

            yield return new DueDateItem
            {
                Id = $"tds:deposit:{month.Key:yyyy-MM}",
                Date = due,
                Kind = DueDateKind.Tds,
                What = Tr("TDS deposit: supplier payments"),
                For = DueText.Month(month.Key),
                Amount = month.Sum(e => e.Tds!.Total),
                Task = DueDateTask.Pay,
                IsReady = month.Key.AddMonths(1) <= query.Today,
                SharedRow = Deposit(month.Key)
            };
        }
    }

    /// <summary>The row a month's salary and supplier TDS deposits share.</summary>
    public static SharedDueRow Deposit(DateTime month) =>
        new($"tds-deposit:{month:yyyy-MM}", Tr("TDS deposit: salaries and supplier payments"));

    private static DueText Tr(string english) => new(english);
}
