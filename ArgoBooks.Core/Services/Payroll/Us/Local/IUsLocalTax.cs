using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Every local tax on wages in one state: its cities, counties, school districts and transit districts. One shared instance serves every pay line, so it keeps no state between calls.</summary>
public interface IUsLocalTax
{
    /// <summary>The two-letter state code, such as "PA".</summary>
    string State { get; }

    /// <summary>False until the state's local rules are built; the engine refuses a pay run that needs it.</summary>
    bool IsImplemented { get; }

    /// <summary>One line per local tax charged this period, coded <c>UsTaxCodes.Local(area.Id)</c> and paid to <c>UsTaxCodes.LocalAgency(area.CollectorId)</c> under the collector's name.</summary>
    IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input);
}

/// <summary>Finds the local tax class for a state.</summary>
public interface IUsLocalTaxSource
{
    /// <summary>The state's class, or null when the app has none for it.</summary>
    IUsLocalTax? For(string state);
}
