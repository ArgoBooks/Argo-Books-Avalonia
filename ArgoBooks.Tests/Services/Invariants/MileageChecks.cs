using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Mileage;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// A mileage trip is paid back once. It is paid by an expense when its PaidByExpenseId names one that exists, or
/// by a pay run when an approved run that is not a reversal lists it, and never by two of these at once. The
/// money paid has to be what the trips were priced at.
/// </summary>
internal static class MileageChecks
{
    public static List<string> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var data = company.Data;
        var livePayRuns = data.PayRuns.Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId)).ToList();

        foreach (var trip in data.Trips)
        {
            var paidBy = new List<string>();
            if (!string.IsNullOrEmpty(trip.PaidByExpenseId) && data.Expenses.Any(e => e.Id == trip.PaidByExpenseId))
                paidBy.Add($"expense {trip.PaidByExpenseId}");
            foreach (var run in livePayRuns.Where(r => r.Lines.Any(l => l.MileageTrips.Any(p => p.TripId == trip.Id))))
                paidBy.Add($"pay run {run.Id}");

            if (paidBy.Count > 1)
                failures.Add($"trip {trip.Id} ({trip.Date:yyyy-MM-dd}, {trip.Distance}) is paid {paidBy.Count} times: {string.Join(" and ", paidBy)}");

            var paid = MileagePayback.IsPaid(data, trip);
            if (paid != (paidBy.Count > 0))
                failures.Add($"trip {trip.Id}: IsPaid says {paid}, but it is paid by [{string.Join(", ", paidBy)}]");
        }

        // An expense that pays trips is worth what it paid for them.
        foreach (var expense in data.Expenses)
        {
            var trips = data.Trips.Where(t => t.PaidByExpenseId == expense.Id).ToList();
            if (trips.Count == 0)
                continue;
            if (trips.Any(t => t.PaidAmount == null))
                failures.Add($"expense {expense.Id} pays trips with no paid amount");
            var worth = trips.Sum(t => t.PaidAmount ?? 0m);
            if (expense.Total != worth)
                failures.Add($"expense {expense.Id} pays {trips.Count} trips: trips add up to {worth}, expense total is {expense.Total}");
        }

        // A pay run's mileage is what its trips were priced at, for trips of that employee's own car.
        foreach (var run in livePayRuns)
        {
            foreach (var line in run.Lines)
            {
                var listed = line.MileageTrips.Sum(p => p.Amount);
                if (line.Mileage != listed)
                    failures.Add($"pay run {run.Id}, {line.EmployeeName}: mileage is {line.Mileage}, its trips add up to {listed}");

                foreach (var paid in line.MileageTrips)
                {
                    var trip = data.Trips.FirstOrDefault(t => t.Id == paid.TripId);
                    var car = trip == null ? null : data.Cars.FirstOrDefault(c => c.Id == trip.CarId);
                    if (trip == null)
                        failures.Add($"pay run {run.Id} pays trip {paid.TripId}, which does not exist");
                    else if (car == null || car.OwnerEmployeeId != line.EmployeeId)
                        failures.Add($"pay run {run.Id} pays {line.EmployeeName} for trip {paid.TripId}, which is in {car?.Name ?? "no car"}");
                }
            }
        }

        return failures;
    }
}
