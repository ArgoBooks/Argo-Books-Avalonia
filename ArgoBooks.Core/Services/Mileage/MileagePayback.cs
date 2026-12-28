using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>Works out what the company owes people who drove their own car, and records paying it back.</summary>
public static class MileagePayback
{
    /// <summary>The name of the expense category and product that hold paid-back mileage. Company data stays in English.</summary>
    public const string ProductName = "Mileage paid back";

    private static readonly string[] Territories = ["YT", "NT", "NU"];

    public static bool IsPaid(CompanyData data, Trip trip)
    {
        if (!string.IsNullOrEmpty(trip.PaidByExpenseId) && data.Expenses.Any(e => e.Id == trip.PaidByExpenseId))
            return true;

        // The run's own lines are the record, so undoing an approval or a void in any order needs no change to the trip.
        return data.PayRuns.Any(r => r.Status == PayRunStatus.Approved
                                     && string.IsNullOrEmpty(r.VoidsPayRunId)
                                     && r.Lines.Any(l => l.MileageTrips.Any(p => p.TripId == trip.Id)));
    }

    /// <summary>When and for how much the trip was paid back, or null while it is owed.</summary>
    public static (DateTime PaidOn, decimal Amount)? PaidDetail(CompanyData data, Trip trip)
    {
        if (!string.IsNullOrEmpty(trip.PaidByExpenseId) && data.Expenses.FirstOrDefault(e => e.Id == trip.PaidByExpenseId) is { } expense)
            return (expense.Date, trip.PaidAmount ?? 0m);

        foreach (var run in data.PayRuns.Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId)))
        {
            var paid = run.Lines.SelectMany(l => l.MileageTrips).FirstOrDefault(p => p.TripId == trip.Id);
            if (paid != null)
                return (run.PayDate, paid.Amount);
        }

        return null;
    }

    public static bool IsOwed(CompanyData data, Trip trip) =>
        MileageLog.CarOf(data, trip) is { Kind: CarKind.Personal } && !IsPaid(data, trip);

    /// <summary>Each person owed for trips dated on or before <paramref name="upTo"/>, by name.</summary>
    public static IReadOnlyList<PersonOwed> Owed(CompanyData data, DateTime upTo)
    {
        var people = data.Trips
            .Select(t => (Trip: t, Car: MileageLog.CarOf(data, t)))
            .Where(x => x.Car is { Kind: CarKind.Personal })
            .GroupBy(x => PersonKey(x.Car!))
            .Select(g => (Cars: g.Select(x => x.Car!).DistinctBy(c => c.Id).ToList(), Trips: g.Select(x => x.Trip).ToList()));

        var result = new List<PersonOwed>();
        foreach (var (cars, trips) in people)
        {
            var owed = trips.Where(t => !IsPaid(data, t) && t.Date.Date <= upTo.Date).ToList();
            if (owed.Count == 0)
                continue;

            var first = cars[0];
            var employeeId = string.IsNullOrEmpty(first.OwnerEmployeeId) ? null : first.OwnerEmployeeId;
            var paid = trips.Where(t => IsPaid(data, t)).ToList();
            var (priced, unpriced) = Price(data, employeeId, owed, paid);
            result.Add(new PersonOwed(employeeId, MileageLog.OwnerName(data, first).Trim(), priced, unpriced));
        }

        return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static PersonOwed? OwedTo(CompanyData data, string employeeId, DateTime upTo) =>
        Owed(data, upTo).FirstOrDefault(p => p.EmployeeId == employeeId);

    /// <summary>Adds one expense for everything the person is owed and marks those trips paid.</summary>
    public static MileagePayment RecordPayment(CompanyData data, PersonOwed person, DateTime date)
    {
        var (productId, _) = EnsureMileageProduct(data);
        var unit = MileageLog.UnitFor(data);
        var count = person.Trips.Count;
        var currency = data.Settings.Localization.Currency;

        var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: date,
            Description: $"Mileage for {person.Name}: {(count == 1 ? "1 trip" : $"{count} trips")}, {MileageLog.FormatDistance(person.Distance, unit)}",
            Total: person.Amount,
            CounterpartyId: null,
            Notes: null,
            OriginalCurrency: currency,
            ProductId: productId));
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);

        var before = person.Trips
            .Select(p => new TripPaidState(p.Trip, p.Trip.PaidByExpenseId, p.Trip.PaidByPayRunId, p.Trip.PaidAmount))
            .ToList();
        var payment = new MileagePayment(expense, person.Trips) { Before = before };
        MarkPaid(payment);
        return payment;
    }

    /// <summary>Puts what the line's employee is owed for trips up to the end of the pay period on the line.</summary>
    public static void FillLine(CompanyData data, PayRun run, PayRunLine line)
    {
        var owed = OwedTo(data, line.EmployeeId, run.PeriodEnd);
        line.Mileage = owed?.Amount ?? 0m;
        line.MileageTrips = owed?.Trips.Select(p => new PaidTripAmount { TripId = p.Trip.Id, Amount = p.Amount }).ToList() ?? [];
    }

    public static void FillPayRun(CompanyData data, PayRun run)
    {
        foreach (var line in run.Lines)
            FillLine(data, run, line);
    }

    public static void ClearMileage(PayRunLine line)
    {
        line.Mileage = 0m;
        line.MileageTrips = [];
    }

    /// <summary>Notes the run on the trips its lines pay, for information only: the lines hold what was paid.</summary>
    public static void MarkPaidByPayRun(CompanyData data, PayRun run)
    {
        // The expense link and its amount stay, so undoing the approval and then restoring a deleted Pay back expense leaves its trips paid.
        foreach (var paid in run.Lines.SelectMany(l => l.MileageTrips))
        {
            if (data.Trips.FirstOrDefault(t => t.Id == paid.TripId) is { } trip)
                trip.PaidByPayRunId = run.Id;
        }
    }

    public static void Undo(CompanyData data, MileagePayment payment)
    {
        data.Expenses.RemoveRecord(payment.Expense);
        UsdConversion.Set(data, UsdConversion.KeyOf(payment.Expense), null);
        foreach (var state in payment.Before)
        {
            state.Trip.PaidByExpenseId = state.ExpenseId;
            state.Trip.PaidByPayRunId = state.PayRunId;
            state.Trip.PaidAmount = state.Amount;
        }
    }

    public static void Redo(CompanyData data, MileagePayment payment)
    {
        data.Expenses.RestoreRecord(payment.Expense);
        UsdConversion.Requeue(data, payment.Expense);
        MarkPaid(payment);
    }

    /// <summary>The expense category and product for paid-back mileage, made when missing and found by id after a rename.</summary>
    public static (string ProductId, string CategoryId) EnsureMileageProduct(CompanyData data)
    {
        var settings = data.Settings;

        // The category stays put when the product moves, since the tax summary treats everything in it as paid-back mileage.
        var category = data.Categories.FirstOrDefault(c => c.Id == settings.MileageCategoryId)
                       ?? data.Categories.FirstOrDefault(c =>
                           c.Type == CategoryType.Expense && string.Equals(c.Name, ProductName, StringComparison.OrdinalIgnoreCase));
        if (category == null)
        {
            category = new Category
            {
                Id = new IdGenerator(data).NextCategoryId(CategoryType.Expense),
                Type = CategoryType.Expense,
                Name = ProductName
            };
            data.Categories.Add(category);
        }
        settings.MileageCategoryId = category.Id;

        var product = data.Products.FirstOrDefault(p => p.Id == settings.MileageProductId)
                      ?? data.Products.FirstOrDefault(p =>
                          p.Type == CategoryType.Expense && string.Equals(p.Name, ProductName, StringComparison.OrdinalIgnoreCase));
        if (product == null)
        {
            product = new Product
            {
                Id = new IdGenerator(data).NextProductId(),
                Name = ProductName,
                ItemType = "Service",
                Type = CategoryType.Expense,
                CategoryId = category.Id,
                TaxRate = 0m,
                TrackInventory = false
            };
            data.Products.Add(product);
        }
        settings.MileageProductId = product.Id;
        return (product.Id, category.Id);
    }

    private static void MarkPaid(MileagePayment payment)
    {
        foreach (var priced in payment.Trips)
        {
            priced.Trip.PaidByExpenseId = payment.Expense.Id;
            priced.Trip.PaidByPayRunId = null;
            priced.Trip.PaidAmount = priced.Amount;
        }
    }

    // The name is compared trimmed and ignoring case so one person typed two ways stays one person.
    internal static string PersonKey(Car car) =>
        string.IsNullOrEmpty(car.OwnerEmployeeId)
            ? "name:" + car.OwnerName.Trim().ToLowerInvariant()
            : "id:" + car.OwnerEmployeeId;

    private static (List<PricedTrip> Priced, List<Trip> Unpriced) Price(
        CompanyData data, string? employeeId, List<Trip> owed, List<Trip> paid)
    {
        var country = data.Settings.Company.Country;
        var canada = CraFormat.IsCanada(country);
        var unitedStates = CraFormat.IsUnitedStates(country);
        var published = canada || unitedStates ? null : MileageRates.CountryRates(country);
        var banded = canada || unitedStates || published != null ? null : MileageRates.BandedRates(country);
        PublishedMileageRates? rates = published != null ? published : banded;
        var logged = MileageLog.UnitFor(data);
        var rateUnit = canada ? DistanceUnit.Kilometres
            : unitedStates ? DistanceUnit.Miles
            : rates?.DistanceUnit ?? logged;

        // The tier limit counts the distance in the tax year of the published rate, in the rate's own unit.
        DateTime TaxYearOf(DateTime date) => rates?.TaxYearStartOn(date) ?? new DateTime(date.Year, 1, 1);
        decimal InRateUnit(Trip trip) => MileageLog.Convert(trip.Distance, logged, rateUnit);

        var priced = new List<PricedTrip>();
        var unpriced = new List<Trip>();
        // Where the authority's limit is per car, each car's distance counts toward its own limit.
        (DateTime Year, string Car) TierKey(Trip trip) => (TaxYearOf(trip.Date), rates?.TierPerCar == true ? trip.CarId : string.Empty);
        var paidByYear = paid.GroupBy(TierKey).ToDictionary(g => g.Key, g => g.Sum(InRateUnit));
        var territory = Territories.Contains(ProvinceOf(data, employeeId));

        foreach (var trip in owed.OrderBy(t => t.Date).ThenBy(t => t.CreatedAt))
        {
            var year = TierKey(trip);
            paidByYear.TryGetValue(year, out var paidSoFar);
            var d = InRateUnit(trip);
            var car = MileageLog.CarOf(data, trip);
            decimal? amount;

            if (canada)
            {
                var rate = MileageRates.CanadaRateOn(trip.Date);
                if (rate == null)
                    amount = null;
                else
                {
                    var extra = territory ? rate.TerritoryExtra : 0m;
                    var first = Math.Clamp(rate.TierLimit - paidSoFar, 0m, d);
                    amount = first * (rate.FirstTier + extra) + (d - first) * (rate.AfterTier + extra);
                }
            }
            else if (unitedStates)
                amount = MileageRates.RateOn(trip.Date) is { } us ? d * us : null;
            else if (published?.RateOn(trip.Date, car?.Fuel) is { } rate)
                amount = rate.Amount(paidSoFar, d);
            else if (banded?.Amount(trip.Date, car?.Size, car?.Fuel, paidSoFar, d) is { } bandedAmount)
                amount = bandedAmount;
            else
                // A trip the authority's table doesn't price, on a date it doesn't reach or in a car it sets no rate for, takes the rate the company typed, in the unit its trips are logged in.
                amount = data.Settings.MileageRate is { } typed ? trip.Distance * typed : null;

            if (amount == null)
            {
                unpriced.Add(trip);
                continue;
            }

            priced.Add(new PricedTrip(trip, Math.Round(amount.Value, 2, MidpointRounding.AwayFromZero)));
            paidByYear[year] = paidSoFar + d;
        }

        return (priced, unpriced);
    }

    // The employee's own province, else the company's, because a person not on payroll has none.
    private static string? ProvinceOf(CompanyData data, string? employeeId)
    {
        var employee = string.IsNullOrEmpty(employeeId) ? null : data.Employees.FirstOrDefault(e => e.Id == employeeId);
        return employee != null
            ? PayrollXml.Upper(employee.Province, 2)
            : PayrollXml.ProvinceCode(data.Settings.Company.ProvinceState, data.Settings.Company.Country);
    }
}
