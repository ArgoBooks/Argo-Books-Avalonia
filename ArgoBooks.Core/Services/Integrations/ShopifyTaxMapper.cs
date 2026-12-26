using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>An order's tax in Argo Books terms: the code of its largest tax, its parts by agency, where it is taxed, each line's code and the codes made for it.</summary>
public record ShopifyTaxResult(string? CodeId, List<RecordedTaxPart> Parts, SupplyPlace Place, IReadOnlyList<string?> LineCodeIds, List<TaxCode> NewCodes);

/// <summary>Turns the tax lines Shopify charged on an order into tax codes and parts owed to each agency, keeping Shopify's amounts.</summary>
public class ShopifyTaxMapper(CompanyData data, TaxCodeCatalog catalog, TaxCodeChooser chooser, SalesTaxRulesService? rules = null)
{
    private const decimal RateTolerance = 0.001m;

    private const string UnitedStates = "US";

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;

    private sealed record Charge(decimal Taxable, IReadOnlyList<ShopifyTaxLine> TaxLines);

    /// <summary>The charges with one set of tax lines; a group with no tax lines has no code until one is needed.</summary>
    private sealed class Group(string? codeId, IReadOnlyList<ResolvedPart> paired)
    {
        public string? CodeId { get; } = codeId;

        public IReadOnlyList<ResolvedPart> Paired { get; } = paired;

        public decimal Tax { get; set; }
    }

    public ShopifyTaxResult Map(ShopifyOrder order, DateTime date, string? customerId)
    {
        SupplyPlace home = BlocDistanceSales.HomePlace(data, _rules);
        SupplyPlace place = BlocDistanceSales.PlaceOf(new Address { Country = order.Country ?? string.Empty, State = order.Region ?? string.Empty }, home, _rules)
                            ?? home;
        TaxChoice choice = chooser.ForSale(new SaleContext(date, customerId, null, false, Place: place));
        var newCodes = new List<TaxCode>();

        List<Charge> charges = order.Lines
            .Select(l => ChargeOf(l.UnitPrice * l.Quantity - l.Discount, l.TaxLines, order))
            .ToList();
        // Shopify's shipping price is before any shipping discount, which is the part of the order's discount that no line carries.
        long shippingDiscount = Math.Max(0, order.Discount - order.Lines.Sum(l => l.Discount));
        Charge shipping = ChargeOf(Math.Max(0, order.Shipping - shippingDiscount), order.ShippingTaxLines, order);
        if (shipping.Taxable != 0 || shipping.TaxLines.Count > 0)
        {
            charges.Add(shipping);
        }

        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        var groupOrder = new List<Group>();
        var chargeGroups = new List<Group>();
        var parts = new List<RecordedTaxPart>();
        foreach (Charge charge in charges)
        {
            string signature = string.Join("\n", charge.TaxLines.Select(l => Invariant($"{l.Title}\t{l.RatePercent}")));
            if (!groups.TryGetValue(signature, out Group? group))
            {
                group = charge.TaxLines.Count == 0
                    ? new Group(null, [])
                    : TaxedGroup(charge.TaxLines, choice, place, home, date, newCodes);
                groups.Add(signature, group);
                groupOrder.Add(group);
            }

            chargeGroups.Add(group);
            for (int i = 0; i < charge.TaxLines.Count; i++)
            {
                decimal amount = ArgoMoney.ToDecimal(charge.TaxLines[i].Amount, order.Currency);
                group.Tax += amount;
                Add(parts, group.Paired[i], charge.TaxLines[i].RatePercent, charge.Taxable, amount);
            }
        }

        Group? largest = null;
        foreach (Group group in groupOrder)
        {
            if (largest == null || group.Tax > largest.Tax)
            {
                largest = group;
            }
        }

        string? noTax = null;
        string? CodeOf(Group? group) => group?.CodeId ?? (noTax ??= NoTaxCode(choice, date, newCodes));

        return new ShopifyTaxResult(
            CodeOf(largest),
            parts,
            place,
            chargeGroups.Take(order.Lines.Count).Select(CodeOf).ToList(),
            newCodes);
    }

    /// <summary>A line's amount before tax with its tax lines in a fixed order, so lines charged the same taxes share a code.</summary>
    private static Charge ChargeOf(long gross, IReadOnlyList<ShopifyTaxLine> taxLines, ShopifyOrder order)
    {
        long net = order.TaxesIncluded ? gross - taxLines.Sum(l => l.Amount) : gross;
        List<ShopifyTaxLine> sorted = taxLines
            .OrderBy(l => l.Title, StringComparer.Ordinal)
            .ThenBy(l => l.RatePercent)
            .ToList();
        return new Charge(ArgoMoney.ToDecimal(net, order.Currency), sorted);
    }

