using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Models;

/// <summary>A business type as stored, with the legal forms the country calls it by, such as "GmbH, UG" for a German limited company.</summary>
public sealed record BusinessTypeEntry(string Value, string? LocalForms = null);

/// <summary>The business types each country offers, as the stored values on <see cref="CompanyInfo.BusinessType"/>.</summary>
public static class BusinessTypes
{
    private const string Sole = CompanyInfo.SoleProprietorship;
    private const string Partnership = CompanyInfo.Partnership;
    private const string Corporation = CompanyInfo.Corporation;
    private const string Limited = CompanyInfo.LimitedCompany;
    private const string CoOperative = CompanyInfo.CoOperative;
    private const string NonProfit = CompanyInfo.NonProfit;
    private const string Other = CompanyInfo.OtherBusinessType;

    private static BusinessTypeEntry[] Plain(params string[] values) => values.Select(v => new BusinessTypeEntry(v)).ToArray();

    private static BusinessTypeEntry E(string value, string? localForms = null) => new(value, localForms);

    private static readonly BusinessTypeEntry[] Elsewhere = Plain(Sole, Partnership, Corporation, NonProfit, Other);

    // Each local form maps onto a type every country shares, so the sales tax due dates that depend on the type keep working.
    private static readonly Dictionary<string, BusinessTypeEntry[]> ByCountry = new()
    {
        ["CA"] = Plain(Sole, Partnership, Corporation, CoOperative, NonProfit, Other),
        ["US"] = Plain(Sole, Partnership, CompanyInfo.Llc, CompanyInfo.SCorporation, CompanyInfo.CCorporation, NonProfit, Other),
        ["PR"] = Plain(Sole, Partnership, CompanyInfo.Llc, Corporation, NonProfit, Other),
        ["MX"] = [E(Sole, "persona física con actividad empresarial, RESICO"), E(Partnership, "S.C."), E(Limited, "S. de R.L. de C.V."), E(Corporation, "S.A. de C.V., S.A.P.I. de C.V."), E(NonProfit, "A.C., I.A.P."), E(Other)],
        ["GB"] = Plain(Sole, Partnership, Limited, CompanyInfo.Llp, CompanyInfo.Charity, Other),
        ["IE"] = [E(Sole), E(Partnership), E(Limited, "Ltd, DAC"), E(Corporation, "PLC"), E(CompanyInfo.Charity), E(Other)],
        ["AU"] = [E(Sole), E(Partnership), E(Limited, "Pty Ltd"), E(CompanyInfo.Trust), E(NonProfit), E(Other)],
        ["NZ"] = [E(Sole), E(Partnership), E(Limited, "Ltd"), E(CompanyInfo.LookThroughCompany, "LTC"), E(CompanyInfo.Trust), E(NonProfit), E(Other)],
        ["IN"] = [E(Sole), E(Partnership), E(CompanyInfo.Llp), E(Limited, "Pvt Ltd, OPC"), E(Corporation, "Ltd"), E(CompanyInfo.HinduUndividedFamily, "HUF"), E(NonProfit), E(Other)],

        ["DE"] = [E(Sole, "Einzelunternehmen"), E(Partnership, "GbR, OHG, KG"), E(Limited, "GmbH, UG"), E(Corporation, "AG"), E(NonProfit, "e.V., gGmbH"), E(Other)],
        ["AT"] = [E(Sole, "Einzelunternehmen"), E(Partnership, "OG, KG"), E(Limited, "GmbH"), E(Corporation, "AG"), E(NonProfit, "Verein"), E(Other)],
        ["CH"] = [E(Sole, "Einzelunternehmen, raison individuelle"), E(Partnership, "Kollektivgesellschaft, KG"), E(Limited, "GmbH, Sàrl"), E(Corporation, "AG, SA"), E(CoOperative, "Genossenschaft"), E(NonProfit, "Verein, Stiftung"), E(Other)],
        ["FR"] = [E(Sole, "EI, micro-entrepreneur"), E(Partnership, "SNC"), E(Limited, "SARL, EURL, SAS, SASU"), E(Corporation, "SA"), E(NonProfit, "association"), E(Other)],
        ["BE"] = [E(Sole, "entreprise individuelle, eenmanszaak"), E(Partnership, "SNC, VOF, SComm, CommV"), E(Limited, "SRL, BV"), E(Corporation, "SA, NV"), E(CoOperative, "SC, CV"), E(NonProfit, "ASBL, VZW"), E(Other)],
        ["NL"] = [E(Sole, "eenmanszaak"), E(Partnership, "vof, maatschap, cv"), E(Limited, "bv"), E(Corporation, "nv"), E(NonProfit, "stichting, vereniging"), E(Other)],
        ["LU"] = [E(Sole, "entreprise individuelle"), E(Partnership, "SENC, SECS"), E(Limited, "SARL, SARL-S"), E(Corporation, "SA"), E(NonProfit, "ASBL"), E(Other)],
        ["IT"] = [E(Sole, "ditta individuale"), E(Partnership, "snc, sas"), E(Limited, "srl, srls"), E(Corporation, "spa"), E(CoOperative, "società cooperativa"), E(NonProfit, "associazione, ETS"), E(Other)],
        ["ES"] = [E(Sole, "autónomo"), E(Partnership, "sociedad civil, comunidad de bienes"), E(Limited, "SL"), E(Corporation, "SA"), E(CoOperative, "cooperativa"), E(NonProfit, "asociación, fundación"), E(Other)],
        ["PT"] = [E(Sole, "ENI"), E(Partnership, "sociedade em nome coletivo"), E(Limited, "Lda, Unipessoal Lda"), E(Corporation, "SA"), E(NonProfit, "associação"), E(Other)],
        ["GR"] = [E(Sole, "ατομική επιχείρηση"), E(Partnership, "ΟΕ, ΕΕ"), E(Limited, "ΙΚΕ, ΕΠΕ"), E(Corporation, "ΑΕ"), E(NonProfit), E(Other)],
        ["CY"] = [E(Sole), E(Partnership), E(Limited, "Ltd"), E(Corporation, "plc"), E(NonProfit), E(Other)],
        ["MT"] = [E(Sole), E(Partnership), E(Limited, "Ltd"), E(Corporation, "plc"), E(NonProfit), E(Other)],

        ["DK"] = [E(Sole, "enkeltmandsvirksomhed"), E(Partnership, "I/S, K/S"), E(Limited, "ApS"), E(Corporation, "A/S"), E(NonProfit, "forening"), E(Other)],
        ["SE"] = [E(Sole, "enskild firma"), E(Partnership, "handelsbolag, kommanditbolag"), E(Limited, "aktiebolag"), E(CoOperative, "ekonomisk förening"), E(NonProfit, "ideell förening"), E(Other)],
        ["NO"] = [E(Sole, "ENK"), E(Partnership, "ANS, DA"), E(Limited, "AS"), E(Corporation, "ASA"), E(NonProfit, "forening, stiftelse"), E(Other)],
        ["FI"] = [E(Sole, "toiminimi"), E(Partnership, "avoin yhtiö, kommandiittiyhtiö"), E(Limited, "Oy"), E(Corporation, "Oyj"), E(CoOperative, "osuuskunta"), E(NonProfit, "yhdistys"), E(Other)],
        ["IS"] = [E(Sole, "einstaklingsrekstur"), E(Partnership, "sameignarfélag"), E(Limited, "ehf."), E(Corporation, "hf."), E(NonProfit), E(Other)],
        ["EE"] = [E(Sole, "FIE"), E(Partnership, "TÜ, UÜ"), E(Limited, "OÜ"), E(Corporation, "AS"), E(NonProfit, "MTÜ"), E(Other)],
        ["LV"] = [E(Sole, "IK"), E(Partnership, "PS, KS"), E(Limited, "SIA"), E(Corporation, "AS"), E(NonProfit, "biedrība"), E(Other)],
        ["LT"] = [E(Sole, "IĮ, individuali veikla"), E(Partnership, "TŪB, KŪB"), E(Limited, "UAB, MB"), E(Corporation, "AB"), E(NonProfit, "asociacija, VšĮ"), E(Other)],
        ["PL"] = [E(Sole, "JDG"), E(Partnership, "s.c., sp.j., sp.k."), E(Limited, "sp. z o.o."), E(Corporation, "S.A., P.S.A."), E(NonProfit, "fundacja, stowarzyszenie"), E(Other)],
        ["CZ"] = [E(Sole, "OSVČ"), E(Partnership, "v.o.s., k.s."), E(Limited, "s.r.o."), E(Corporation, "a.s."), E(CoOperative, "družstvo"), E(NonProfit, "spolek, o.p.s."), E(Other)],
        ["SK"] = [E(Sole, "živnostník"), E(Partnership, "v.o.s., k.s."), E(Limited, "s.r.o."), E(Corporation, "a.s."), E(NonProfit, "občianske združenie"), E(Other)],
        ["HU"] = [E(Sole, "egyéni vállalkozó"), E(Partnership, "Bt., Kkt."), E(Limited, "Kft."), E(Corporation, "Zrt., Nyrt."), E(NonProfit, "egyesület, alapítvány"), E(Other)],
        ["SI"] = [E(Sole, "s.p."), E(Partnership, "d.n.o., k.d."), E(Limited, "d.o.o."), E(Corporation, "d.d."), E(NonProfit), E(Other)],
        ["HR"] = [E(Sole, "obrt"), E(Partnership, "j.t.d., k.d."), E(Limited, "d.o.o., j.d.o.o."), E(Corporation, "d.d."), E(NonProfit, "udruga"), E(Other)],
        ["RO"] = [E(Sole, "PFA, II"), E(Partnership, "SNC, SCS"), E(Limited, "SRL"), E(Corporation, "SA"), E(NonProfit, "asociație, fundație"), E(Other)],
        ["BG"] = [E(Sole, "ЕТ"), E(Partnership, "СД, КД"), E(Limited, "ООД, ЕООД"), E(Corporation, "АД, ЕАД"), E(NonProfit), E(Other)],

        ["TR"] = [E(Sole, "şahıs şirketi"), E(Partnership, "kollektif, komandit"), E(Limited, "Ltd. Şti."), E(Corporation, "A.Ş."), E(CoOperative, "kooperatif"), E(NonProfit, "dernek, vakıf"), E(Other)],
        ["UA"] = [E(Sole, "ФОП"), E(Partnership, "ПТ, КТ"), E(Limited, "ТОВ"), E(Corporation, "АТ"), E(NonProfit, "ГО, БО"), E(Other)],
        ["IL"] = [E(Sole, "עוסק מורשה, עוסק פטור"), E(Partnership), E(Limited, "בע״מ"), E(NonProfit, "עמותה"), E(Other)],
        ["AE"] = [E(Sole, "sole establishment"), E(Partnership, "civil company"), E(CompanyInfo.Llc, "FZ-LLC, FZE"), E(Corporation, "PJSC"), E(NonProfit), E(Other)],
        ["SA"] = [E(Sole, "sole establishment"), E(Partnership), E(CompanyInfo.Llc), E(Corporation, "joint stock company"), E(NonProfit), E(Other)]
    };

