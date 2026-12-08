using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class PremiumTrialServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void IsActive_BeforeEnd_IsTrue() => Assert.True(PremiumTrialService.IsActive(Now.AddHours(1), Now));

    [Fact]
    public void IsActive_AtEndOrWithoutTrial_IsFalse()
    {
        Assert.False(PremiumTrialService.IsActive(Now, Now));
        Assert.False(PremiumTrialService.IsActive(null, Now));
    }

    [Fact]
    public void HasEnded_OnlyAfterARealTrial()
    {
        Assert.True(PremiumTrialService.HasEnded(Now.AddSeconds(-1), Now));
        Assert.False(PremiumTrialService.HasEnded(Now.AddSeconds(1), Now));
        Assert.False(PremiumTrialService.HasEnded(null, Now));
    }

    [Fact]
    public void TrialNow_AClockTurnedBackGainsNoTime()
    {
        Assert.Equal(Now, PremiumTrialService.TrialNow(Now.AddDays(-30), Now));
        Assert.Equal(Now, PremiumTrialService.TrialNow(Now, Now.AddHours(-1)));
        Assert.Equal(Now, PremiumTrialService.TrialNow(Now, null));
        Assert.False(PremiumTrialService.IsActive(Now.AddDays(-1), PremiumTrialService.TrialNow(Now.AddDays(-30), Now)));
    }

    [Fact]
    public void DaysLeft_CountsAPartDayAsOne()
    {
        Assert.Equal(14, PremiumTrialService.DaysLeft(Now.AddDays(14), Now));
        Assert.Equal(1, PremiumTrialService.DaysLeft(Now.AddMinutes(5), Now));
        Assert.Equal(0, PremiumTrialService.DaysLeft(Now.AddMinutes(-5), Now));
        Assert.Equal(0, PremiumTrialService.DaysLeft(null, Now));
    }

    [Fact]
    public void EndsFrom_UsesSecondsLeftOrNullWithoutTrial()
    {
        var running = new PremiumTrialService.TrialStatus { Success = true, HasTrial = true, SecondsLeft = 3600 };
        var ended = new PremiumTrialService.TrialStatus { Success = true, HasTrial = true, SecondsLeft = 0 };
        var none = new PremiumTrialService.TrialStatus { Success = true, HasTrial = false };

        Assert.Equal(Now.AddHours(1), PremiumTrialService.EndsFrom(running, Now));
        Assert.Equal(Now, PremiumTrialService.EndsFrom(ended, Now));
        Assert.Null(PremiumTrialService.EndsFrom(none, Now));
    }
}