    private static void Add(List<RecordedTaxPart> parts, ResolvedPart paired, decimal percent, decimal taxable, decimal amount)
    {
        if (parts.FirstOrDefault(p => p.AgencyId == paired.AgencyId && p.PartId == paired.PartId) is { } existing)
        {
            existing.Taxable += taxable;
            existing.Amount += amount;
            return;
        }

        parts.Add(new RecordedTaxPart
        {
            AgencyId = paired.AgencyId,
            PartId = paired.PartId,
            Name = paired.Name,
            Percent = percent,
            Taxable = taxable,
            Amount = amount,
            ClaimableShare = 1
        });
    }

    /// <summary>The chooser's code when it charges nothing, such as an export, otherwise the home country's no-tax code.</summary>
    private string NoTaxCode(TaxChoice choice, DateTime date, List<TaxCode> newCodes)
    {
        if (catalog.Resolve(choice.CodeId, date) is { Percent: 0 } chosen)
        {
            return chosen.Id;
        }

        return IntegrationTaxCodes.HomeNoTax(data, catalog, _rules, date, newCodes);
    }

    /// <summary>The first code for the place whose parts pair one to one with the tax lines, the chooser's first, or a custom code made for them.</summary>
    private Group TaxedGroup(IReadOnlyList<ShopifyTaxLine> lines, TaxChoice choice, SupplyPlace place, SupplyPlace home, DateTime date, List<TaxCode> newCodes)
    {
        ResolvedTaxCode? chosen = catalog.Resolve(choice.CodeId, date);
        // A taxed choice can keep the sale at home, such as a sale under a distance threshold or one abroad where the business isn't registered.
        List<SupplyPlace> places = chosen is { Percent: > 0 } ? [place, choice.Place] : [place];
        // A store can charge home tax on an export, so home codes are tried abroad when the sale is taxed at home or each line is a home tax at its rate that the destination doesn't name.
        if (!SameCountry(home.Country, place.Country)
            && (chosen is { Percent: > 0 } || lines.All(l => IsHomeTax(home.Country, l, date) && !NamesAnyTax(place.Country, l.Title))))
        {
            places.Add(home);
        }
        List<ResolvedTaxCode> codes = new[] { chosen }
            .OfType<ResolvedTaxCode>()
            .Concat(catalog.ForSales(date))
            // Shopify only shows tax it collected, and a reverse-charge part is owed by the buyer instead.
            .Where(c => c.Treatment != TaxTreatment.ReverseCharge)
            .ToList();
        foreach (ResolvedTaxCode candidate in codes.Where(c => places.Any(p => ForPlace(c, p))))
        {
            if (Pair(candidate, lines) is { } paired)
            {
                return new Group(candidate.Id, paired);
            }
        }

        var code = new TaxCode
        {
            Id = TaxCodeCatalog.CustomPrefix + Guid.NewGuid().ToString("N"),
            Name = "Shopify: " + string.Join(" + ", lines.Select(l => Invariant($"{l.Title} {l.RatePercent:0.###}%"))),
            Treatment = TaxTreatment.Standard,
            Country = place.Country,
            Region = place.Region,
            Parts = CustomParts(lines, codes, places)
        };
        data.TaxCodes.Add(code);
        newCodes.Add(code);
        return new Group(code.Id, code.Parts.Select(p => new ResolvedPart(p.AgencyId, p.Id, p.Name, p.Percent, p.ClaimableShare)).ToList());
    }

    /// <summary>A part for each tax line: a rules part owed at one of the places that the line names or charges, keeping its agency, or a new part owed to the US state's agency or else to the order's country.</summary>
    private List<TaxCodePart> CustomParts(IReadOnlyList<ShopifyTaxLine> lines, IEnumerable<ResolvedTaxCode> codes, IReadOnlyList<SupplyPlace> places)
    {
        var available = codes
            .Where(c => data.TaxCodes.All(t => t.Id != c.Id))
            .SelectMany(c => c.Parts.Select(p => (c.Country, Part: p)))
            .Where(x => places.Any(place => SameCountry(x.Country, place.Country) && OwedAt(x.Country, x.Part, place)))
            .DistinctBy(x => (x.Part.AgencyId, x.Part.PartId))
            .ToList();
        string unmatchedAgency = StateAgency(codes, places[0]) ?? TaxCodeCatalog.CustomPrefix + places[0].Country;
        var parts = new List<TaxCodePart>();
        foreach (ShopifyTaxLine line in lines)
        {
            int found = available
                .Select((x, i) => (x.Country, x.Part, Index: i))
                .OrderByDescending(x => NamedAs(x.Country, x.Part, line.Title))
                .Where(x => Matches(x.Country, x.Part, line))
                .Select(x => x.Index)
                .DefaultIfEmpty(-1)
                .First();
            if (found >= 0)
            {
                ResolvedPart part = available[found].Part;
                available.RemoveAt(found);
                parts.Add(new TaxCodePart { Id = part.PartId, AgencyId = part.AgencyId, Name = part.Name, Percent = line.RatePercent, ClaimableShare = part.ClaimableShare });
            }
            else
            {
                parts.Add(new TaxCodePart
                {
                    Id = TaxCodePart.NewId(),
                    AgencyId = unmatchedAgency,
                    Name = line.Title,
                    Percent = line.RatePercent,
                    ClaimableShare = TaxCodeCatalog.DefaultClaimableShare(places[0].Country)
                });
            }
        }

        return parts;
    }

