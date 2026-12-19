using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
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

    [Fact]
    public async Task TheFirstLoadChecksACachedCorrectionInTheBackgroundOnce()
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-us-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(cache, "PayrollUs"));
        File.WriteAllBytes(Path.Combine(cache, "PayrollUs", "2099-01.json.gz"), UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));
        using var check = new ManualResetEventSlim();
        try
        {
            int checks = 0;
            var rates = new UsPayrollRateService(new UsCachePlatformService(cache), UsRateTestData.Embedded(UsRateTestData.Table(revision: 1)),
                table =>
                {
                    Interlocked.Increment(ref checks);
                    check.Wait(TimeSpan.FromSeconds(10));
                    return UsPayrollRateValidator.Validate(table);
                });
            Assert.False(rates.IsLoaded);

            Task first = rates.LoadAsync();
            Task second = rates.LoadAsync();

            // The check is still waiting, so a load that ran on the caller's thread would have finished by now.
            Assert.False(first.IsCompleted);
            Assert.False(rates.IsLoaded);

            check.Set();
            await Task.WhenAll(first, second);

            Assert.True(rates.IsLoaded);
            Assert.Equal(1, checks);
            Assert.Equal(5, rates.GetEdition("US-2099-01")?.Revision);
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }
}
