namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>The aggregate method state guides give for a bonus paid on its own check.</summary>
public static class UsStateBonus
{
    /// <summary>The period tax on the earlier regular wages plus the bonus less the tax on those wages, or null unless this pay is only a bonus after earlier regular pay.</summary>
    public static decimal? Aggregate(UsStateWithholdingInput input, Func<decimal, decimal> periodTax)
    {
        if (input.Wages > 0m || input.SupplementalWages <= 0m || input.EarlierRegularWages <= 0m)
        {
            return null;
        }

        return Math.Max(0m, periodTax(input.EarlierRegularWages + input.SupplementalWages) - periodTax(input.EarlierRegularWages));
    }
}
