using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>A break in a series: the numbers missing between two issued documents.</summary>
public sealed record NavNumberGap(string Series, string After, string Before, long Missing);

/// <summary>What the gapless numbering check found.</summary>
public sealed record NavNumberingReport(IReadOnlyList<string> Duplicates, IReadOnlyList<NavNumberGap> Gaps)
{
    public bool IsClean => Duplicates.Count == 0 && Gaps.Count == 0;
}

/// <summary>Checks that each series runs without gaps or repeats, as decree 23/2014 NGM 8. § (1) a) requires of an invoicing program.</summary>
public static class NavNumbering
{
    public static NavNumberingReport Check(CompanyData data)
    {
        var issued = NavAuditExport.Issued(data);
        var duplicates = issued.GroupBy(d => d.Number, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

        var gaps = new List<NavNumberGap>();
        var series = issued.GroupBy(d => d.Series is { } s ? $"{s.Kind}|{s.Year}|{s.Scope}" : NumberOrder.Split(d.Number).Prefix);
        foreach (var group in series)
        {
            var numbered = group.Select(d => (d.Number, Running: d.Series?.Number ?? NumberOrder.Split(d.Number).Number))
                .Where(d => d.Running >= 0).DistinctBy(d => d.Running).OrderBy(d => d.Running).ToList();
            for (var i = 1; i < numbered.Count; i++)
            {
                var missing = numbered[i].Running - numbered[i - 1].Running - 1;
                if (missing > 0)
                    gaps.Add(new NavNumberGap(group.Key, numbered[i - 1].Number, numbered[i].Number, missing));
            }
        }
        return new NavNumberingReport(duplicates, gaps);
    }
}
