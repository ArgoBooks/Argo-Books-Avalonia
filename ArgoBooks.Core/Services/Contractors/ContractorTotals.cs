using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services.Contractors;

/// <summary>What one contractor was paid in a tax year, and how many foreign payments still wait on an exchange rate.</summary>
public sealed record ContractorTotal(Supplier Supplier, decimal Amount, int PendingPayments);

/// <summary>Works out each contractor's slip total from the expenses paid to them.</summary>
public static class ContractorTotals
{
    private static readonly PaymentMethod[] UsExcludedMethods =
        [PaymentMethod.CreditCard, PaymentMethod.DebitCard, PaymentMethod.PayPal, PaymentMethod.Stripe, PaymentMethod.Square, PaymentMethod.Razorpay];

    /// <summary>One row per contractor with a counted or pending payment, or a saved amount, in the year, ordered by slip name.</summary>
    public static List<ContractorTotal> ForYear(CompanyData data, int taxYear)
    {
        var unitedStates = CraFormat.IsUnitedStates(data.Settings.Company.Country);
        var contractors = data.Suppliers.Where(s => s.IsContractor).ToList();
        var ids = contractors.Select(s => s.Id).ToHashSet();
        var sums = new Dictionary<string, (decimal Amount, int Pending, bool Seen)>();

        foreach (var (expense, amount) in Payments(data, unitedStates, ids, e => e.CashDate!.Value.Year == taxYear))
        {
            var id = expense.SupplierId!;
            sums.TryGetValue(id, out var sum);
            sums[id] = amount is { } value
                ? (sum.Amount + value, sum.Pending, true)
                : (sum.Amount, sum.Pending + 1, true);
        }

        var rows = new List<ContractorTotal>();
        foreach (var supplier in contractors)
        {
            sums.TryGetValue(supplier.Id, out var sum);
            if (!sum.Seen && SavedAmount(data, supplier.Id, taxYear) == null) continue;
            rows.Add(new ContractorTotal(supplier, Math.Round(sum.Amount, 2, MidpointRounding.AwayFromZero), sum.Pending));
        }

        return rows.OrderBy(r => ContractorDetails.DisplayName(r.Supplier), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The distinct dates of a Canadian company's contractor payments in the year that wait on an exchange rate.</summary>
    public static List<DateTime> PendingDates(CompanyData data, int taxYear)
    {
        if (CraFormat.IsUnitedStates(data.Settings.Company.Country)) return [];

        var ids = data.Suppliers.Where(s => s.IsContractor).Select(s => s.Id).ToHashSet();

        return Payments(data, false, ids, e => e.CashDate!.Value.Year == taxYear)
            .Where(p => p.Amount == null)
            .Select(p => p.Expense.CashDate!.Value.Date)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
    }

    /// <summary>The calendar years with a counted payment to a contractor, newest first.</summary>
    public static List<int> Years(CompanyData data)
    {
        var unitedStates = CraFormat.IsUnitedStates(data.Settings.Company.Country);
        var ids = data.Suppliers.Where(s => s.IsContractor).Select(s => s.Id).ToHashSet();

        return Payments(data, unitedStates, ids, _ => true)
            .Where(p => p.Amount != null)
            .Select(p => p.Expense.CashDate!.Value.Year)
            .Distinct()
            .OrderByDescending(y => y)
            .ToList();
    }

    /// <summary>The amount saved for a contractor and year, or null when none is saved.</summary>
    public static decimal? SavedAmount(CompanyData data, string supplierId, int taxYear) =>
        data.ContractorSlipAmounts.FirstOrDefault(a => a.SupplierId == supplierId && a.TaxYear == taxYear)?.Amount;

    /// <summary>Saves the amount for a contractor and year, replacing any earlier one; null removes it.</summary>
    public static void SaveAmount(CompanyData data, string supplierId, int taxYear, decimal? amount)
    {
        data.ContractorSlipAmounts.RemoveAll(a => a.SupplierId == supplierId && a.TaxYear == taxYear);
        if (amount is { } value)
            data.ContractorSlipAmounts.Add(new ContractorSlipAmount { SupplierId = supplierId, TaxYear = taxYear, Amount = value });
    }

    /// <summary>The paid expenses to the given contractors that are in scope, leaving out pay runs.</summary>
    public static IEnumerable<Expense> PaidTo(CompanyData data, HashSet<string> contractorIds, Func<Expense, bool> inScope)
    {
        var payroll = PayrollBooks.ExpenseIds(data);

        foreach (var e in data.Expenses)
        {
            if (e.SupplierId == null || !contractorIds.Contains(e.SupplierId)) continue;
            if (!e.IsPaid || !inScope(e) || payroll.Contains(e.Id)) continue;
            yield return e;
        }
    }

    // The amount is null while a foreign payment has no exchange rate for its day.
    private static IEnumerable<(Expense Expense, decimal? Amount)> Payments(
        CompanyData data, bool unitedStates, HashSet<string> contractorIds, Func<Expense, bool> inScope)
    {
        foreach (var e in PaidTo(data, contractorIds, inScope))
        {
            if (unitedStates && UsExcludedMethods.Contains(e.PaymentMethod)) continue;

            if (unitedStates)
                yield return (e, e.IsPendingConversion ? null : e.EffectiveSubtotalUSD);
            else
                yield return (e, DisplayCurrency.FromNative(e.Total - e.TaxAmount, e.OriginalCurrency, "CAD", e.CashDate!.Value));
        }
    }
}