    private static readonly HashSet<string> SoleTraderCountries = ["GB", "IE", "AU", "NZ"];

    private static IReadOnlyList<BusinessTypeEntry> EntriesFor(string? country) =>
        Countries.Find(country)?.Code is { } code && ByCountry.TryGetValue(code, out var entries) ? entries : Elsewhere;

    /// <summary>The types the country offers, in the order they are listed.</summary>
    public static IReadOnlyList<string> For(string? country) => EntriesFor(country).Select(e => e.Value).ToList();

    /// <summary>The country's own names for a stored type, or null when it has none or doesn't offer the type.</summary>
    public static string? LocalForms(string? country, string value) =>
        EntriesFor(country).FirstOrDefault(e => e.Value == value)?.LocalForms;

    /// <summary>The country's types, then any of the given saved types it doesn't offer, so a company never loses the type it was saved with.</summary>
    public static IReadOnlyList<string> OptionsFor(string? country, params string?[] saved)
    {
        var options = For(country).ToList();
        foreach (var type in saved)
        {
            if (!string.IsNullOrWhiteSpace(type) && !options.Contains(type, StringComparer.Ordinal))
                options.Add(type);
        }
        return options;
    }

    /// <summary>Whether the country calls a sole proprietor a sole trader.</summary>
    public static bool SaysSoleTrader(string? country) => Countries.Find(country)?.Code is { } code && SoleTraderCountries.Contains(code);

    /// <summary>The first version that lists limited companies apart from corporations.</summary>
    public static readonly Version LimitedApart = new(2, 0, 28);

    /// <summary>Marks a company saved as a corporation before its country listed limited companies apart, since most companies saved that way are limited ones.</summary>
    public static void MarkCorporationFromBefore(CompanySettings settings)
    {
        var company = settings.Company;
        if (!Is(company.BusinessType, Corporation) || Version.TryParse(settings.AppVersion, out var saved) && saved >= LimitedApart)
            return;
        if (LocalForms(company.Country, Corporation) != null && For(company.Country).Contains(Limited))
            company.CorporationFromBefore = true;
    }

    /// <summary>Whether a saved type is this one, ignoring case as the sales tax due dates do.</summary>
    public static bool Is(string? saved, string type) => string.Equals(saved?.Trim(), type, StringComparison.OrdinalIgnoreCase);
}
