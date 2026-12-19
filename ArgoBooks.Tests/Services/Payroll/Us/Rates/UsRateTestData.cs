using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

internal static class UsRateTestData
{
    public static UsPayrollRateTable Table(string id = "US-2099-01", int revision = 1, string from = "2099-01-01", string to = "2099-06-30")
    {
        var table = new UsPayrollRateTable
        {
            EditionId = id,
            Revision = revision,
            EffectiveFrom = DateTime.Parse(from),
            EffectiveTo = DateTime.Parse(to),
            FormatVersion = UsPayrollRateTable.CurrentFormatVersion,
            Federal = new UsFederalRates
            {
                Year = 2099,
                SocialSecurity = new UsSocialSecurityRates { Rate = 0.062m, WageBase = 200000m },
                Medicare = new UsMedicareRates { Rate = 0.0145m, AdditionalRate = 0.009m, AdditionalThreshold = 200000m },
                Futa = new UsFutaRates { GrossRate = 0.06m, MaxCredit = 0.054m, WageBase = 7000m, DepositThreshold = 500m },
                Supplemental = new UsSupplementalRates { Rate = 0.22m, HighRate = 0.37m, HighThreshold = 1000000m },
                Deposits = new UsDepositRules { NextDayThreshold = 100000m, QuarterlyDeMinimis = 2500m },
            },
            Deductions = new UsDeductionRules { Year = 2099 },
        };
        UsFederalWithholdingRates w = table.Federal.Withholding;
        w.Form2020.Step1gMarriedJointly = 12900m;
        w.Form2020.Step1gOther = 8600m;
        w.Pre2020.AllowanceAmount = 4300m;
        w.NonresidentAlienAdded.Form2020 = 16100m;
        w.NonresidentAlienAdded.Pre2020 = 11800m;
        List<UsWithholdingBracket> Rows() =>
        [
            new UsWithholdingBracket { Over = 0, TaxBase = 0, Rate = 0 },
            new UsWithholdingBracket { Over = 20000, TaxBase = 0, Rate = 0.10m },
        ];
        foreach (UsFilingStatus status in Enum.GetValues<UsFilingStatus>())
        {
            w.Form2020.Standard[status] = Rows();
            w.Form2020.Step2Checkbox[status] = Rows();
        }

        w.Pre2020.Single = Rows();
        w.Pre2020.Married = Rows();
        table.Collectors.Add(new UsCollector { Id = "PA-PHILA", Name = "Philadelphia" });
        table.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-510101",
            State = "PA",
            Name = "Philadelphia",
            Kind = "eit",
            Family = "pa-eit",
            ResidentRate = 0.0375m,
            NonresidentRate = 0.0344m,
            CollectorId = "PA-PHILA",
        });
        table.Zips["19103"] = ["PA-510101"];
        table.States["PA"] =
        [
            new UsStateRates
            {
                State = "PA",
                Name = "Pennsylvania",
                HasIncomeTax = true,
                Deposits = [new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } }],
                Unemployment = new UsUnemploymentRates { WageBase = 10000m, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
                Withholding = JsonDocument.Parse("""{"rate":0.0307}""").RootElement.Clone(),
            },
        ];
        return table;
    }

    public static byte[] Bytes(UsPayrollRateTable table) => UsRateFile.Write(table);

    /// <summary>The edition gzipped after an edit to its JSON, for a field the model has no property for.</summary>
    public static byte[] BytesEdited(UsPayrollRateTable table, Action<JsonNode> edit)
    {
        JsonNode node = JsonSerializer.SerializeToNode(table, UsRateJson.Options)!;
        edit(node);
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            zip.Write(Encoding.UTF8.GetBytes(node.ToJsonString()));
        }

        return buffer.ToArray();
    }

    public static Func<IEnumerable<(string Name, Func<Stream?> Open)>> Embedded(params UsPayrollRateTable[] tables) =>
        () => tables.Select(t => (UsPayrollRateService.ResourcePrefix + t.EditionId + ".json.gz", (Func<Stream?>)(() => new MemoryStream(Bytes(t)))));
}

internal sealed class UsCachePlatformService(string cachePath) : IPlatformService
{
    public PlatformType Platform => PlatformType.Linux;
    public string GetAppDataPath() => cachePath;
    public string GetCachePath() => cachePath;
    public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
    public bool SupportsFileSystem => true;
    public bool SupportsNativeDialogs => false;
    public bool SupportsBiometrics => false;
    public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
    public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
    public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
    public void StorePasswordForBiometric(string fileId, string password) { }
    public string? GetPasswordForBiometric(string fileId) => null;
    public void ClearPasswordForBiometric(string fileId) { }
    public bool SupportsAutoUpdate => false;
    public int MaxRecentCompanies => 10;
    public string NormalizePath(string path) => path;
    public string CombinePaths(params string[] paths) => Path.Combine(paths);
    public string GetMachineId() => "test-machine-id";
    public StringComparer PathComparer => StringComparer.Ordinal;
}