    // A US state collects its county, city and district taxes on the state return, so a local line is owed where the state's own code is.
    private string? StateAgency(IEnumerable<ResolvedTaxCode> codes, SupplyPlace place) =>
        SameCountry(place.Country, UnitedStates)
            ? codes.Where(c => !string.IsNullOrWhiteSpace(c.Region) && c.Parts.Count > 0 && ForPlace(c, place) && data.TaxCodes.All(t => t.Id != c.Id))
                .Select(c => c.Parts[0].AgencyId)
                .FirstOrDefault()
            : null;

    // The part's own agency decides where it is owed, before a Quebec business's GST moves to Revenu Québec, so HST counts in Nova Scotia and BC PST never leaves BC.
    private bool OwedAt(string country, ResolvedPart part, SupplyPlace place)
    {
        SalesTaxRules? file = _rules.For(country);
        string agencyId = file?.Part(part.PartId)?.AgencyId ?? part.AgencyId;
        string? region = RegionCodes.Normalize(country, file?.Agency(agencyId)?.Region);
        return region == null || string.Equals(region, place.Region, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The code's part for each tax line, preferring a part named like the line over one at the line's rate, or null when they don't pair one to one.</summary>
    private ResolvedPart[]? Pair(ResolvedTaxCode code, IReadOnlyList<ShopifyTaxLine> lines)
    {
        if (code.Parts.Count != lines.Count)
        {
            return null;
        }

        var paired = new ResolvedPart[lines.Count];
        var used = new bool[code.Parts.Count];

        bool Assign(int line)
        {
            if (line == lines.Count)
            {
                return true;
            }

            IEnumerable<int> options = Enumerable.Range(0, code.Parts.Count)
                .Where(p => !used[p] && Matches(code.Country, code.Parts[p], lines[line]))
                .OrderByDescending(p => NamedAs(code.Country, code.Parts[p], lines[line].Title));
            foreach (int part in options)
            {
                used[part] = true;
                paired[line] = code.Parts[part];
                if (Assign(line + 1))
                {
                    return true;
                }

                used[part] = false;
            }

            return false;
        }

        return Assign(0) ? paired : null;
    }

    /// <summary>A code for the place's country with no region or the place's own.</summary>
    private static bool ForPlace(ResolvedTaxCode code, SupplyPlace place) =>
        SameCountry(code.Country, place.Country)
        && (string.IsNullOrWhiteSpace(code.Region)
            || string.Equals(RegionCodes.Normalize(code.Country, code.Region), place.Region, StringComparison.OrdinalIgnoreCase));

    // A line at the part's rate still belongs to another tax when its title names that tax, such as Saskatchewan's PST at BC's rate.
    private bool Matches(string country, ResolvedPart part, ShopifyTaxLine line) =>
        NamedAs(country, part, line.Title)
        || (Math.Abs(part.Percent - line.RatePercent) <= RateTolerance && !NamesOtherPart(country, part, line.Title));

    /// <summary>Whether a tax line's title is the part's name or one of the names its rules file lists for it, such as TPS for GST.</summary>
    private bool NamedAs(string country, ResolvedPart part, string title) =>
        IsName(part.Name, title) || _rules.For(country)?.Part(part.PartId)?.Aliases.Any(a => IsName(a, title)) == true;

    private bool NamesOtherPart(string country, ResolvedPart part, string title) =>
        _rules.For(country)?.Parts.Any(r => r.Id != part.PartId && (IsName(r.Name, title) || r.Aliases.Any(a => IsName(a, title)))) == true;

    private bool IsHomeTax(string country, ShopifyTaxLine line, DateTime date) =>
        _rules.For(country)?.Parts.Any(p => Named(p, line.Title) && p.PercentOn(date) is { } percent && Math.Abs(percent - line.RatePercent) <= RateTolerance) == true;

    private bool NamesAnyTax(string country, string title) => _rules.For(country)?.Parts.Any(p => Named(p, title)) == true;

    private static bool Named(TaxPartRule part, string title) => IsName(part.Name, title) || part.Aliases.Any(a => IsName(a, title));

    private static bool IsName(string name, string title) => string.Equals(name, title.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SameCountry(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
