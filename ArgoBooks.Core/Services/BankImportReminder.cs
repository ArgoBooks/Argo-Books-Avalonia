using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>How far a company's bank statements have been imported, because they come in by hand and a missed month would otherwise go unnoticed.</summary>
public static class BankImportReminder
{
    /// <summary>A month's statement plus the days a bank takes to issue it.</summary>
    public static readonly TimeSpan Overdue = TimeSpan.FromDays(35);

    private static readonly HashSet<string> StatementSources =
        [ImportTracking.BankFile, ImportTracking.BankPdf, ImportTracking.BankPhoto];

    /// <summary>The newest imported statement line by its own date, so importing an old statement does not put the reminder off; null when none has been imported.</summary>
    public static StatementCoverage? Coverage(CompanyData data)
    {
        DateTime? matched = data.BankImportSessions.SelectMany(s => s.Lines).Select(l => (DateTime?)l.Date).Max();
        DateTime? created = data.Expenses.Cast<Transaction>().Concat(data.Revenues)
            .Where(t => t.ImportSource is { } source && StatementSources.Contains(source))
            .Select(t => (DateTime?)t.Date)
            .Max();

        if (matched == null && created == null)
            return null;

        return matched >= (created ?? DateTime.MinValue)
            ? new StatementCoverage(matched!.Value.Date, FromMatching: true)
            : new StatementCoverage(created!.Value.Date, FromMatching: false);
    }

    public static bool IsOverdue(StatementCoverage coverage, DateTime today) => today.Date - coverage.UpTo > Overdue;
}

/// <summary>The date imported statements reach, and whether that newest line came in through Bank Matching.</summary>
public sealed record StatementCoverage(DateTime UpTo, bool FromMatching);
