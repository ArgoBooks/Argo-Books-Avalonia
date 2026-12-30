using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Works out the Skills Development Levy, which the employer pays on every employee's wages, foreigners' included, and never takes from pay.</summary>
public static class SgSdl
{
    /// <summary>The levy on one employee's total wages for the month, rounded half up to the cent and kept between the edition's minimum and maximum; nothing without wages.</summary>
    public static decimal ForEmployee(SgSdlRates sdl, decimal totalWages)
    {
        if (totalWages <= 0m)
            return 0m;

        decimal levy = Math.Round(Math.Min(totalWages, sdl.WageCap) * sdl.RatePercent / 100m, 2, MidpointRounding.AwayFromZero);
        return Math.Max(sdl.Minimum, Math.Min(sdl.Maximum, levy));
    }

    /// <summary>What CPF Board takes for the month's levy: the employees' amounts added together, rounded down to the dollar.</summary>
    public static decimal Payable(decimal total) => Math.Floor(total);
}
