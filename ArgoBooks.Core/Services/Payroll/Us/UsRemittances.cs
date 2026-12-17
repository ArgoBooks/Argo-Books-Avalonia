using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>What one US agency is owed across unpaid pay runs, and when it falls due.</summary>
public sealed record UsAgencyOwed(string AgencyId, string AgencyName, decimal Amount, DateTime DueDate, IReadOnlyList<PayRun> Runs);

/// <summary>What the company owes each US tax agency, and recording that it was paid.</summary>
public static class UsRemittances
{
    public const string FutaAgencyId = "irs-futa";
    private const string FutaCode = "futa";
    private const string IrsAgencyId = "irs";

    /// <summary>The key a tax line is paid under: FUTA is its own payment, apart from the IRS deposit.</summary>
    internal static string KeyOf(UsTaxLine tax) =>
        tax.Code == FutaCode && tax.AgencyId == IrsAgencyId ? FutaAgencyId : tax.AgencyId;

    private static string NameOf(string key, UsTaxLine tax) =>
        key == FutaAgencyId ? "IRS (FUTA)" : tax.AgencyName;

    /// <summary>What each agency is owed for approved runs paid by <paramref name="asOf"/>, soonest due first.</summary>
    public static IReadOnlyList<UsAgencyOwed> Owed(CompanyData data, DateTime asOf)
    {
        var setup = data.Settings.Company.UsPayroll;
        var groups = new Dictionary<string, (string Name, decimal Amount, DateTime Due, List<PayRun> Runs)>();

        foreach (var run in data.PayRuns)
        {
            if (run.Status != PayRunStatus.Approved || run.VoidsPayRunId is { Length: > 0 } || run.PayDate.Date > asOf.Date)
                continue;

            var perAgency = new Dictionary<string, (string Name, decimal Amount)>();
            foreach (var tax in run.Lines.Where(l => l.Us != null).SelectMany(l => l.Us!.Taxes))
            {
                var key = KeyOf(tax);
                if (string.IsNullOrEmpty(key) || run.UsRemittanceExpenseIds?.ContainsKey(key) == true)
                    continue;
                perAgency.TryGetValue(key, out var current);
                perAgency[key] = (NameOf(key, tax), current.Amount + tax.Employee + tax.Employer);
            }

            foreach (var (key, part) in perAgency)
            {
                if (part.Amount == 0m)
                    continue;
                var due = DueDate(key, run.PayDate, setup);
                if (groups.TryGetValue(key, out var group))
                {
                    group.Runs.Add(run);
                    groups[key] = (group.Name, group.Amount + part.Amount, due < group.Due ? due : group.Due, group.Runs);
                }
                else
                {
                    groups[key] = (part.Name, part.Amount, due, [run]);
                }
            }
        }

        return groups
            .Where(g => g.Value.Amount > 0m)
            .Select(g => new UsAgencyOwed(g.Key, g.Value.Name, g.Value.Amount, g.Value.Due, g.Value.Runs))
            .OrderBy(o => o.DueDate).ThenBy(o => o.AgencyName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Records paying <paramref name="owed"/> as an expense and marks each run's share as paid.</summary>
    public static Expense Record(CompanyData data, UsAgencyOwed owed, DateTime paidOn)
    {
        var currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "USD" : data.Settings.Localization.Currency;
        var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: paidOn,
            Description: $"Payroll remittance - {owed.AgencyName}",
            Total: owed.Amount,
            CounterpartyId: null,
            Notes: $"Taxes withheld and employer taxes for pay runs {string.Join(", ", owed.Runs.Select(r => r.Id))}.",
            OriginalCurrency: currency));
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, paidOn));
        data.Expenses.Add(expense);

        foreach (var run in owed.Runs)
            (run.UsRemittanceExpenseIds ??= [])[owed.AgencyId] = expense.Id;
        return expense;
    }

    /// <summary>Takes back what <see cref="Record"/> recorded.</summary>
    public static void Undo(CompanyData data, UsAgencyOwed owed, Expense expense)
    {
        data.Expenses.RemoveRecord(expense);
        UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        foreach (var run in owed.Runs)
        {
            run.UsRemittanceExpenseIds?.Remove(owed.AgencyId);
            if (run.UsRemittanceExpenseIds is { Count: 0 })
                run.UsRemittanceExpenseIds = null;
        }
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, UsAgencyOwed owed, Expense expense)
    {
        data.Expenses.RestoreRecord(expense);
        UsdConversion.Requeue(data, expense);
        foreach (var run in owed.Runs)
            (run.UsRemittanceExpenseIds ??= [])[owed.AgencyId] = expense.Id;
    }

    /// <summary>When the tax from a pay run paid on <paramref name="payDate"/> must reach the agency.</summary>
    public static DateTime DueDate(string agencyId, DateTime payDate, UsPayrollSetup? setup)
    {
        if (agencyId == IrsAgencyId)
        {
            if (setup?.FilesForm944 == true)
                return new DateTime(payDate.Year + 1, 1, 31);
            return setup?.IrsDepositSchedule == UsIrsDepositSchedule.Semiweekly ? Semiweekly(payDate) : NextMonth15(payDate);
        }

        if (agencyId.StartsWith("state:", StringComparison.Ordinal))
        {
            var state = agencyId["state:".Length..];
            var frequency = setup?.States.FirstOrDefault(s => s.State == state)?.DepositFrequency ?? UsDepositFrequency.Monthly;
            return frequency switch
            {
                UsDepositFrequency.Semiweekly => Semiweekly(payDate),
                UsDepositFrequency.Quarterly => AfterQuarter(payDate),
                UsDepositFrequency.Annually => new DateTime(payDate.Year + 1, 1, 31),
                _ => NextMonth15(payDate),
            };
        }

        // FUTA, state unemployment and local taxes are all paid quarterly.
        return AfterQuarter(payDate);
    }

    private static DateTime NextMonth15(DateTime payDate)
    {
        var next = payDate.AddMonths(1);
        return new DateTime(next.Year, next.Month, 15);
    }

    private static DateTime AfterQuarter(DateTime payDate)
    {
        var quarterEnd = new DateTime(payDate.Year, (payDate.Month - 1) / 3 * 3 + 3, 1);
        var after = quarterEnd.AddMonths(1);
        return new DateTime(after.Year, after.Month, DateTime.DaysInMonth(after.Year, after.Month));
    }

    private static DateTime Semiweekly(DateTime payDate)
    {
        var day = payDate.Date;
        var target = day.DayOfWeek is DayOfWeek.Wednesday or DayOfWeek.Thursday or DayOfWeek.Friday ? DayOfWeek.Wednesday : DayOfWeek.Friday;
        var ahead = ((int)target - (int)day.DayOfWeek + 7) % 7;
        return day.AddDays(ahead == 0 ? 7 : ahead);
    }
}
