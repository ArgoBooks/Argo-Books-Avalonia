using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using static ArgoBooks.Core.Services.Integrations.SquareDayBuilder;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Reads the connected Square account through argorobots.com and works out what a sync would bring into the books.</summary>
public class SquareFeedSync(FeedApiClient api, SalesTaxRulesService? rules = null)
{
    /// <summary>Orders can reach Square up to 72 hours after the sale, so each check reads the days before the last one imported again.</summary>
    public const int LateDays = 3;

    /// <summary>How many days back the settings remember each imported day, well past the days a check reads again.</summary>
    private const int KeptDays = 10;

    private const int MaxPages = 200;

    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;

    /// <summary>Reads the business's name, currency and locations, and sets the categories a new connection has none for.</summary>
    public async Task ReadMerchantAsync(CompanyData data, CancellationToken ct = default)
    {
        var square = data.Settings.Integrations.Square;
        var token = TokenOf(square);

        var answer = await api.ReadAsync(token, "merchant", null, ct);
        var merchant = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("merchant", out var m) ? m : answer;
        square.MerchantName = Str(merchant, "business_name") ?? square.MerchantName;
        square.MerchantId = Str(merchant, "id") ?? square.MerchantId;
        square.Currency = Str(merchant, "currency") ?? square.Currency;

        var listed = await api.ReadAsync(token, "locations", null, ct);
        var known = square.Locations.ToDictionary(l => l.Id, StringComparer.Ordinal);
        var locations = new List<SquareLocationSetting>();
        foreach (var location in Arr(listed, "locations"))
        {
            if (Str(location, "id") is not { } id || locations.Any(l => l.Id == id))
                continue;
            locations.Add(new SquareLocationSetting
            {
                Id = id,
                Name = Str(location, "name") ?? id,
                Timezone = Str(location, "timezone"),
                // A location the seller closed has nothing to bring in, so only open ones start included.
                Included = known.TryGetValue(id, out var before) ? before.Included : Str(location, "status") != "INACTIVE"
            });
        }
        if (locations.Count > 0)
            square.Locations = locations;

        SquareImporter.EnsureCategories(data);
    }

    /// <summary>What Square has that the books don't: each included location's changed days up to yesterday, and the payouts not yet stored.</summary>
    public async Task<SquareSyncPreview> CheckAsync(CompanyData data, DateTimeOffset now, CancellationToken ct = default)
    {
        var square = data.Settings.Integrations.Square;
        var token = TokenOf(square);
        if (square.Currency == null || square.Locations.Count == 0)
            await ReadMerchantAsync(data, ct);

        var currency = ImportLookup.NormalizeCurrency(square.Currency, ImportLookup.NormalizeCurrency(data.Settings.Localization.Currency));
        var catalog = new TaxCodeCatalog(data, _rules);
        var taxCodes = new SquareTaxCodes(data, catalog, _rules);
        var days = new List<SquareDay>();
        var quietDates = new HashSet<DateTime>();
        var activeDates = new HashSet<DateTime>();
        var taxesAdded = 0;
        DateTimeOffset? payoutsFrom = null;

        foreach (var location in square.Locations.Where(l => l.Included))
        {
            var zone = Zone(location.Timezone);
            var today = TimeZoneInfo.ConvertTime(now, zone).Date;
            var to = today.AddDays(-1);
            var imported = square.ImportedDays.Where(d => d.LocationId == location.Id).ToList();
            var last = imported.Count == 0 ? (DateTime?)null : imported.Max(d => d.Date.Date);
            var importFrom = square.ImportFrom?.Date ?? today;
            var from = last is { } lastDay && lastDay.AddDays(-LateDays) > importFrom ? lastDay.AddDays(-LateDays) : importFrom;
            if (from > to)
                continue;

            var start = StartOf(from, zone);
            var end = StartOf(to.AddDays(1), zone);
            if (payoutsFrom == null || start < payoutsFrom)
                payoutsFrom = start;

            var window = new Dictionary<string, object>
            {
                ["location_id"] = location.Id,
                ["begin_time"] = Rfc3339(start),
                ["end_time"] = Rfc3339(end)
            };
            var reads = new SquareLocationReads(
                await ListAsync(token, "orders", new Dictionary<string, object>
                {
                    ["location_ids"] = new[] { location.Id },
                    ["closed_from"] = Rfc3339(start),
                    ["closed_to"] = Rfc3339(end)
                }, "orders", ct),
                await ListAsync(token, "payments", window, "payments", ct),
                await ListAsync(token, "refunds", window, "refunds", ct));
            var built = Build(location.Id, location.Name, zone, currency, from, to, reads);

            foreach (var day in built)
            {
                activeDates.Add(day.Date);
                foreach (var tax in day.Detail!.Taxes)
                {
                    if (square.TaxCodes.Any(t => t.SquareTaxId == tax.Key))
                        continue;
                    square.TaxCodes.Add(new SquareTaxSetting
                    {
                        SquareTaxId = tax.Key,
                        SquareName = tax.Name,
                        Percentage = tax.Percent,
                        TaxCodeId = taxCodes.BestCode(tax, day.Date)
                    });
                    taxesAdded++;
                }

                if (imported.FirstOrDefault(d => d.Date.Date == day.Date)?.Fingerprint == day.Detail.Fingerprint)
                    continue;
                days.Add(day with { Detail = day.Detail with { Replaces = SquareImporter.HasRecords(data, day.Date, location.Id) } });
            }

            // A day imported before that Square now has nothing for is offered empty, so its records come out.
            foreach (var gone in imported.Where(d => d.Date.Date >= from && d.Date.Date <= to && built.All(b => b.Date != d.Date.Date)))
            {
                if (SquareImporter.HasRecords(data, gone.Date.Date, location.Id))
                    days.Add(new SquareDay(gone.Date.Date, location.Name, 0, 0, 0, 0, 0, 0, 0,
                        Detail: new SquareDayDetail(location.Id, [], [], 0, 0, string.Empty, Replaces: true)));
            }

            for (var date = last is { } after && after >= from ? after.AddDays(1) : from; date <= to; date = date.AddDays(1))
                quietDates.Add(date);
        }

        List<SquarePayout> payouts = payoutsFrom is { } since ? await PayoutsAsync(data, token, since, now, currency, ct) : [];
        quietDates.ExceptWith(activeDates);
        return new SquareSyncPreview(
            currency,
            days.OrderBy(d => d.Date).ThenBy(d => d.LocationName, StringComparer.CurrentCulture).ToList(),
            payouts,
            quietDates.Order().ToList(),
            taxesAdded);
    }

