using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>The repo's source editions assembled for tests, without validation so a partly filled edition loads.</summary>
public static class UsTestEditions
{
    private static readonly Dictionary<string, UsPayrollRateTable> Cache = new();

    public static UsPayrollRateTable Load(string fileId = "2026-07")
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(fileId, out var table))
            {
                table = UsEditionAssembler.Assemble(Path.Combine(RepoRoot(), "tools", "ArgoBooks.UsPayrollRates", "Editions", fileId));
                Cache[fileId] = table;
            }

            return table;
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository root was not found above the test assembly.");
    }
}
