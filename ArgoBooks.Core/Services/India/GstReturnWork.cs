using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>How much of a GSTR-1 a caller reads, so a build can leave out the parts nobody looks at.</summary>
internal enum Gstr1Detail
{
    /// <summary>The documents and what to fix, as the GST Returns page, GSTR-3B and GSTR-9 read them.</summary>
    Figures,

    /// <summary>With the HSN summary and table 13 too, as the GSTR-1 window shows it.</summary>
    All
}

/// <summary>What GST returns worked out together from the same books share, so each part is worked out once: the GSTR-2B matching, the purchases earlier GSTR-3Bs claimed, the turnovers and the returns built.</summary>
/// <param name="keptMatching">False to pair each GSTR-2B with the books again rather than take the pairing kept since the books last changed.</param>
internal sealed class GstReturnWork(bool keptMatching = true)
{
    private readonly Dictionary<(CompanyData, string, string), Gstr2bMatches> _matches = [];
    private readonly Dictionary<(CompanyData, TaxRegistration, bool), Gstr3b.Claims> _claims = [];
    private readonly Dictionary<(CompanyData, TaxRegistration, SalesTaxRulesService, DateTime), GstTurnovers> _turnovers = [];
    private readonly Dictionary<(CompanyData, TaxRegistration, DateTime, DateTime, bool, decimal?, SalesTaxRulesService), (Gstr1Return Return, Gstr1Detail Detail)> _gstr1 = [];
    private readonly Dictionary<(CompanyData, TaxRegistration, DateTime, DateTime, bool, SalesTaxRulesService), Gstr3bReturn> _gstr3b = [];
    private readonly Dictionary<(CompanyData, TaxRegistration, DateTime, DateTime, SalesTaxRulesService), Gstr9Return> _gstr9 = [];
    private readonly Dictionary<CompanyData, Dictionary<string, Invoice>> _invoices = [];
    private readonly Dictionary<(CompanyData, int), (HashSet<string>, HashSet<string>)> _numbersUsedTwice = [];

    public Gstr2bMatches MatchesOf(CompanyData data, TaxRegistration reg) =>
        Remember(_matches, (data, reg.Id, reg.AgencyId), () => Gstr2bMatching.MatchesOf(data, reg, keptMatching));

    public Gstr3b.Claims ClaimsOf(CompanyData data, TaxRegistration reg, bool quarterly) =>
        Remember(_claims, (data, reg, quarterly), () => new Gstr3b.Claims(data, reg, quarterly, MatchesOf(data, reg).Result));

    public GstTurnovers TurnoversOf(CompanyData data, TaxRegistration reg, SalesTaxRulesService rules, DateTime today) =>
        Remember(_turnovers, (data, reg, rules, today.Date), () => new GstTurnovers(data, reg, rules, today.Date));

    /// <summary>A GSTR-1 or IFF built once; one built in more detail also serves a caller that reads less of it.</summary>
    public Gstr1Return Gstr1For(CompanyData data, TaxRegistration reg, DateTime start, DateTime end, bool iff, decimal? iffLimit, SalesTaxRulesService rules,
        Gstr1Detail detail, Func<Gstr1Return> build)
    {
        var key = (data, reg, start.Date, end.Date, iff, iff ? iffLimit : null, rules);
        if (_gstr1.TryGetValue(key, out var known) && known.Detail >= detail)
            return known.Return;

        var built = build();
        _gstr1[key] = (built, detail);
        return built;
    }

    public Gstr3bReturn Gstr3bFor(GstReturnQuery query, bool quarterly, Func<Gstr3bReturn> build) =>
        Remember(_gstr3b, (query.Data, query.Registration, query.Return.PeriodStart.Date, query.Return.PeriodEnd.Date, quarterly, query.Rules), build);

    public Gstr9Return Gstr9For(GstReturnQuery query, Func<Gstr9Return> build) =>
        Remember(_gstr9, (query.Data, query.Registration, query.Return.PeriodStart.Date, query.Return.PeriodEnd.Date, query.Rules), build);

    /// <summary>The books' invoices by id, which every GSTR-1 looks up a sale's or note's invoice in.</summary>
    public Dictionary<string, Invoice> InvoicesOf(CompanyData data, Func<Dictionary<string, Invoice>> build) => Remember(_invoices, data, build);

    /// <summary>The invoice and note numbers used more than once in a financial year, which every GSTR-1 of the year checks against.</summary>
    public (HashSet<string> Invoices, HashSet<string> Notes) NumbersUsedTwiceIn(CompanyData data, int year, Func<(HashSet<string>, HashSet<string>)> build) =>
        Remember(_numbersUsedTwice, (data, year), build);

    private static TValue Remember<TKey, TValue>(Dictionary<TKey, TValue> known, TKey key, Func<TValue> build) where TKey : notnull
    {
        if (!known.TryGetValue(key, out var value))
        {
            value = build();
            known[key] = value;
        }

        return value;
    }
}
