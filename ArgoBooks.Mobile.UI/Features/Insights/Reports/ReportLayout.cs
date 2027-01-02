using ArgoBooks.Shared.Sync.V2;
using Avalonia;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>A line inside a report card: a subheading, or a label with the computer's amount.</summary>
public abstract record ReportLine(string Label);

/// <summary>A heading inside a card, such as "Current assets".</summary>
public sealed record ReportHeading(string Label, bool IsFirst) : ReportLine(Label)
{
    public Thickness Margin => new(0, IsFirst ? 0 : 12, 0, 4);
}

/// <summary>A label and the amount exactly as the computer wrote it; totals are bold and ruled above.</summary>
public sealed record ReportAmount(string Label, string? Amount, SnapReportRowKind Kind, int Indent, bool IsPending) : ReportLine(Label)
{
    public bool IsStrong => Kind is SnapReportRowKind.Subtotal or SnapReportRowKind.Total or SnapReportRowKind.GrandTotal;

    public bool HasRuleAbove => IsStrong;

    public Thickness Margin => new(Indent * 16, IsStrong ? 8 : 6, 0, 6);
}

/// <summary>One card of a report: a section such as Revenue or Assets, or the bottom line.</summary>
public sealed class ReportSection
{
    public string? Title { get; init; }

    public bool HasTitle => !string.IsNullOrEmpty(Title);

    public List<ReportLine> Lines { get; } = [];

    /// <summary>The bottom line, such as net income, when this card ends the report.</summary>
    public ReportAmount? Grand { get; set; }

    public bool HasGrand => Grand is not null;

    public bool HasLines => Lines.Count > 0;

    public bool IsGrandOnly => Grand is not null && Lines.Count == 0;
}

/// <summary>Turns the computer's report rows into cards, never changing an amount.</summary>
public static class ReportLayout
{
    /// <summary>Each top heading starts a card; a total closes it, or a section subtotal does in a report with no totals; the grand total ends the last card.</summary>
    public static IReadOnlyList<ReportSection> Group(SnapReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var sections = new List<ReportSection>();
        var hasTotals = table.Rows.Any(r => r.Kind == SnapReportRowKind.Total);
        ReportSection? open = null;

        foreach (var row in table.Rows)
        {
            switch (row.Kind)
            {
                case SnapReportRowKind.Header:
                    if (open is null)
                    {
                        open = new ReportSection { Title = InsightsFormat.SentenceCase(row.Label) };
                        sections.Add(open);
                    }
                    else
                    {
                        open.Lines.Add(new ReportHeading(InsightsFormat.SentenceCase(row.Label), open.Lines.Count == 0));
                    }
                    break;
                case SnapReportRowKind.Row:
                    open ??= Start(sections);
                    open.Lines.Add(Amount(row));
                    break;
                case SnapReportRowKind.Subtotal:
                    open ??= Start(sections);
                    open.Lines.Add(Amount(row));
                    if (!hasTotals)
                        open = null;
                    break;
                case SnapReportRowKind.Total:
                    open ??= Start(sections);
                    open.Lines.Add(Amount(row));
                    open = null;
                    break;
                case SnapReportRowKind.GrandTotal:
                    // Loose lines just before the bottom line, such as a loss on selling an asset, share its card.
                    var last = open is { HasTitle: false } loose ? loose : Start(sections);
                    last.Grand = Amount(row);
                    open = null;
                    break;
            }
        }
        return sections;
    }

    /// <summary>The bottom line of a report, such as net income.</summary>
    public static SnapReportRow? GrandTotal(SnapReportTable table) =>
        table.Rows.LastOrDefault(r => r.Kind == SnapReportRowKind.GrandTotal);

    /// <summary>The headline figures under the hero: each section's total, or its subtotal when the report has no totals.</summary>
    public static IReadOnlyList<SnapReportRow> KeyTotals(SnapReportTable table)
    {
        var totals = table.Rows.Where(r => r.Kind == SnapReportRowKind.Total).ToList();
        return totals.Count > 0
            ? totals
            : table.Rows.Where(r => r.Kind == SnapReportRowKind.Subtotal && r.Level == 0).ToList();
    }

    private static ReportSection Start(List<ReportSection> sections)
    {
        var section = new ReportSection();
        sections.Add(section);
        return section;
    }

    private static ReportAmount Amount(SnapReportRow row)
    {
        // Labels the computer writes for its own structure follow sentence case; account and category names stay as the owner typed them.
        var label = row.Kind == SnapReportRowKind.Row ? row.Label : InsightsFormat.SentenceCase(row.Label);
        var indent = row.Kind == SnapReportRowKind.Row ? Math.Max(0, row.Level - 1) : 0;
        var pending = row.Value is null && !string.IsNullOrEmpty(row.Amount);
        return new ReportAmount(label, row.Amount, row.Kind, indent, pending);
    }
}
