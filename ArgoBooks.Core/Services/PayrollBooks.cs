using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Us;

namespace ArgoBooks.Core.Services;

/// <summary>How payroll shows in the books (docs/Calculations.md §10): a pay run's net pay and each remittance paid to a country's government bodies are expenses, while the Income Statement counts the run's gross pay and employer contributions on its pay date and the Balance Sheet owes the remittance until it is paid.</summary>
public static class PayrollBooks
{
    /// <summary>Who a remittance is paid to.</summary>
    public enum Agency { Cra, Quebec }

    /// <summary>One remittance recorded by <see cref="RecordRemittance"/>, with the runs it paid, for undo.</summary>
    public sealed record Remittance(Expense Expense, Agency Agency, IReadOnlyList<PayRun> Runs);

    /// <summary>The runs that count in the books: every one but drafts, so a voided run and its reversal cancel out.</summary>
    public static IEnumerable<PayRun> RecordedRuns(CompanyData data) =>
        data.PayRuns.Where(r => r.Status != PayRunStatus.Draft);

    /// <summary>The name the category for card tips paid out is made with. Company data stays in English.</summary>
    public const string TipsCategoryName = "Tips paid out";

    /// <summary>The expense category card tips paid out are booked to, made when missing and found by id after a rename.</summary>
    public static string EnsureTipsCategory(CompanyData data)
    {
        var settings = data.Settings;
        var category = data.Categories.FirstOrDefault(c => c.Id == settings.TipsCategoryId)
                       ?? data.Categories.FirstOrDefault(c =>
                           c.Type == CategoryType.Expense && string.Equals(c.Name, TipsCategoryName, StringComparison.OrdinalIgnoreCase));
        if (category == null)
        {
            category = new Category
            {
                Id = new IdGenerator(data).NextCategoryId(CategoryType.Expense),
                Type = CategoryType.Expense,
                Name = TipsCategoryName
            };
            data.Categories.Add(category);
        }
        settings.TipsCategoryId = category.Id;
        return category.Id;
    }

    /// <summary>The mileage paid back on the paycheques of runs paid in the range, a voided run's and its reversal's included so they cancel out.</summary>
    public static decimal MileageBetween(CompanyData data, DateTime start, DateTime end) =>
        RecordedRuns(data).Where(r => r.PayDate.Date >= start.Date && r.PayDate.Date <= end.Date).Sum(r => r.TotalMileage);

    /// <summary>The ids of every expense a pay run recorded: each employee's net pay and each remittance paid.</summary>
    public static HashSet<string> ExpenseIds(CompanyData data)
    {
        var ids = new HashSet<string>();
        foreach (var run in data.PayRuns)
        {
            foreach (var line in run.Lines)
            {
                if (!string.IsNullOrEmpty(line.ExpenseId))
                    ids.Add(line.ExpenseId);
            }
            if (!string.IsNullOrEmpty(run.CraRemittanceExpenseId))
                ids.Add(run.CraRemittanceExpenseId);
            if (!string.IsNullOrEmpty(run.QuebecRemittanceExpenseId))
                ids.Add(run.QuebecRemittanceExpenseId);
            if (run.UsRemittanceExpenseIds != null)
            {
                foreach (var (key, id) in run.UsRemittanceExpenseIds)
                {
                    // The FUTA credit reduction is in no run's cost, so its payment stays an ordinary expense.
                    if (key != UsRemittances.FutaCreditReductionId)
                        ids.Add(id);
                }
            }
            if (run.IndiaRemittanceExpenseIds != null)
                ids.UnionWith(run.IndiaRemittanceExpenseIds.Values);
            if (run.ZaRemittanceExpenseIds != null)
                ids.UnionWith(run.ZaRemittanceExpenseIds.Values);
            if (run.SgRemittanceExpenseIds != null)
                ids.UnionWith(run.SgRemittanceExpenseIds.Values);
            if (run.IeRemittanceExpenseIds != null)
                ids.UnionWith(run.IeRemittanceExpenseIds.Values);
        }
        return ids;
    }

