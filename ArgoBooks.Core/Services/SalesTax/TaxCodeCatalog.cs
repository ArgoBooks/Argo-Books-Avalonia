using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One part of a code as it stands on a date: who it is owed to and at what rate.</summary>
public record ResolvedPart(string AgencyId, string PartId, string Name, decimal Percent, decimal ClaimableShare);

/// <summary>A tax code as it stands on a date, with its name filled in and each part's rate and agency.</summary>
public record ResolvedTaxCode(
    string Id,
    string Name,
    TaxTreatment Treatment,
    string Country,
    string? Region,
    IReadOnlyList<ResolvedPart> Parts,
    string? InvoiceNote,
    decimal? ExemptPerItem = null,
    bool NoTaxMention = false)
{
    /// <summary>The combined percent of the parts.</summary>
    public decimal Percent => Parts.Sum(p => p.Percent);
}

/// <summary>The tax codes a company can use: those of the rules files it is registered under, and its own custom codes.</summary>
public class TaxCodeCatalog(CompanyData data, SalesTaxRulesService? rules = null)
{
    /// <summary>Starts the id of a code or agency the company made itself.</summary>
    public const string CustomPrefix = "custom:";

    /// <summary>Joins a product kind code to the owner's code whose local rate it keeps, as in US:tn-groceries+custom:abc.</summary>
    public const char LocalJoin = '+';

    /// <summary>The id of a product kind code charged with the local part of the owner's code.</summary>
    public static string WithLocalTax(string kindCodeId, string ownerCodeId) => kindCodeId + LocalJoin + ownerCodeId;

    /// <summary>Whether a saved code id is the code, or a kind code charged with that code's local part.</summary>
    public static bool Names(string? savedId, string codeId) =>
        savedId == codeId || (savedId != null && savedId.EndsWith(LocalJoin + codeId, StringComparison.Ordinal));

    /// <summary>The kind code a joined id starts with, or the id itself.</summary>
    public static string KindPart(string codeId) => codeId.IndexOf(LocalJoin) is var join and > 0 ? codeId[..join] : codeId;

    /// <summary>The share of a new custom part's tax that can be claimed back: 0 where the country's tax is a sales tax, otherwise 1.</summary>
    public static decimal DefaultClaimableShare(string? country)
    {
        return TaxSystems.For(Countries.Find(country)?.Name) == TaxSystem.SalesTax ? 0m : 1m;
    }

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;
    private Dictionary<(string?, DateTime), ResolvedTaxCode?>? _known;

    /// <summary>A copy that resolves each code once for each date, for a report that reads many records while the codes stay as they are.</summary>
    public TaxCodeCatalog Remembering() => new(data, _rules) { _known = [] };

    /// <summary>The code with the rates in force on the date, or null when no code has that id.</summary>
    public ResolvedTaxCode? Resolve(string? codeId, DateTime date)
    {
        if (_known == null)
            return ResolveNow(codeId, date);

        if (!_known.TryGetValue((codeId, date), out var known))
            _known[(codeId, date)] = known = ResolveNow(codeId, date);
        return known;
    }

