namespace ArgoBooks.Core.Models.Mileage;

/// <summary>A trip in a business car, as printed in the mileage PDF.</summary>
public sealed record MileageReportTrip(DateTime Date, string Car, string Driver, string WhereTo, string Purpose, decimal Distance);

/// <summary>A trip in someone's own car; <paramref name="PaidOn"/> is null while it is owed, and <paramref name="Amount"/> is null when it has no rate.</summary>
public sealed record MileageReportPaidTrip(
    DateTime Date, string Car, string WhereTo, string Purpose, decimal Distance, decimal? Amount, DateTime? PaidOn);

public sealed record MileageReportPerson(string Name, IReadOnlyList<MileageReportPaidTrip> Trips);

/// <summary>Everything the mileage PDF prints, copied out of the company data so it can be rendered off the UI thread.</summary>
public sealed record MileageLogReport(
    int Year,
    MileageSummary Summary,
    IReadOnlyList<CarSummary> BusinessCars,
    IReadOnlyList<MileageReportTrip> BusinessTrips,
    IReadOnlyList<MileageReportPerson> People,
    bool ShowCar,
    bool ShowDriver,
    string Currency,
    IReadOnlyList<MileageYear>? Readings = null);
