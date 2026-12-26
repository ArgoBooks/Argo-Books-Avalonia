using System.Runtime.ExceptionServices;
using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>The Steam days waiting for the books, one per date, and the watermark the import stores once they are in.</summary>
public record SteamSyncPreview(IReadOnlyList<SteamDay> Days, string? Highwatermark, int UpdatedDays)
{
    private const string Currency = "USD";

    public bool HasActivity => Days.Count > 0;

    /// <summary>True when every changed day was read and none was left out for a filed period, so storing the watermark skips nothing.</summary>
    public bool NothingLeftOut { get; init; }

    /// <summary>Whether importing stores the watermark: always after an import, and with no days when the changed days held no money, so they are not counted as waiting again.</summary>
    public bool StoresWatermark => Highwatermark != null && (HasActivity || NothingLeftOut);

    /// <summary>Each game's sales for its day, in US dollars.</summary>
    public IReadOnlyList<IncomingAmount> Sales => Amounts(g => g.Sales, keepZero: true);

    /// <summary>Each game's share to Steam, which is below zero on a day of more refunds than sales.</summary>
    public IReadOnlyList<IncomingAmount> Fees => Amounts(g => g.Fee, keepZero: false);

    public IReadOnlyList<IncomingAmount> Refunds => Amounts(g => g.Refunds, keepZero: false);

    /// <summary>The sales tax and VAT Steam collected and pays itself, which the import leaves out of the sales.</summary>
    public decimal SteamTax => Days.SelectMany(d => d.Games).Sum(g => g.SteamTax);

    /// <summary>The preview without the days in a filed sales tax period, and how many days were left out.</summary>
    public SteamSyncPreview WithoutFiledPeriods(CompanyData data, out int leftOut)
    {
        var open = Days.Where(d => !FiledPeriodLock.IsLocked(data, d.Date)).ToList();
        leftOut = Days.Count - open.Count;
        // The filed days are asked for again by a later sync, so a preview left with no days keeps the old watermark.
        return leftOut == 0 ? this : this with
        {
            Days = open,
            UpdatedDays = open.Count(d => SteamSyncService.HasSteamRecords(data, d.Date)),
            NothingLeftOut = false
        };
    }

    public static SteamSyncPreview Empty() => new([], null, 0);

    private List<IncomingAmount> Amounts(Func<SteamGameDay, decimal> amount, bool keepZero) =>
        Days.SelectMany(d => d.Games.Select(g => new IncomingAmount(amount(g), Currency, d.Date)))
            .Where(a => keepZero || a.Amount != 0)
            .ToList();
}

