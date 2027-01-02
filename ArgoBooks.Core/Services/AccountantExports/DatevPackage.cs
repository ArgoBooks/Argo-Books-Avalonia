using System.Globalization;
using System.IO.Compression;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>One file of an export, by the name it is saved under.</summary>
public sealed record ExportFile(string Name, byte[] Content);

/// <summary>A financial year's DATEV files: a booking batch for each month, as DATEV recommends one file per posting period, the customers and suppliers, and labels for the accounts the owner numbered themselves.</summary>
public static class DatevPackage
{
    public static (IReadOnlyList<ExportFile> Files, DatevExport Export) Build(CompanyData data, DateTime yearStart, DateTime yearEnd,
        AccountantExportSettings settings, DateTime createdAt)
    {
        var chart = settings.DatevChart;
        var export = new DatevBookingBuilder(data, yearStart, yearEnd, chart, settings.AccountsFor(chart)).Build();
        var client = new DatevClient(settings.DatevAdviserNumber.Trim(), settings.DatevClientNumber.Trim());
        var currency = string.IsNullOrEmpty(data.Settings.Localization.Currency) ? "EUR" : data.Settings.Localization.Currency;

        var files = new List<ExportFile>();
        foreach (var month in export.Bookings.GroupBy(b => new DateTime(b.Date.Year, b.Date.Month, 1)).OrderBy(g => g.Key))
        {
            var from = month.Key < yearStart.Date ? yearStart.Date : month.Key;
            var monthEnd = month.Key.AddMonths(1).AddDays(-1);
            var to = monthEnd > yearEnd.Date ? yearEnd.Date : monthEnd;
            var period = month.Key.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var text = DatevFiles.BookingBatch(month, client, chart, yearStart, from, to, currency,
                "Argo Books " + month.Key.ToString("MM/yyyy", CultureInfo.InvariantCulture), createdAt);
            files.Add(new ExportFile(DatevFiles.FileName("Buchungsstapel_" + period), DatevFiles.Encode(text)));
        }

        if (export.Contacts.Count > 0)
            files.Add(new ExportFile(DatevFiles.FileName("Debitoren_Kreditoren"),
                DatevFiles.Encode(DatevFiles.Contacts(export.Contacts, client, chart, yearStart, createdAt))));

        var ownNumbers = export.Accounts
            .Where(a => DatevCharts.NameOf(chart, a.Number) == null)
            .GroupBy(a => a.Number)
            .Select(g => new DatevAccount(g.Key, g.First().Name))
            .ToList();
        if (ownNumbers.Count > 0)
            files.Add(new ExportFile(DatevFiles.FileName("Kontenbeschriftungen"),
                DatevFiles.Encode(DatevFiles.AccountLabels(ownNumbers, client, chart, yearStart, createdAt))));

        return (files, export);
    }

    public static void WriteZip(Stream destination, IEnumerable<ExportFile> files)
    {
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var file in files)
        {
            using var entry = zip.CreateEntry(file.Name, CompressionLevel.Optimal).Open();
            entry.Write(file.Content);
        }
    }
}

/// <summary>Which countries each accountant export is offered in, and the financial years it can cover.</summary>
public static class AccountantExportAvailability
{
    /// <summary>GIFI is how a Canadian corporation reports its statements with its T2 return.</summary>
    public static bool OffersGifi(string? country) => Countries.Find(country)?.Code == "CA";

    /// <summary>DATEV's SKR 03 and SKR 04 are German charts; Austria books in SKR 07, which DATEV does not publish.</summary>
    public static bool OffersDatev(string? country) => Countries.Find(country)?.Code == "DE";

    /// <summary>Domínio, Thomson Reuters' accounting system, is what most Brazilian contadores keep their clients' books in.</summary>
    public static bool OffersDominio(string? country) => EInvoicing.EInvoicingRelease.Brazil && Countries.Find(country)?.Code == "BR";

    /// <summary>Each financial year from the one holding the company's first record to the one holding today, newest first, by the year each ends in.</summary>
    public static IReadOnlyList<int> FinancialYears(CompanyData data, DateTime today)
    {
        var yearStart = FinancialYear.For(data);
        var dates = data.Revenues.Select(r => r.Date)
            .Concat(data.Expenses.Select(e => e.Date))
            .Concat(data.Payments.Select(p => p.Date))
            .Concat(data.OwnerMoney.Select(o => o.Date))
            .Concat(data.LoanEntries.Select(l => l.Date))
            .ToList();
        var last = yearStart.EndYearOf(today);
        var first = dates.Count == 0 ? last : Math.Min(last, yearStart.EndYearOf(dates.Min()));
        return Enumerable.Range(first, last - first + 1).Reverse().ToList();
    }

    /// <summary>The year an export starts on: the last one to have ended, which is the one being filed, or the current one for a company in its first year.</summary>
    public static int DefaultYear(IReadOnlyList<int> years, CompanyData data, DateTime today)
    {
        var lastEnded = FinancialYear.For(data).EndYearOf(today) - 1;
        return years.Contains(lastEnded) ? lastEnded : years.FirstOrDefault(today.Year);
    }
}
