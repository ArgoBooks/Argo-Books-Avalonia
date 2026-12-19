namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>A local tax area, such as a city, county or school district, and who collects its tax.</summary>
/// <param name="RateText">How the area's rate reads on screen, such as "3.75% resident, 3.44% non-resident".</param>
/// <param name="Retired">True when the edition no longer taxes under this area, so an employee saved with it has to pick again.</param>
public record UsLocalArea(
    string Id,
    string State,
    string Name,
    string Kind,
    decimal ResidentRate,
    decimal NonresidentRate,
    string CollectorId,
    string CollectorName,
    string RateText = "",
    bool Retired = false);
