using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>One buyer or seller on a quarter's Summary List of Sales or Purchases.</summary>
public sealed record BirSummaryLine(string Tin, string Name, string Address, decimal Exempt, decimal ZeroRated, decimal Taxable, decimal Vat);

/// <summary>A quarter's Summary List of Sales and Purchases (RR 16-2005 Sec. 4.114-3): each buyer's and seller's totals, net of VAT, with the VAT.</summary>
public sealed class BirSummaryList
{
    public BirSummaryList(CompanyData data, DateTime quarterStart)
    {
        From = quarterStart;
        To = quarterStart.AddMonths(3).AddDays(-1);
        var books = new BirBooks(data, From, To);
        Sales = Group(books.Sales);
        Purchases = Group(books.Purchases);
    }

    public DateTime From { get; }
    public DateTime To { get; }
    public IReadOnlyList<BirSummaryLine> Sales { get; }
    public IReadOnlyList<BirSummaryLine> Purchases { get; }

    private static IReadOnlyList<BirSummaryLine> Group(IEnumerable<BirTradeRow> rows) =>
    [
        .. rows.GroupBy(r => r.Tin.Length > 0 ? r.Tin : r.Name)
            .Select(g => new BirSummaryLine(g.First().Tin, g.First().Name, g.First().Address,
                g.Where(r => r.Vat == 0).Sum(r => r.Net), 0m, g.Where(r => r.Vat != 0).Sum(r => r.Net), g.Sum(r => r.Vat)))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase),
    ];
}