    /// <summary>Fetches the exchange rates the preview's records need, then imports it.</summary>
    public static async Task<SquareImportCreation> ImportAsync(
        CompanyData data, SquareSyncPreview preview, DateTime now, IProgress<int>? rateProgress = null, IErrorLogger? logger = null,
        SalesTaxRulesService? rules = null, CancellationToken ct = default)
    {
        await IntegrationRates.EnsureAsync(preview.RateAmounts, data.Settings.Localization.Currency, rateProgress, logger, ct);
        return Import(data, preview, now, rules);
    }

    /// <summary>Writes the preview into the books as one undoable change and records the sync.</summary>
    public static SquareImportCreation Import(CompanyData data, SquareSyncPreview preview, DateTime now, SalesTaxRulesService? rules = null)
    {
        // Undo puts back what each day replaced, which only works when no day is replaced twice in one import.
        if (preview.Days.Select(d => (d.Detail?.LocationId, d.Date.Date)).Distinct().Count() != preview.Days.Count)
            throw new ArgumentException("A Square preview holds each location's day once.", nameof(preview));

        var square = data.Settings.Integrations.Square;
        var creation = new SquareImportCreation
        {
            Pre = data.IdCounters.Clone(),
            PreviousSyncTime = square.LastSyncTime,
            Before = SquareSyncState.Of(square)
        };

        try
        {
            new SquareImporter(rules).Import(data, preview, creation);
            // A Square line can match a product that tracks stock, and redo moves stock, so the first import has to as well.
            creation.ApplyStock(data);
        }
        catch
        {
            creation.Post = data.IdCounters.Clone();
            creation.Undo(data);
            throw;
        }

        foreach (var day in preview.Days)
        {
            if (day.Detail is not { } detail)
                continue;
            square.ImportedDays.RemoveAll(d => d.LocationId == detail.LocationId && d.Date.Date == day.Date.Date);
            if (detail.Fingerprint.Length > 0)
                square.ImportedDays.Add(new SquareImportedDay { LocationId = detail.LocationId, Date = day.Date.Date, Fingerprint = detail.Fingerprint });
        }
        foreach (var location in square.ImportedDays.GroupBy(d => d.LocationId).ToList())
        {
            var keepFrom = location.Max(d => d.Date).AddDays(-KeptDays);
            square.ImportedDays.RemoveAll(d => d.LocationId == location.Key && d.Date < keepFrom);
        }

        square.LastSyncTime = now;
        creation.NewSyncTime = now;
        creation.After = SquareSyncState.Of(square);
        Record(square, now, "imported", preview.Days.Count(d => d.Detail?.Fingerprint.Length > 0), preview.Payouts.Count);
        creation.Post = data.IdCounters.Clone();
        data.MarkAsModified();
        return creation;
    }

    /// <summary>Adds a sync to the Settings status list.</summary>
    public static void Record(SquareIntegrationSettings square, DateTime now, string outcome, int days = 0, int payouts = 0) =>
        FeedConnectionEnd.AddHistory(square.SyncHistory, new FeedSyncRecord { At = now, Outcome = outcome, Days = days, Payouts = payouts });

    private static string TokenOf(SquareIntegrationSettings square) =>
        square.ConnectionToken ?? throw new FeedApiException("INVALID_CONNECTION", "Square is not connected.");

