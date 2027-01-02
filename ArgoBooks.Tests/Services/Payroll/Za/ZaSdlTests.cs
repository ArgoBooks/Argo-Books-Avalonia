using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>SDL of 1% on remuneration after the retirement deduction, to the cent, for a registered business.</summary>
public class ZaSdlTests
{
    private static ZaSdlRates Rates() =>
        (ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition covers 2026-12-24.")).Sdl;

    [Fact]
    public void NaledisLevyIsOnPayAfterHerRetirementDeduction()
    {
        Assert.Equal(683.75m, ZaSdl.ForLine(78_125m, 9_750m, 0m, true, Rates()));
    }

    [Fact]
    public void PietersLevyIsRoundedToTheCent()
    {
        Assert.Equal(267.24m, ZaSdl.ForLine(29_523.75m, 2_800m, 0m, true, Rates()));
    }

    [Fact]
    public void ABusinessThatIsNotRegisteredPaysNoLevy()
    {
        Assert.Equal(0.00m, ZaSdl.ForLine(78_125m, 9_750m, 0m, false, Rates()));
    }

    [Fact]
    public void LearnershipPayIsLeftOut()
    {
        Assert.Equal(30.00m, ZaSdl.ForLine(5_000m, 0m, 2_000m, true, Rates()));
    }
}
