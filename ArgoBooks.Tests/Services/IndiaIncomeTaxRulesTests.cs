using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>India's income tax rules file: the copy built into the app, the checks every copy passes, and the download that replaces it.</summary>
public class IndiaIncomeTaxRulesTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-income-tax-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
        GC.SuppressFinalize(this);
    }

    private static string BuiltInJson()
    {
        using var stream = typeof(IndiaIncomeTaxRulesService).Assembly.GetManifestResourceStream("ArgoBooks.Core.Resources.IncomeTax.india.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string WithRevision(string json, int revision)
    {
        var rules = JsonSerializer.Deserialize<IndiaIncomeTaxRules>(json)!;
        rules.Revision = revision;
        return JsonSerializer.Serialize(rules);
    }

    [Fact]
    public void BuiltInRules_PassTheChecks_AndCoverBothActs()
    {
        var rules = IndiaIncomeTaxRulesService.BuiltIn();

        Assert.NotNull(rules);
        Assert.Empty(IndiaIncomeTaxRulesValidator.Validate(rules));
        Assert.Equal(1961, rules.YearOf(new DateTime(2025, 6, 1))!.Act);
        var year = rules.YearOf(new DateTime(2027, 3, 31))!;
        Assert.Equal(2025, year.Act);
        Assert.Equal(new DateTime(2027, 8, 31), year.After(year.ReturnDue!.WithoutAudit));
        Assert.Equal(new DateTime(2026, 6, 15), year.Within(year.AdvanceTax.Instalments[0].Due));
        Assert.Equal(new DateTime(2027, 3, 15), year.Within(year.AdvanceTax.PresumptiveDue));
        Assert.Contains("280N", year.Challan, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileThatDropsALineTheAppFillsIn_IsRefused()
    {
        var rules = IndiaIncomeTaxRulesService.BuiltIn()!;
        rules.Forms.Single(f => f.Form == "ITR-4").Lines.RemoveAll(l => l.Code == "INbizAt6");

        Assert.Contains(IndiaIncomeTaxRulesValidator.Validate(rules), p => p.Contains("INbizAt6", StringComparison.Ordinal));
    }

    [Fact]
    public void InstalmentsThatDontReachTheWholeTax_AreRefused()
    {
        var rules = IndiaIncomeTaxRulesService.BuiltIn()!;
        rules.Years[^1].AdvanceTax.Instalments[^1].Percent = 90m;

        Assert.NotEmpty(IndiaIncomeTaxRulesValidator.Validate(rules));
    }

    [Fact]
    public async Task ANewerRevision_ReplacesTheBuiltInRules()
    {
        var service = new IndiaIncomeTaxRulesService(new UsCachePlatformService(_cache));
        var newer = WithRevision(BuiltInJson(), service.Current!.Revision + 1);

        var updated = await new IndiaIncomeTaxRulesUpdateService(service, new Handler(newer)).TryUpdateAsync();

        Assert.True(updated);
        Assert.Equal(IndiaIncomeTaxRulesService.BuiltIn()!.Revision + 1, service.Current!.Revision);
        Assert.True(File.Exists(Path.Combine(_cache, "IncomeTax", IndiaIncomeTaxRulesService.FileName)));
    }

    [Fact]
    public async Task TheSameRevisionOrAFileWithoutAKnownYear_IsNotTaken()
    {
        var service = new IndiaIncomeTaxRulesService(new UsCachePlatformService(_cache));
        var same = BuiltInJson();
        var rules = JsonSerializer.Deserialize<IndiaIncomeTaxRules>(same)!;
        rules.Revision += 5;
        rules.Years.RemoveAt(0);

        Assert.False(await new IndiaIncomeTaxRulesUpdateService(service, new Handler(same)).TryUpdateAsync());
        Assert.False(await new IndiaIncomeTaxRulesUpdateService(service, new Handler(JsonSerializer.Serialize(rules))).TryUpdateAsync());
        Assert.False(Directory.Exists(Path.Combine(_cache, "IncomeTax")));
    }

    private sealed class Handler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