    private ResolvedTaxCode? ResolveNow(string? codeId, DateTime date)
    {
        if (string.IsNullOrWhiteSpace(codeId))
        {
            return null;
        }

        if (data.TaxCodes.FirstOrDefault(c => c.Id == codeId) is { } custom)
        {
            return Resolve(custom);
        }

        int join = codeId.IndexOf(LocalJoin);
        if (join > 0)
        {
            return ResolveWithLocal(codeId, codeId[..join], codeId[(join + 1)..], date);
        }

        int colon = codeId.IndexOf(':');
        if (colon <= 0 || codeId.StartsWith(CustomPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        SalesTaxRules? file = _rules.For(codeId[..colon]);
        TaxCodeRule? code = file?.Code(codeId[(colon + 1)..]);
        return file == null || code == null ? null : Resolve(file, code, date);
    }

    public IReadOnlyList<ResolvedTaxCode> ForSales(DateTime date) => List(date, c => c.ForSales);

    public IReadOnlyList<ResolvedTaxCode> ForPurchases(DateTime date) => List(date, c => c.ForPurchases);

    /// <summary>The rules files of the home country and every country the company is registered in, home first.</summary>
    private IEnumerable<SalesTaxRules> Files()
    {
        IEnumerable<string?> countries = new[] { data.Settings.Company.Country }
            .Concat(data.Settings.Company.SalesTaxRegistrations.Select(r => r.Country));
        return countries
            .Select(_rules.For)
            .OfType<SalesTaxRules>()
            .DistinctBy(r => r.Country);
    }

    private List<ResolvedTaxCode> List(DateTime date, Func<TaxCodeRule, bool> use) =>
        Files()
            .SelectMany(file => file.Codes.Where(use).Select(code => Resolve(file, code, date)))
            .Concat(data.TaxCodes.Select(Resolve))
            .ToList();

    private ResolvedTaxCode Resolve(SalesTaxRules file, TaxCodeRule code, DateTime date)
    {
        string? homeRegion = HomeRegion(file);
        var parts = new List<ResolvedPart>();
        foreach (CodePartRule codePart in code.Parts)
        {
            if (file.Part(codePart.PartId) is not { } part)
            {
                continue;
            }

            parts.Add(new ResolvedPart(AgencyOf(part, homeRegion), part.Id, part.Name, part.PercentOn(date) ?? 0m,
                codePart.ClaimableShare ?? part.ClaimableShare));
        }

        return new ResolvedTaxCode($"{file.Country}:{code.Id}", TaxCodeNames.Resolve(file, code, date), code.Treatment,
            file.Country, code.Region, parts, code.InvoiceNote, code.ExemptPerItem, code.NoTaxMention);
    }

    /// <summary>A kind code with the local part of the owner's code added, or the kind code alone once the owner's code is gone.</summary>
    private ResolvedTaxCode? ResolveWithLocal(string codeId, string kindId, string ownerId, DateTime date)
    {
        int colon = kindId.IndexOf(':');
        SalesTaxRules? file = colon > 0 ? _rules.For(kindId[..colon]) : null;
        TaxCodeRule? kind = file?.Code(kindId[(colon + 1)..]);
        if (file == null || kind == null)
        {
            return null;
        }

        ResolvedTaxCode kindCode = Resolve(file, kind, date);
        List<ResolvedPart> local = data.TaxCodes.FirstOrDefault(c => c.Id == ownerId) is { } owner ? LocalParts(file, kind, kindCode, owner, date) : [];
        return kindCode with
        {
            Id = codeId,
            Name = TaxCodeNames.Resolve(file, kind, date, local.Sum(p => p.Percent)),
            Parts = kindCode.Parts.Concat(local).ToList()
        };
    }

    /// <summary>The parts of the owner's code beyond the state's general rate: parts owed to a local agency, and whatever the parts owed to the state hold above its rate.</summary>
    public List<ResolvedPart> LocalParts(SalesTaxRules file, TaxCodeRule kind, ResolvedTaxCode kindCode, TaxCode owner, DateTime date)
    {
        TaxCodeRule? general = file.Codes.Where(c => c.IsDefault && c.ForSales && c.Region == kind.Region).OrderBy(c => c.Supply != null).FirstOrDefault();
        ResolvedTaxCode? state = general == null ? null : Resolve(file, general, date);
        decimal stateRate = state?.Percent ?? 0m;
        HashSet<string> stateAgencies = kindCode.Parts.Concat(state?.Parts ?? []).Select(p => p.AgencyId).ToHashSet();

        List<ResolvedPart> own = owner.Parts.Select(p => new ResolvedPart(p.AgencyId, p.Id, p.Name, p.Percent, p.ClaimableShare)).ToList();
        List<ResolvedPart> owedToState = own.Where(p => stateAgencies.Contains(p.AgencyId)).ToList();
        List<ResolvedPart> local = own.Where(p => !stateAgencies.Contains(p.AgencyId)).ToList();

        // A code owed only to agencies the owner made holds the state's rate too, so it is split as if owed to the state.
        if (owedToState.Count == 0 && own.Count > 0 && own.All(p => p.AgencyId.StartsWith(CustomPrefix, StringComparison.Ordinal)))
        {
            owedToState = own;
            local = [];
        }

        // A part at exactly the state's rate is the state's own, so the owner's other parts are the local ones; one part holding both keeps only what lies above the state's rate.
        if (owedToState.FirstOrDefault(p => p.Percent == stateRate) is { } stateOwn)
        {
            local.InsertRange(0, owedToState.Where(p => !ReferenceEquals(p, stateOwn)));
        }
        else if (owedToState.Count > 0 && owedToState.Sum(p => p.Percent) - stateRate is var above and > 0)
        {
            ResolvedPart first = owedToState[0];
            local.Insert(0, first with { PartId = first.PartId + "-local", Name = LocalPartName, Percent = above });
        }

        return local.Where(p => p.Percent != 0).ToList();
    }

    /// <summary>The name of the local share taken out of an owner's part that holds the state and local rates together.</summary>
    public const string LocalPartName = "Local sales tax";

    private static ResolvedTaxCode Resolve(TaxCode code) =>
        new(code.Id, code.Name, code.Treatment, code.Country, code.Region,
            code.Parts.Select(p => new ResolvedPart(p.AgencyId, p.Id, p.Name, p.Percent, p.ClaimableShare)).ToList(),
            null);

    /// <summary>The agency a part is owed to by a business based in the region, such as Revenu Québec for GST in Quebec.</summary>
    public static string AgencyOf(TaxPartRule part, string? homeRegion)
    {
        if (homeRegion == null || part.AgencyForHomeRegion == null)
        {
            return part.AgencyId;
        }

        return part.AgencyForHomeRegion
            .FirstOrDefault(kv => string.Equals(kv.Key, homeRegion, StringComparison.OrdinalIgnoreCase))
            .Value ?? part.AgencyId;
    }

    // The home region only changes the agency for a company based in the file's own country.
    private string? HomeRegion(SalesTaxRules file) =>
        _rules.For(data.Settings.Company.Country)?.Country == file.Country
            ? RegionCodes.Normalize(data.Settings.Company.Country, data.Settings.Company.ProvinceState)
            : null;
}
