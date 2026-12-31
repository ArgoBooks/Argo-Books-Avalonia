using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The pay details of the design's sample staff (section 3.1), with start dates of our own where the design gives none, and the requests for their January 2027 pays.</summary>
internal static class IePayStaff
{
    internal static readonly DateTime Week5Start = new(2027, 1, 23);
    internal static readonly DateTime Week5End = new(2027, 1, 29);
    internal static readonly DateTime January = new(2027, 1, 1);
    internal static readonly DateTime JanuaryEnd = new(2027, 1, 31);
    internal static readonly DateTime PayDate = new(2027, 1, 29);

    internal static Employee Aoife() => Salaried("EMP-AOIFE", "Aoife", "Brennan", PayFrequency.Monthly, 60_000m, new DateTime(2019, 5, 1), ie => ie.Director = IeDirector.Proprietary);

    internal static Employee Cian() => Salaried("EMP-CIAN", "Cian", "Murphy", PayFrequency.Monthly, 45_000m, new DateTime(2020, 2, 3), ie => ie.ContractedHoursPerWeek = 39m);

    internal static Employee Siobhan() => Salaried("EMP-SIOBHAN", "Siobhán", "Walsh", PayFrequency.Weekly, 33_800m, new DateTime(2021, 9, 6),
        ie =>
        {
            ie.DateOfBirth = new DateTime(1995, 6, 14);
            ie.ContractedHoursPerWeek = 39m;
        });

    internal static Employee Tomas() => Salaried("EMP-TOMAS", "Tomás", "Byrne", PayFrequency.Weekly, 29_120m, new DateTime(2023, 4, 3),
        ie => ie.Leaving = new IeLeaving { LastDay = new DateTime(2027, 1, 29), Reason = IeLeavingReason.Resigned, UntakenLeaveDays = 3m });

    internal static Employee Niamh() => Salaried("EMP-NIAMH", "Niamh", "Kelly", PayFrequency.Monthly, 36_000m, new DateTime(2027, 1, 11));

    internal static Employee Darragh()
    {
        Employee darragh = Salaried("EMP-DARRAGH", "Darragh", "O'Connor", PayFrequency.Weekly, 15.50m, new DateTime(2025, 6, 2),
            ie =>
            {
                ie.DateOfBirth = new DateTime(2006, 3, 2);
                ie.ContractedHoursPerWeek = 24m;
                ie.WorkingDaysPerWeek = 3m;
            });
        darragh.PayType = PayType.Hourly;
        return darragh;
    }

    /// <summary>The week 5 request, Saturday 23 to Friday 29 January 2027.</summary>
    internal static IePayRequest Weekly(Employee employee, IePayLine? entered = null) =>
        new(employee, entered ?? new IePayLine(), PayFrequency.Weekly, Week5Start, Week5End, PayDate, IeTestRates.Edition2027());

    /// <summary>The January 2027 monthly request, paid on Friday 29 January.</summary>
    internal static IePayRequest Monthly(Employee employee, IePayLine? entered = null) =>
        new(employee, entered ?? new IePayLine(), PayFrequency.Monthly, January, JanuaryEnd, PayDate, IeTestRates.Edition2027());

    /// <summary>A recorded earlier pay holding only its pay lines.</summary>
    internal static IeDatedLine Paid(DateTime payDate, params (IePayItemKind Kind, decimal Amount)[] items) =>
        new(payDate, new IePayLine { Items = [.. items.Select(i => new IePayItemLine { Kind = i.Kind, Name = i.Kind.ToString(), Amount = i.Amount })] });

    private static Employee Salaried(string id, string first, string family, PayFrequency frequency, decimal rate, DateTime start, Action<IeEmployee>? more = null)
    {
        var ie = new IeEmployee
        {
            FirstName = first,
            FamilyName = family,
            Salaries = [new IeSalary { From = start, Amount = rate }],
        };
        more?.Invoke(ie);
        return new Employee
        {
            Id = id,
            Name = $"{first} {family}",
            PayType = PayType.Salary,
            PayFrequency = frequency,
            PayRate = rate,
            StartDate = start,
            Province = string.Empty,
            Ie = ie,
        };
    }
}