    private static decimal AmountFor(PayRun run, Agency agency) =>
        agency == Agency.Cra ? run.CraRemittance : run.QuebecRemittance;

    private static string? ExpenseIdFor(PayRun run, Agency agency) =>
        agency == Agency.Cra ? run.CraRemittanceExpenseId : run.QuebecRemittanceExpenseId;

    private static void Link(PayRun run, Agency agency, string? expenseId)
    {
        if (agency == Agency.Cra)
            run.CraRemittanceExpenseId = expenseId;
        else
            run.QuebecRemittanceExpenseId = expenseId;
    }

    /// <summary>Whether the run's remittance to <paramref name="agency"/> had been paid by the end of <paramref name="date"/>.</summary>
    public static bool IsRemitted(CompanyData data, PayRun run, Agency agency, DateTime date) =>
        ExpenseIdFor(run, agency) is { Length: > 0 } id
        && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
        && expense.Date.Date <= date.Date;

    /// <summary>
    /// What was still owed to the agencies at the end of <paramref name="date"/>, run by run with its pay
    /// date, in the company's currency: each paid run's remittance until an expense records paying it.
    /// </summary>
    public static IEnumerable<(decimal Amount, DateTime PayDate)> OwingAsOf(CompanyData data, DateTime date)
    {
        foreach (var run in RecordedRuns(data).Where(r => r.PayDate.Date <= date.Date))
        {
            var owing = UsOwing(data, run, date) + IndiaOwing(data, run, date)
                        + StatutoryOwing(data, run, l => l.Za?.Statutory, run.ZaRemittanceExpenseIds, date)
                        + StatutoryOwing(data, run, l => l.Sg?.Statutory, run.SgRemittanceExpenseIds, date)
                        + StatutoryOwing(data, run, l => l.Ie?.Statutory, run.IeRemittanceExpenseIds, date);
            foreach (var agency in new[] { Agency.Cra, Agency.Quebec })
            {
                if (!IsRemitted(data, run, agency, date))
                    owing += AmountFor(run, agency);
            }
            if (owing != 0)
                yield return (owing, run.PayDate);
        }
    }

    /// <summary>What the run's US lines still owed at the end of <paramref name="date"/>: each agency's taxes and each plan's deductions and employer contributions, until <see cref="PayRun.UsRemittanceExpenseIds"/> records paying it.</summary>
    private static decimal UsOwing(CompanyData data, PayRun run, DateTime date)
    {
        var usLines = run.Lines.Select(l => l.Us).OfType<UsPayLine>().ToList();
        var owing = 0m;

        foreach (var agency in usLines.SelectMany(us => us.Taxes).GroupBy(UsRemittances.KeyOf))
        {
            if (!IsUsRemitted(data, run, agency.Key, date))
                owing += agency.Sum(t => t.Employee + t.Employer);
        }

        foreach (var plan in usLines.SelectMany(UsRemittances.PlanAmounts).GroupBy(p => p.Key))
        {
            if (!IsUsRemitted(data, run, plan.Key, date))
                owing += plan.Sum(p => p.Amount);
        }
        return owing;
    }

    private static bool IsUsRemitted(CompanyData data, PayRun run, string agencyId, DateTime date) =>
        run.UsRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id
        && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
        && expense.Date.Date <= date.Date;

    /// <summary>What the run's Indian lines still owed at the end of <paramref name="date"/>: each body's amounts until <see cref="PayRun.IndiaRemittanceExpenseIds"/> records paying it.</summary>
    private static decimal IndiaOwing(CompanyData data, PayRun run, DateTime date) =>
        run.Lines
            .Select(l => l.India)
            .OfType<IndiaPayLine>()
            .SelectMany(india => india.Statutory)
            .GroupBy(s => s.AgencyId)
            .Where(agency => !(run.IndiaRemittanceExpenseIds?.GetValueOrDefault(agency.Key) is { Length: > 0 } id
                               && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
                               && expense.Date.Date <= date.Date))
            .Sum(agency => agency.Sum(s => s.Employee + s.Employer));