    private static string Rfc3339(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Every item of a list Square pages with a cursor.</summary>
    private async Task<List<JsonElement>> ListAsync(string token, string op, Dictionary<string, object> parameters, string field, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        string? cursor = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var query = new Dictionary<string, object>(parameters);
            if (cursor != null)
                query["cursor"] = cursor;
            var answer = await api.ReadAsync(token, op, query, ct);
            items.AddRange(Arr(answer, field).Select(e => e.Clone()));
            cursor = Str(answer, "cursor");
            if (string.IsNullOrEmpty(cursor))
                break;
        }
        return items;
    }

    /// <summary>Payouts sent since the window began that are not stored yet, each with the deposit it matches in the bank statements.</summary>
    private async Task<List<SquarePayout>> PayoutsAsync(
        CompanyData data, string token, DateTimeOffset since, DateTimeOffset now, string currency, CancellationToken ct)
    {
        var square = data.Settings.Integrations.Square;
        var found = new Dictionary<string, (DateTime Arrival, decimal Amount, string Status, string Currency)>(StringComparer.Ordinal);
        foreach (var location in square.Locations.Where(l => l.Included))
        {
            var window = new Dictionary<string, object>
            {
                ["location_id"] = location.Id,
                ["begin_time"] = Rfc3339(since),
                ["end_time"] = Rfc3339(now)
            };
            foreach (var payout in await ListAsync(token, "payouts", window, "payouts", ct))
            {
                var id = Str(payout, "id");
                var status = Str(payout, "status");
                var minor = Minor(payout, "amount_money");
                if (id == null || status is not ("SENT" or "PAID") || minor <= 0 || found.ContainsKey(id)
                    || square.ImportedPayouts.Any(p => p.PayoutId == id))
                    continue;
                var payoutCurrency = ImportLookup.NormalizeCurrency(MoneyCurrency(payout, "amount_money"), currency);
                var arrival = DateTime.TryParseExact(Str(payout, "arrival_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var a)
                    ? a
                    : LocalDay(Str(payout, "created_at"), Zone(location.Timezone)) ?? now.Date;
                found[id] = (arrival, ArgoMoney.ToDecimal(minor, payoutCurrency), status, payoutCurrency);
            }
        }

        return Match(data, found.Select(p => new SquarePayout(p.Key, p.Value.Arrival, p.Value.Amount, p.Value.Status, SquarePayoutMatch.NotFound,
            Currency: p.Value.Currency)).ToList());
    }

    /// <summary>Pairs each payout with an open deposit within one minor unit or 1% and the matching window of its arrival, else says whether the statements reach that date.</summary>
    public static List<SquarePayout> Match(CompanyData data, IReadOnlyList<SquarePayout> payouts, BankMatchingOptions? options = null)
    {
        var window = (options ?? new BankMatchingOptions()).DateWindowDays;
        var companyCurrency = ImportLookup.NormalizeCurrency(data.Settings.Localization.Currency);
        var lines = data.BankImportSessions.SelectMany(s => s.Lines).ToList();
        var coverage = lines.Count == 0 ? DateTime.MinValue : lines.Max(l => l.Date.Date);
        var claimed = new HashSet<BankStatementLine>();
        var result = new List<SquarePayout>();

        foreach (var payout in payouts.OrderBy(p => p.ArrivalDate).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            var currency = ImportLookup.NormalizeCurrency(payout.Currency, companyCurrency);
            var minor = ArgoMoney.ToMinorUnits(payout.Amount, currency);
            var line = lines.FirstOrDefault(l => l.SquarePayoutId == payout.Id)
                       ?? lines
                           .Where(l => !claimed.Contains(l) && l.Amount > 0 && l.SquarePayoutId == null
                                       && l.MatchStatus is not (BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored)
                                       && ImportLookup.NormalizeCurrency(l.Currency, companyCurrency) == currency)
                           .Select(l => (Line: l, Days: Math.Abs((l.Date.Date - payout.ArrivalDate.Date).TotalDays),
                               Off: Math.Abs(ArgoMoney.ToMinorUnits(l.Amount, currency) - minor)))
                           .Where(c => c.Days <= window && (c.Off <= 1 || c.Off <= (long)Math.Round(minor * 0.01m, MidpointRounding.AwayFromZero)))
                           .OrderBy(c => c.Days).ThenBy(c => c.Off)
                           .Select(c => c.Line)
                           .FirstOrDefault();

            if (line != null)
            {
                claimed.Add(line);
                result.Add(payout with { Match = SquarePayoutMatch.Matched, BankLineDate = line.Date.Date, BankLineDescription = line.Description });
            }
            else
            {
                result.Add(payout with { Match = coverage < payout.ArrivalDate.Date ? SquarePayoutMatch.AwaitingStatement : SquarePayoutMatch.NotFound });
            }
        }
        return result;
    }
}
