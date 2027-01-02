using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

public sealed record TaxRate(string Name, decimal Percent);

public enum TaxOptionKind { Read, Rates, None, Other }

/// <summary>One way to fill in the tax: as read, a set of rates worked out from the total, none, or a typed amount.</summary>
public sealed record TaxOption(string Key, TaxOptionKind Kind, string Label, IReadOnlyList<TaxRate> Rates)
{
    public static TaxOption None { get; } = new("none", TaxOptionKind.None, Strings.NoTax, []);

    public static TaxOption Other { get; } = new("other", TaxOptionKind.Other, Strings.OtherTaxAmount, []);

    public static TaxOption Read { get; } = new("read", TaxOptionKind.Read, Strings.AsOnReceipt, []);

    public static TaxOption FromRates(IReadOnlyList<TaxRate> rates) =>
        new(KeyOf(rates), TaxOptionKind.Rates, string.Join(" + ", rates.Select(r => $"{r.Name} {TaxMath.Percent(r.Percent)}")), rates);

    public static string KeyOf(IEnumerable<TaxRate> rates) =>
        "rates:" + string.Join("+", rates.Select(r => r.Name.ToUpperInvariant() + r.Percent.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
}

public static class TaxMath
{
    /// <summary>The tax inside a total that includes it, split over the rates so the parts add up to the currency's smallest unit.</summary>
    public static (decimal Tax, List<ReadTaxLine> Lines) FromTotal(decimal total, IReadOnlyList<TaxRate> rates, int places = 2)
    {
        var sum = rates.Sum(r => r.Percent);
        if (total <= 0 || sum <= 0)
            return (0, rates.Select(r => new ReadTaxLine { Name = r.Name, Amount = 0, Percent = r.Percent }).ToList());
        var tax = Round(total * sum / (100 + sum), places);
        var before = total - tax;
        var lines = rates.Select(r => new ReadTaxLine { Name = r.Name, Amount = Round(before * r.Percent / 100, places), Percent = r.Percent }).ToList();
        var gap = tax - lines.Sum(l => l.Amount);
        if (gap != 0 && lines.Count > 0)
            lines[^1].Amount += gap;
        return (tax, lines);
    }

    public static decimal Round(decimal value, int places = 2) => Math.Round(value, places, MidpointRounding.AwayFromZero);

    public static string Percent(decimal percent) => percent.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "%";
}

public static class TaxChoices
{
    // Sales tax a Canadian business pays where it sits; other provinces' rates come from its registrations and its history.
    private static readonly Dictionary<string, TaxRate[]> CanadaByRegion = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ON"] = [new("HST", 13)],
        ["NB"] = [new("HST", 15)],
        ["NL"] = [new("HST", 15)],
        ["PE"] = [new("HST", 15)],
        ["NS"] = [new("HST", 14)],
        ["BC"] = [new("GST", 5), new("PST", 7)],
        ["SK"] = [new("GST", 5), new("PST", 6)],
        ["MB"] = [new("GST", 5), new("PST", 7)],
        ["QC"] = [new("GST", 5), new("QST", 9.975m)],
        ["AB"] = [new("GST", 5)],
        ["NT"] = [new("GST", 5)],
        ["NU"] = [new("GST", 5)],
        ["YT"] = [new("GST", 5)]
    };

    /// <summary>The choices for the tax field: the read lines first, then rates the company uses, then none and a typed amount.</summary>
    public static IReadOnlyList<TaxOption> For(PhoneSnapshot? books, bool expense, ReceiptRead? read)
    {
        var options = new List<TaxOption>();
        if (read?.TaxLines.Count > 0)
            options.Add(TaxOption.Read);

        var rates = new List<IReadOnlyList<TaxRate>>();
        if (books is not null)
        {
            var company = books.Company;
            if (string.Equals(company.Country, "CA", StringComparison.OrdinalIgnoreCase))
            {
                if (company.Region is { } home && CanadaByRegion.TryGetValue(home, out var homeRates))
                    rates.Add(homeRates);
                foreach (var registration in company.TaxRegistrations)
                {
                    if (string.Equals(registration.Country, "CA", StringComparison.OrdinalIgnoreCase)
                        && registration.Region is { } region && CanadaByRegion.TryGetValue(region, out var regionRates))
                        rates.Add(regionRates);
                }
                rates.Add([new TaxRate("GST", 5)]);
            }

            var kind = expense ? SnapTransactionKind.Expense : SnapTransactionKind.Revenue;
            var used = books.Lists.Transactions
                .Where(t => t.Kind == kind && t.TaxParts.Count > 0 && t.TaxParts.All(p => p.Percent > 0))
                .Select(t => (IReadOnlyList<TaxRate>)t.TaxParts.Select(p => new TaxRate(p.Name, p.Percent)).ToList())
                .GroupBy(r => TaxOption.KeyOf(r))
                .OrderByDescending(g => g.Count())
                .Take(3)
                .Select(g => g.First());
            rates.InsertRange(0, used);
        }

        foreach (var set in rates)
        {
            var option = TaxOption.FromRates(set);
            if (options.All(o => o.Key != option.Key))
                options.Add(option);
        }
        options.Add(TaxOption.None);
        options.Add(TaxOption.Other);
        return options;
    }

    /// <summary>The option that matches tax lines already chosen, such as HST 13% picked on an earlier visit.</summary>
    public static TaxOption? Matching(IReadOnlyList<TaxOption> options, IReadOnlyList<ReadTaxLine> lines, decimal tax)
    {
        if (lines.Count == 0)
            return tax == 0 ? TaxOption.None : null;
        if (lines.All(l => l.Percent is > 0))
        {
            var key = TaxOption.KeyOf(lines.Select(l => new TaxRate(l.Name, l.Percent!.Value)));
            return options.FirstOrDefault(o => o.Key == key);
        }
        return null;
    }
}