    /// <summary>What the run's South African, Singapore or Irish lines still owed at the end of <paramref name="date"/>: each body's amounts until <paramref name="paid"/> names an expense paying it.</summary>
    private static decimal StatutoryOwing(CompanyData data, PayRun run, Func<PayRunLine, List<PayrollStatutoryLine>?> lines,
        Dictionary<string, string>? paid, DateTime date) =>
        run.Lines
            .SelectMany(l => lines(l) ?? [])
            .GroupBy(s => s.AgencyId)
            .Where(agency => !(paid?.GetValueOrDefault(agency.Key) is { Length: > 0 } id
                               && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
                               && expense.Date.Date <= date.Date))
            .Sum(agency => agency.Sum(s => s.Employee + s.Employer));

    /// <summary>The runs paid by <paramref name="date"/> whose remittance to <paramref name="agency"/> has no expense yet.</summary>
    public static List<PayRun> Unremitted(CompanyData data, Agency agency, DateTime date) =>
        RecordedRuns(data)
            .Where(r => r.PayDate.Date <= date.Date && AmountFor(r, agency) != 0
                        && !(ExpenseIdFor(r, agency) is { Length: > 0 } id && data.Expenses.Any(e => e.Id == id)))
            .ToList();

    /// <summary>
    /// What a remittance to <paramref name="agency"/> would pay for runs paid by <paramref name="date"/>. Zero when a
    /// voided run leaves a credit, which stays unpaid so it comes off the next real remittance.
    /// </summary>
    public static decimal Owed(CompanyData data, Agency agency, DateTime date) =>
        Math.Max(0m, Unremitted(data, agency, date).Sum(r => AmountFor(r, agency)));

    /// <summary>
    /// Records paying every remittance still owed for runs paid by <paramref name="date"/>: one expense per
    /// agency, dated <paramref name="date"/>, which each of those runs then points at.
    /// </summary>
    public static List<Remittance> RecordRemittance(CompanyData data, DateTime date)
    {
        var currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "USD" : data.Settings.Localization.Currency;
        var recorded = new List<Remittance>();

        foreach (var agency in new[] { Agency.Cra, Agency.Quebec })
        {
            var runs = Unremitted(data, agency, date);
            var amount = runs.Sum(r => AmountFor(r, agency));
            if (amount <= 0)
                continue;

            var name = agency == Agency.Cra ? "CRA" : "Revenu Quebec";
            var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
                Date: date,
                Description: $"Payroll remittance - {name}",
                Total: amount,
                CounterpartyId: null,
                Notes: $"Deductions withheld and employer contributions for pay runs {string.Join(", ", runs.Select(r => r.Id))}.",
                OriginalCurrency: currency));
            UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
            data.Expenses.Add(expense);

            foreach (var run in runs)
                Link(run, agency, expense.Id);
            recorded.Add(new Remittance(expense, agency, runs));
        }

        return recorded;
    }

    /// <summary>Takes back what <see cref="RecordRemittance"/> recorded.</summary>
    public static void UndoRemittance(CompanyData data, IEnumerable<Remittance> remittances)
    {
        foreach (var remittance in remittances)
        {
            data.Expenses.RemoveRecord(remittance.Expense);
            UsdConversion.Set(data, UsdConversion.KeyOf(remittance.Expense), null);
            foreach (var run in remittance.Runs)
                Link(run, remittance.Agency, null);
        }
    }

    /// <summary>Puts back what <see cref="UndoRemittance"/> took back.</summary>
    public static void RedoRemittance(CompanyData data, IEnumerable<Remittance> remittances)
    {
        foreach (var remittance in remittances)
        {
            data.Expenses.RestoreRecord(remittance.Expense);
            UsdConversion.Requeue(data, remittance.Expense);
            foreach (var run in remittance.Runs)
                Link(run, remittance.Agency, remittance.Expense.Id);
        }
    }
}
