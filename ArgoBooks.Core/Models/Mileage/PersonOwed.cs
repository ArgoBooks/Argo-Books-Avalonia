using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Models.Mileage;

/// <summary>A trip with what it is worth, rounded to cents.</summary>
public sealed record PricedTrip(Trip Trip, decimal Amount);

/// <summary>What the company owes one person for the trips they drove in their own car.</summary>
public sealed record PersonOwed(
    string? EmployeeId,
    string Name,
    IReadOnlyList<PricedTrip> Trips,
    IReadOnlyList<Trip> Unpriced)
{
    /// <summary>The distance of the priced trips.</summary>
    public decimal Distance => Trips.Sum(t => t.Trip.Distance);

    public decimal Amount => Trips.Sum(t => t.Amount);
}

/// <summary>The paid fields of a trip, kept so a payment can be undone.</summary>
public sealed record TripPaidState(Trip Trip, string? ExpenseId, string? PayRunId, decimal? Amount);

/// <summary>One payback expense and the trips it paid, with what each trip's paid fields were before.</summary>
public sealed record MileagePayment(Expense Expense, IReadOnlyList<PricedTrip> Trips)
{
    public IReadOnlyList<TripPaidState> Before { get; init; } = [];
}
