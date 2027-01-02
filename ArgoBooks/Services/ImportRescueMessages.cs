using ArgoBooks.Core.Models.AI;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>
/// Vetted, localized user-facing copy for each rescue rejection reason. The AI only ever chooses a
/// reason code; this is the single place that turns a code into text the user sees, so a hallucinating
/// model can never leak bad copy. An unrecognized code defaults to the UnsupportedStructure message.
/// </summary>
public static class ImportRescueMessages
{
    /// <summary>
    /// Shown when the file never opened, rather than opening and holding nothing. Shared with the bank
    /// statement import so both name the same cause and the same way out.
    /// </summary>
    public static string UnreadableFile =>
        "This file couldn't be opened. Some apps save .xlsx files in a layout Argo Books can't read. Open it in Excel, Numbers or Google Sheets and save it again as .xlsx or .csv, then try once more.".Translate();

    /// <summary>What to tell the owner when a bank statement file can't be read, which for a Norma 43 file says why.</summary>
    public static string UnreadableStatement(Core.Services.UnreadableStatementFileException ex) => ex switch
    {
        Core.Services.Spain.Norma43FileException { Accounts.Count: > 1 } several =>
            "This Norma 43 file holds the movements of {0} accounts: {1}. Download each account from your bank as its own file and import them one at a time."
                .TranslateFormat(several.Accounts.Count, string.Join(", ", several.Accounts)),
        Core.Services.Spain.Norma43FileException => "A line in this Norma 43 file can't be read. Download the file from your bank again and try once more.".Translate(),
        _ => UnreadableFile
    };

    public static string ForReason(ImportRescueRejectionReason reason) => reason switch
    {
        ImportRescueRejectionReason.SummaryOrReport =>
            "This file looks like a summary or report (category totals and subtotals) rather than a list of individual records. Argo Books imports records like transactions, customers, or products, one per row.".Translate(),
        ImportRescueRejectionReason.NotArgoData =>
            "We couldn't find anything in this file that matches the kind of data Argo Books tracks.".Translate(),
        ImportRescueRejectionReason.EmptyOrUnreadable =>
            "This file didn't contain any readable data to import.".Translate(),
        ImportRescueRejectionReason.FileCouldNotBeOpened => UnreadableFile,
        ImportRescueRejectionReason.TooLarge =>
            "This file is too large to organize automatically. Try splitting it into smaller files and importing them one at a time.".Translate(),
        _ =>
            "This file's layout couldn't be matched to any Argo Books record. Files import best as a simple table with one record per row and a header row.".Translate(),
    };
}
