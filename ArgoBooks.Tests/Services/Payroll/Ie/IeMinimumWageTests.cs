using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The 2027 minimum wage by age with board and lodging counted (design 4.12, S.I. No. 533 of 2026), as a warning and never a block.</summary>
public class IeMinimumWageTests
{
    private static readonly DateTime PayDate = new(2027, 1, 29);

    private static IeWageRates Wages => IeTestRates.Edition2027().Wages;

    [Theory]
    [InlineData(2006, 3, 2, 1494)]
    [InlineData(2007, 6, 1, 1345)]
    [InlineData(2008, 2, 1, 1195)]
    [InlineData(2009, 12, 31, 1046)]
    public void TheMinimum_GoesByTheAgeOnThePayDate(int year, int month, int day, int expectedCents)
    {
        Assert.Equal(expectedCents / 100m, IeMinimumWage.MinimumFor(new DateTime(year, month, day), PayDate, Wages));
    }

    [Fact]
    public void ABirthday_MovesTheEmployeeUpABandOnTheDay()
    {
        DateTime born = new(2008, 2, 1);

        Assert.Equal(18, IeMinimumWage.Age(born, new DateTime(2027, 1, 31)));
        Assert.Equal(19, IeMinimumWage.Age(born, new DateTime(2027, 2, 1)));
        Assert.Equal(13.45m, IeMinimumWage.MinimumFor(born, new DateTime(2027, 2, 1), Wages));
    }

    [Fact]
    public void NoDateOfBirth_IsCheckedAgainstTheAdultRate()
    {
        Assert.Equal(14.94m, IeMinimumWage.MinimumFor(null, PayDate, Wages));
        Assert.Null(IeMinimumWage.Check(14m, 39m, false, false, null, PayDate, Wages).Age);
    }

    [Fact]
    public void Darragh_At15_50_IsAboveTheAdultMinimum()
    {
        IeMinimumWageCheck check = IeMinimumWage.Check(15.50m, 24m, false, false, new DateTime(2006, 3, 2), PayDate, Wages);

        Assert.Equal((20, 14.94m, false), (check.Age, check.Minimum, check.IsBelow));
        Assert.Null(IeMinimumWage.Note("EMP-DARRAGH", check));
    }

    [Fact]
    public void Board_CountsAt1_34AnHour()
    {
        Assert.False(IeMinimumWage.Check(13.70m, 39m, board: true, lodging: false, null, PayDate, Wages).IsBelow);
        Assert.True(IeMinimumWage.Check(13.50m, 39m, board: true, lodging: false, null, PayDate, Wages).IsBelow);
    }

    [Fact]
    public void Lodging_Counts35_28AWeek_OverTheHoursWorked()
    {
        IeMinimumWageCheck below = IeMinimumWage.Check(14.00m, 39m, board: false, lodging: true, null, PayDate, Wages);
        IeMinimumWageCheck above = IeMinimumWage.Check(14.10m, 39m, board: false, lodging: true, null, PayDate, Wages);

        // 35.28 over 39 hours is 0.90 an hour.
        Assert.Equal(0.9046m, Math.Round(below.LodgingPerHour, 4));
        Assert.True(below.IsBelow);
        Assert.False(above.IsBelow);
    }

    [Fact]
    public void ARateBelowTheMinimum_IsAWarning()
    {
        IeMinimumWageCheck check = IeMinimumWage.Check(11.00m, 20m, false, false, new DateTime(2008, 2, 1), PayDate, Wages);

        IeNote note = IeMinimumWage.Note("EMP-1", check)!;

        Assert.Equal((IeNoteKind.BelowMinimumWage, "EMP-1", false, 11.95m), (note.Kind, note.EmployeeId, note.Blocks, note.Amount));
    }

    [Fact]
    public void TheMinimumItself_IsNotBelow()
    {
        Assert.False(IeMinimumWage.Check(14.94m, 39m, false, false, null, PayDate, Wages).IsBelow);
    }
}
