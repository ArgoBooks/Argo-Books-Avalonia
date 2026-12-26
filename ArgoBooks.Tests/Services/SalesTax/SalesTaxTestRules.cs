using System.Collections.Concurrent;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.SalesTax;

internal static class SalesTaxTestRules
{
    private static readonly ConcurrentDictionary<string, SalesTaxRules> Loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A fresh copy of a made-up rules file from Fixtures/SalesTax, so a test can change it freely.</summary>
    public static SalesTaxRules Fixture(string cc)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "SalesTax", $"{cc}.json");
        return JsonSerializer.Deserialize<SalesTaxRules>(File.ReadAllText(path), SalesTaxRulesFile.Options)
               ?? throw new InvalidOperationException($"Fixture {cc} is empty.");
    }

    /// <summary>A country's real rules, assembled from its folder in the repo; shared between tests, so never change it.</summary>
    public static SalesTaxRules Load(string cc) => Loaded.GetOrAdd(cc, code =>
    {
        string folder = Path.Combine(RepoRoot(), "tools", "ArgoBooks.SalesTaxRules", "Countries", code.ToUpperInvariant());
        return SalesTaxRulesAssembler.Assemble(folder)
               ?? throw new InvalidOperationException($"The rules for {code} are not ready.");
    });

    /// <summary>A fresh assembly of a country's folder in the repo, so a test can change a real file without touching the shared one.</summary>
    public static SalesTaxRules Copy(string cc) =>
        SalesTaxRulesAssembler.Assemble(Path.Combine(RepoRoot(), "tools", "ArgoBooks.SalesTaxRules", "Countries", cc.ToUpperInvariant()))
        ?? throw new InvalidOperationException($"The rules for {cc} are not ready.");

    /// <summary>A rules service holding the named countries' real rules and the three made-up fixtures, with an empty cache.</summary>
    public static SalesTaxRulesService Service(params string[] ccs)
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        IEnumerable<SalesTaxRules> extra = ccs.Select(Load).Concat(new[] { "ZZ", "ZY", "ZB" }.Select(Fixture));
        return new SalesTaxRulesService(new UsCachePlatformService(cache), extra, builtIn: false);
    }

    /// <summary>A rules service holding every file built into the app and the three made-up fixtures, with an empty cache.</summary>
    public static SalesTaxRulesService Every()
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        return new SalesTaxRulesService(new UsCachePlatformService(cache), new[] { "ZZ", "ZY", "ZB" }.Select(Fixture));
    }

    /// <summary>The real US rules with the named states taken out, as a file that holds no agency for a state with a sales tax, plus the three made-up fixtures.</summary>
    public static SalesTaxRulesService UsWithout(params string[] states)
    {
        SalesTaxRules us = Copy("US");
        var agencies = us.Agencies.Where(a => states.Contains(a.Region, StringComparer.OrdinalIgnoreCase)).Select(a => a.Id).ToHashSet();
        us.Agencies.RemoveAll(a => agencies.Contains(a.Id));
        us.Parts.RemoveAll(p => agencies.Contains(p.AgencyId));
        us.Codes.RemoveAll(c => states.Contains(c.Region, StringComparer.OrdinalIgnoreCase));
        us.Thresholds.RemoveAll(t => t.AgencyId is { } id && agencies.Contains(id));
        return With(new[] { us }.Concat(new[] { "ZZ", "ZY", "ZB" }.Select(Fixture)).ToArray());
    }

    /// <summary>A rules service holding only the files given, with an empty cache.</summary>
    public static SalesTaxRulesService With(params SalesTaxRules[] files)
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        return new SalesTaxRulesService(new UsCachePlatformService(cache), files, builtIn: false);
    }

    /// <summary>ZZ with a split home-region code (zz-central + zz-state, 10% each, owed to zz-tax) and an other-region code (zz-inter, 20%, owed to zz-federal), both default.</summary>
    public static SalesTaxRules ZedlandWithHomeRegionCodes()
    {
        SalesTaxRules zz = Fixture("ZZ");
        TaxAgencyRule federal = Fixture("ZZ").Agency("zz-tax")!;
        federal.Id = "zz-federal";
        federal.Name = "Zedland Federal Tax Office";
        zz.Agencies.Add(federal);
        zz.Parts.Add(Part("zz-central", "zz-tax", 10m));
        zz.Parts.Add(Part("zz-state", "zz-tax", 10m));
        zz.Parts.Add(Part("zz-inter", "zz-federal", 20m));
        zz.Code("standard")!.IsDefault = false;
        zz.Codes.Add(new TaxCodeRule
        {
            Id = "inter", Name = "Inter-region {rate}", Treatment = TaxTreatment.Standard, IsDefault = true, Within = TaxCodeRule.OtherRegion,
            Parts = [new CodePartRule { PartId = "zz-inter" }]
        });
        zz.Codes.Add(new TaxCodeRule
        {
            Id = "intra", Name = "Central + state {rate}", Treatment = TaxTreatment.Standard, IsDefault = true, Within = TaxCodeRule.HomeRegion,
            Parts = [new CodePartRule { PartId = "zz-central" }, new CodePartRule { PartId = "zz-state" }]
        });
        return zz;
    }

    public static TaxPartRule Part(string id, string agencyId, decimal percent) => new()
    {
        Id = id,
        Name = id,
        AgencyId = agencyId,
        Rates = [new DatedRate { From = new DateTime(2020, 1, 1), Percent = percent }]
    };

    public static byte[] Bytes(SalesTaxRules rules) => SalesTaxRulesFile.Write(rules);

    /// <summary>The choice for a sale by a business at home in cc, registered with its first agency, to a customer in customerCountry.</summary>
    public static TaxChoice SaleTo(string cc, string customerCountry, DateTime date, bool isService = false)
    {
        SalesTaxRules home = Load(cc);
        var data = new CompanyData();
        data.Settings.Company.Country = home.Name;
        data.Settings.Localization.Currency = home.Currency;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = cc, AgencyId = home.Agencies[0].Id, IsHome = true });
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = customerCountry } });
        SalesTaxRulesService rules = Service(cc);
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(date, "cus-1", null, isService));
    }

    /// <summary>The choice for a sale of a product of the kind by a business at home in cc and its region, registered with the agencies, to a customer at the place.</summary>
    public static TaxChoice KindSale(string cc, string? homeRegion, string[] agencies, string customerCountry, string? customerRegion, string? kind,
        DateTime date, bool isService = false, string? taxNumber = null, params string[] moreFiles)
    {
        SalesTaxRules home = Load(cc);
        var data = new CompanyData();
        data.Settings.Company.Country = home.Name;
        data.Settings.Company.ProvinceState = homeRegion ?? string.Empty;
        data.Settings.Localization.Currency = home.Currency;
        foreach (string agency in agencies)
        {
            string country = moreFiles.Select(Load).FirstOrDefault(f => f.Agency(agency) != null)?.Country ?? cc;
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = agency, Country = country, AgencyId = agency, IsHome = country == cc });
        }

        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = customerCountry, State = customerRegion ?? string.Empty }, TaxNumber = taxNumber });
        data.Products.Add(new Product { Id = "prod-1", Name = "Product", TaxKind = kind });
        SalesTaxRulesService rules = Service([cc, .. moreFiles]);
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(date, "cus-1", "prod-1", isService));
    }

    /// <summary>The combined percent of a rules code's parts on the date.</summary>
    public static decimal PercentOf(SalesTaxRules rules, string codeId, DateTime date) =>
        rules.Code(codeId)!.Parts.Sum(p => rules.Part(p.PartId)!.PercentOn(date) ?? 0m);

    /// <summary>The code of every country folder in the repo whose rules are ready.</summary>
    public static IEnumerable<string> ReadyCountries() =>
        Directory.GetDirectories(Path.Combine(RepoRoot(), "tools", "ArgoBooks.SalesTaxRules", "Countries"))
            .Where(folder => SalesTaxRulesAssembler.Status(folder).State == "ready")
            .Select(folder => Path.GetFileName(folder))
            .Order(StringComparer.Ordinal);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("The tests are not running inside the Argo Books repository.");
    }
}
