namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>A local tax area, such as a city, county or school district, and who collects its tax.</summary>
public record UsLocalArea(
    string Id,
    string State,
    string Name,
    string Kind,
    decimal ResidentRate,
    decimal NonresidentRate,
    string CollectorId,
    string CollectorName);
