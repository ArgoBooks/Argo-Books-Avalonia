using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The sample company the app's build makes.</summary>
public class SampleCompanyBuildTests
{
    [Fact]
    public async Task TheAppShipsTheSampleCompanyBuiltFromItsWorkbook()
    {
        var (data, footer) = await OpenShippedSampleAsync();

        Assert.Equal("Sample Company", data.Settings.Company.Name);
        Assert.NotEmpty(data.Revenues);
        Assert.NotEmpty(data.Expenses);
        Assert.NotEmpty(data.Quotes);

        // Stamped with this version, or the app throws the copy away and makes it again on every open.
        Assert.Equal(AppInfo.VersionNumber, footer?.Version);
    }

    private static async Task<(CompanyData Data, FileFooter? Footer)> OpenShippedSampleAsync()
    {
        await using var resource = typeof(App).Assembly.GetManifestResourceStream("ArgoBooks.Resources.SampleCompany.argo");
        Assert.NotNull(resource);

        var dir = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "Sample Company.argo");
            await using (var file = File.Create(path))
            {
                await resource.CopyToAsync(file);
            }

            var footers = new FooterService();
            var files = new FileService(new CompressionService(), footers);
            var footer = await footers.ReadFooterAsync(path);
            var extracted = await files.OpenCompanyAsync(path);
            try
            {
                return (await files.LoadCompanyDataAsync(Directory.GetDirectories(extracted).Single()), footer);
            }
            finally
            {
                Directory.Delete(extracted, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
