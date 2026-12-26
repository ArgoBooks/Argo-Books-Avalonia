using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>The state withholding deposit choices Payroll setup offers and the one in force, shared so the setup window and the due dates always agree.</summary>
public static class UsStateDeposits
{
    private static readonly IReadOnlyList<UsDepositFrequency> Common =
        [UsDepositFrequency.Semiweekly, UsDepositFrequency.Monthly, UsDepositFrequency.Quarterly, UsDepositFrequency.Annually];

    /// <summary>The edition's frequencies for the state, or the four common ones when it gives none, so a state always has a choice.</summary>
    public static IReadOnlyList<UsDepositFrequency> Choices(UsStateRates? rates)
    {
        var offered = rates?.Deposits.Select(d => d.Frequency).Distinct().ToList() ?? [];
        return offered.Count > 0 ? offered : Common;
    }

    /// <summary>The saved frequency while the state offers it, else Monthly, else the state's first choice.</summary>
    public static UsDepositFrequency Choose(UsStateRates? rates, UsStateAccount? saved)
    {
        var choices = Choices(rates);
        if (saved != null && choices.Contains(saved.DepositFrequency))
            return saved.DepositFrequency;
        return choices.Contains(UsDepositFrequency.Monthly) ? UsDepositFrequency.Monthly : choices[0];
    }
}
