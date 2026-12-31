using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>An hourly rate checked against the minimum wage for the employee's age on the pay date.</summary>
/// <param name="Age">The employee's age on the pay date; null when no date of birth is recorded, which is checked against the adult rate.</param>
/// <param name="Minimum">The minimum hourly rate for the age.</param>
/// <param name="HourlyPay">The hourly rate of pay, unrounded.</param>
/// <param name="BoardPerHour">What meals the employer provides count for, per hour worked.</param>
/// <param name="LodgingPerHour">What lodging the employer provides counts for, its weekly allowance over the hours worked a week.</param>
public sealed record IeMinimumWageCheck(int? Age, decimal Minimum, decimal HourlyPay, decimal BoardPerHour, decimal LodgingPerHour)
{
    /// <summary>The hourly rate with board and lodging, which is what the minimum wage is compared with.</summary>
    public decimal Counted => HourlyPay + BoardPerHour + LodgingPerHour;

    public bool IsBelow => Counted < Minimum;
}

/// <summary>The national minimum wage by age, with board and lodging counted, as a review warning rather than a block.</summary>
public static class IeMinimumWage
{
    /// <summary>The age in whole years on the day.</summary>
    public static int Age(DateTime dateOfBirth, DateTime on)
    {
        int age = on.Year - dateOfBirth.Year;
        return on.Date < dateOfBirth.Date.AddYears(age) ? age - 1 : age;
    }

    /// <summary>The minimum hourly rate on the pay date: the band for the age, or the adult rate when no date of birth is recorded.</summary>
    public static decimal MinimumFor(DateTime? dateOfBirth, DateTime payDate, IeWageRates rates)
    {
        IeMinimumWageBand? band = dateOfBirth is { } born
            ? rates.MinimumFor(Age(born, payDate))
            : rates.MinimumWage.MaxBy(b => b.FromAge);
        return band?.Hourly ?? 0m;
    }

    /// <summary>The check of an hourly rate, with meals counted per hour and lodging spread over the hours worked a week.</summary>
    public static IeMinimumWageCheck Check(decimal hourlyPay, decimal hoursPerWeek, bool board, bool lodging, DateTime? dateOfBirth, DateTime payDate, IeWageRates rates)
    {
        int? age = dateOfBirth is { } born ? Age(born, payDate) : null;
        decimal boardPerHour = board ? rates.BoardPerHour : 0m;
        decimal lodgingPerHour = lodging && hoursPerWeek > 0m ? rates.LodgingPerWeek / hoursPerWeek : 0m;
        return new IeMinimumWageCheck(age, MinimumFor(dateOfBirth, payDate, rates), hourlyPay, boardPerHour, lodgingPerHour);
    }

    /// <summary>The review warning for a rate below the minimum, holding the minimum; null when the rate meets it.</summary>
    public static IeNote? Note(string employeeId, IeMinimumWageCheck check) =>
        check.IsBelow ? new IeNote(IeNoteKind.BelowMinimumWage, employeeId, Blocks: false, Amount: check.Minimum) : null;
}
