using ArgoBooks.Core.Services;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>Saves the company to a company file and opens the file again, as closing and reopening the app does.</summary>
internal static class ReopenChecks
{
    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    public static async Task<List<string>> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var file = TestTempFolder.New("argo-invariant-") + ".argo";

        var service = Service();
        await service.CreateCompanyAsync(file, "Invariant Company");
        var working = await service.OpenCompanyAsync(file);
        try
        {
            await service.SaveCompanyDataAsync(working, company.Data);
            await service.SaveCompanyAsync(file, working);
        }
        finally
        {
            TryDelete(working);
        }

        var reopened = Service();
        var folder = await reopened.OpenCompanyAsync(file);
        try
        {
            var loaded = await reopened.LoadCompanyDataAsync(folder);

            // Saving stamps the version into the settings, so the original is read after the save.
            failures.AddRange(BooksSnapshot.Differences(BooksSnapshot.Of(company.Data), BooksSnapshot.Of(loaded)));

            var original = ReportChecks.Digest(company);
            var after = ReportChecks.Digest(new RandomCompany
            {
                Seed = company.Seed, Data = loaded, Rates = company.Rates, TaxPercent = company.TaxPercent, Summary = company.Summary
            });
            var changed = original.Except(after).Concat(after.Except(original)).Take(6).ToList();
            if (changed.Count > 0)
                failures.Add($"the reports read differently after reopening: {string.Join("; ", changed)}");
        }
        finally
        {
            TryDelete(folder);
            try { File.Delete(file); } catch (IOException) { }
        }

        return failures;
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