/// <summary>Reads the Steam days that changed since the last sync and writes each one into the books, replacing what an earlier sync wrote for it.</summary>
public class SteamSyncService(SteamApiClient client, int parallelDays = 4)
{
    public async Task<SteamSyncPreview> PreviewAsync(
        CompanyData data, IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var steam = data.Settings.Integrations.Steam;
        if (!steam.Connected || string.IsNullOrWhiteSpace(steam.ApiKey))
            return SteamSyncPreview.Empty();

        var key = steam.ApiKey.Trim();
        var changed = await client.GetChangedDatesAsync(key, steam.Highwatermark ?? "0", ct);
        var dates = InWindow(data, changed.Dates);

        var sales = new SteamDaySales[dates.Count];
        using var gate = new SemaphoreSlim(Math.Max(1, parallelDays));
        // One failed day fails the sync, so the days still waiting are stopped rather than each retried.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception? failure = null;
        var done = 0;
        var progressLock = new object();
        try
        {
            await Task.WhenAll(dates.Select(async (date, i) =>
            {
                await gate.WaitAsync(stop.Token);
                // The next day waits until this one has cancelled or reported, so a failure or cancel stops it from starting.
                try
                {
                    try
                    {
                        sales[i] = await client.GetDaySalesAsync(key, date.Raw, stop.Token);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
                    {
                        Interlocked.CompareExchange(ref failure, ex, null);
                        stop.Cancel();
                        throw;
                    }

                    lock (progressLock)
                        progress?.Report((++done, dates.Count));
                }
                finally
                {
                    gate.Release();
                }
            }));
        }
        catch
        {
            ct.ThrowIfCancellationRequested();
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
            throw;
        }

        var days = new List<SteamDay>();
        var updated = 0;
        foreach (var day in sales.Select(SteamDayBuilder.Build))
        {
            var inBooks = HasSteamRecords(data, day.Date);
            // A day Steam emptied still has to be read when an earlier sync wrote it, so its records come out.
            if (day.Games.Count == 0 && !inBooks) continue;
            days.Add(day);
            if (inBooks) updated++;
        }

        return new SteamSyncPreview(days, changed.Highwatermark, updated) { NothingLeftOut = true };
    }

    /// <summary>How many changed days are waiting, read from one request and not the days' sales.</summary>
    public async Task<int> CountWaitingDaysAsync(CompanyData data, CancellationToken ct = default)
    {
        var steam = data.Settings.Integrations.Steam;
        if (!steam.Connected || string.IsNullOrWhiteSpace(steam.ApiKey))
            return 0;

        var changed = await client.GetChangedDatesAsync(steam.ApiKey.Trim(), steam.Highwatermark ?? "0", ct);
        return InWindow(data, changed.Dates).Count(d => !FiledPeriodLock.IsLocked(data, d.Date));
    }

    /// <summary>Caches the rates for the days about to land first, or every record on an uncached day shows Pending and never recovers.</summary>
    public async Task<SteamImportCreation> ImportPreviewAsync(
        CompanyData data, SteamSyncPreview preview, IProgress<int>? rateProgress = null, CancellationToken ct = default)
    {
        await IntegrationRates.EnsureAsync(
            preview.Sales.Concat(preview.Fees).Concat(preview.Refunds),
            data.Settings.Localization.Currency,
            rateProgress,
            ct: ct);

        return ImportPreview(data, preview);
    }

    public SteamImportCreation ImportPreview(CompanyData data, SteamSyncPreview preview)
    {
        // Undo puts back what each day replaced, which only works when no day is replaced twice in one import.
        if (preview.Days.Select(d => d.Date.Date).Distinct().Count() != preview.Days.Count)
            throw new ArgumentException("A Steam preview holds each day once.", nameof(preview));

        var steam = data.Settings.Integrations.Steam;
        var creation = new SteamImportCreation
        {
            Pre = data.IdCounters.Clone(),
            PreviousHighwatermark = steam.Highwatermark,
            PreviousSyncTime = steam.LastSyncTime
        };

        try
        {
            new SteamImporter().Import(data, preview.Days, creation);
            // A Steam line can match a product that tracks stock, and redo moves stock, so the first import has to as well.
            creation.ApplyStock(data);
        }
        catch
        {
            creation.Post = data.IdCounters.Clone();
            creation.Undo(data);
            throw;
        }

        if (preview.StoresWatermark)
        {
            steam.Highwatermark = preview.Highwatermark;
            steam.LastSyncTime = DateTime.Now;
        }

        creation.NewHighwatermark = steam.Highwatermark;
        creation.NewSyncTime = steam.LastSyncTime;
        creation.Post = data.IdCounters.Clone();
        data.MarkAsModified();
        return creation;
    }

    internal static bool HasSteamRecords(CompanyData data, DateTime date)
    {
        var (revenues, expenses, _) = SteamImporter.RecordsOn(data, date);
        return revenues.Count > 0 || expenses.Count > 0;
    }

    /// <summary>The changed dates from the first day to bring in through tomorrow, each once and in order.</summary>
    private static List<(string Raw, DateTime Date)> InWindow(CompanyData data, IReadOnlyList<string> rawDates)
    {
        var from = (data.Settings.Integrations.Steam.ImportFrom ?? new DateTime(DateTime.Today.Year, 1, 1)).Date;
        // Steam's days run on Pacific Time, so its today can be tomorrow here and the other way round.
        var to = DateTime.Today.AddDays(1);

        return rawDates
            .Select(raw => (Raw: raw, Date: SteamDayBuilder.ParseDate(raw)))
            .Where(d => d.Date >= from && d.Date <= to)
            .DistinctBy(d => d.Date)
            .OrderBy(d => d.Date)
            .ToList();
    }
}
