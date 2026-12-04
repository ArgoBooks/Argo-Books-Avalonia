using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A PDF export that fails part way says so, so it must not leave a half-written PDF behind, or
/// wipe out the file the user chose to replace.
/// </summary>
public class ReportPdfExportTests
{
    [Fact]
    public async Task ExportThatFailsPartWay_LeavesTheFileThatWasThere()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");
        await File.WriteAllTextAsync(path, "earlier report");
        var config = new ReportConfiguration();
        config.Elements.Add(new ChartReportElement());
        var translator = new FailingTranslator();

        try
        {
            using var renderer = new ReportRenderer(config, new CompanyData(), translationProvider: translator);
            renderer.ComputeContinuationPlan();
            translator.Fail = true;

            var exported = await renderer.ExportToPdfAsync(path);

            Assert.False(exported);
            Assert.Equal("earlier report", await File.ReadAllTextAsync(path));
            Assert.DoesNotContain(Directory.GetFiles(Path.GetDirectoryName(path)!), f => f.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Stands in for anything that goes wrong while a page is drawn.</summary>
    private sealed class FailingTranslator : ITranslationProvider
    {
        public bool Fail { get; set; }

        public string Translate(string text) => Fail ? throw new InvalidOperationException("Drawing failed") : text;
    }
}
