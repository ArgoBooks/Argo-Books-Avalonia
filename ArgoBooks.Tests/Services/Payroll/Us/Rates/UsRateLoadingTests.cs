using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

/// <summary>How an edition is written, and how the app loads its editions without holding up a window.</summary>
public class UsRateLoadingTests
{
    [Fact]
    public void AProgramWithNoChosenShareIsWrittenWithoutTheShareField()
    {
        var fixedSplit = new UsProgramRates { Code = "PFL", Name = "Paid family leave", EmployeeRate = 0.004m };
        var chosenSplit = new UsProgramRates { Code = "PFML", Name = "Paid leave", EmployerRate = 0.0044m, EmployeeMaxShare = 0.25m };

        Assert.DoesNotContain("employeeMaxShare", JsonSerializer.Serialize(fixedSplit, UsRateJson.Options), StringComparison.Ordinal);
        Assert.Contains("\"employeeMaxShare\":0.25", JsonSerializer.Serialize(chosenSplit, UsRateJson.Options), StringComparison.Ordinal);
    }
}
