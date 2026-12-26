using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace ArgoBooks.Core.Services.CentralBankRates;

/// <summary>A rate a central bank published, as an invoice prints it: the rate from the invoice's currency to the seller's, the day it was published, the bank and its table number when it numbers them.</summary>
public sealed record CentralBankRate(decimal Rate, DateTime PublishedOn, string Bank, string? Table);

/// <summary>One day's rates from a central bank: how much of the bank's own currency one unit of each listed currency is worth, or, where the bank quotes the other way round as the ECB does, how much of each currency one unit of the bank's own buys.</summary>
public sealed record CentralBankPublication(DateTime Date, string? Table, IReadOnlyDictionary<string, decimal> PerUnit, bool QuotedPerBankUnit = false);

/// <summary>A central bank's reference rates, read from the bank's own public feed.</summary>
public interface ICentralBankFeed
{
    /// <summary>The bank's short name as an invoice prints it, such as "NBP".</summary>
    string Bank { get; }

    /// <summary>The bank's own currency, which its rates are quoted in.</summary>
    string Currency { get; }

    /// <summary>How many days before the asked day to look for its last publication, which covers holidays and weekly tables.</summary>
    int LookBackDays { get; }

    /// <summary>The publications dated from the first day to the last, for at least the currencies asked for; empty when the bank published none then.</summary>
    Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken);
}

internal static class FeedHttp
{
    public static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static decimal Number(string text) => decimal.Parse(text.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture);

    // A bank answers "not found" for a span with no publication in it, which is an answer rather than a failure.
    public static async Task<string?> GetAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public static Task<string?> GetAsync(HttpClient http, string url, CancellationToken cancellationToken) =>
        GetAsync(http, new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
}

/// <summary>The European Central Bank's euro reference rates, published each TARGET working day at about 16:00 CET.</summary>
public sealed class EcbFeed : ICentralBankFeed
{
    public string Bank => "ECB";
    public string Currency => "EUR";
    public int LookBackDays => 10;

    public async Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken)
    {
        var url = $"https://data-api.ecb.europa.eu/service/data/EXR/D..EUR.SP00.A?startPeriod={FeedHttp.Day(first)}&endPeriod={FeedHttp.Day(last)}&format=csvdata&detail=dataonly";
        var csv = await FeedHttp.GetAsync(http, url, cancellationToken);
        return csv == null ? [] : Parse(csv);
    }

    /// <summary>Reads the bank's CSV, whose rates are units of each currency per euro.</summary>
    public static IReadOnlyList<CentralBankPublication> Parse(string csv)
    {
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
            return [];

        var header = lines[0].Split(',');
        int currency = Array.IndexOf(header, "CURRENCY"), day = Array.IndexOf(header, "TIME_PERIOD"), value = Array.IndexOf(header, "OBS_VALUE");
        if (currency < 0 || day < 0 || value < 0)
            throw new FormatException("The ECB answer has no rate columns.");

        var days = new SortedDictionary<DateTime, Dictionary<string, decimal>>();
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',');
            if (cells.Length <= Math.Max(currency, Math.Max(day, value)) || string.IsNullOrWhiteSpace(cells[value]))
                continue;

            var quote = FeedHttp.Number(cells[value]);
            if (quote <= 0)
                continue;
            var date = DateTime.ParseExact(cells[day], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!days.TryGetValue(date, out var rates))
                days[date] = rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            rates[cells[currency].ToUpperInvariant()] = quote;
        }

        // The quotes are kept as published, since turning them over and back again leaves a rate such as 4.285 a hair short and can round a tax amount down a cent.
        return days.Select(d => new CentralBankPublication(d.Key, null, d.Value, QuotedPerBankUnit: true)).ToList();
    }
}

/// <summary>Narodowy Bank Polski's average rates: table A each working day, and table B for other currencies each Wednesday.</summary>
public sealed class NbpFeed : ICentralBankFeed
{
    public string Bank => "NBP";
    public string Currency => "PLN";
    public int LookBackDays => 14;

    public async Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken)
    {
        var result = new List<CentralBankPublication>(await TableAsync(http, "A", first, last, cancellationToken));
        if (currencies.Any(c => !string.Equals(c, Currency, StringComparison.OrdinalIgnoreCase) && !result.Any(p => p.PerUnit.ContainsKey(c))))
            result.AddRange(await TableAsync(http, "B", first, last, cancellationToken));
        return result.OrderBy(p => p.Date).ToList();
    }

    private static async Task<IReadOnlyList<CentralBankPublication>> TableAsync(HttpClient http, string table, DateTime first, DateTime last, CancellationToken cancellationToken)
    {
        var url = $"https://api.nbp.pl/api/exchangerates/tables/{table}/{FeedHttp.Day(first)}/{FeedHttp.Day(last)}/?format=json";
        var json = await FeedHttp.GetAsync(http, url, cancellationToken);
        return json == null ? [] : Parse(json);
    }

    /// <summary>Reads the bank's JSON tables, whose "mid" rates are złoty per unit of each currency.</summary>
    public static IReadOnlyList<CentralBankPublication> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new List<CentralBankPublication>();
        foreach (var table in document.RootElement.EnumerateArray())
        {
            var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var rate in table.GetProperty("rates").EnumerateArray())
            {
                if (rate.GetProperty("mid").GetDecimal() is var mid and > 0)
                    rates[rate.GetProperty("code").GetString()!.ToUpperInvariant()] = mid;
            }

            var date = DateTime.ParseExact(table.GetProperty("effectiveDate").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            result.Add(new CentralBankPublication(date, table.GetProperty("no").GetString(), rates));
        }

        return result;
    }
}

/// <summary>Česká národní banka's daily fixing, published each working day at 14:30 and valid until the next one.</summary>
public sealed class CnbFeed : ICentralBankFeed
{
    public string Bank => "CNB";
    public string Currency => "CZK";
    public int LookBackDays => 0;

    public async Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken)
    {
        var json = await FeedHttp.GetAsync(http, $"https://api.cnb.cz/cnbapi/exrates/daily?date={FeedHttp.Day(last)}&lang=EN", cancellationToken);
        return json == null ? [] : Parse(json);
    }

    /// <summary>Reads the bank's JSON, whose rates are koruna per "amount" units of each currency, and which for a day without a fixing gives the one still valid.</summary>
    public static IReadOnlyList<CentralBankPublication> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var days = new SortedDictionary<DateTime, Dictionary<string, decimal>>();
        foreach (var rate in document.RootElement.GetProperty("rates").EnumerateArray())
        {
            var amount = rate.GetProperty("amount").GetDecimal();
            var value = rate.GetProperty("rate").GetDecimal();
            if (amount <= 0 || value <= 0)
                continue;

            var date = DateTime.ParseExact(rate.GetProperty("validFor").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!days.TryGetValue(date, out var rates))
                days[date] = rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            rates[rate.GetProperty("currencyCode").GetString()!.ToUpperInvariant()] = value / amount;
        }

        return days.Select(d => new CentralBankPublication(d.Key, null, d.Value)).ToList();
    }
}

/// <summary>Magyar Nemzeti Bank's official rates, published each working day, read from the bank's own web service.</summary>
public sealed class MnbFeed : ICentralBankFeed
{
    // The bank's service description names this plain address, and its secure address refuses the same requests.
    private const string ServiceUrl = "http://www.mnb.hu/arfolyamok.asmx";

    public string Bank => "MNB";
    public string Currency => "HUF";
    public int LookBackDays => 10;

    public async Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken)
    {
        var names = string.Join(",", currencies.Where(c => !string.Equals(c, Currency, StringComparison.OrdinalIgnoreCase)));
        if (names.Length == 0)
            return [];

        var body = "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                   + "<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:web=\"http://www.mnb.hu/webservices/\"><soap:Body><web:GetExchangeRates>"
                   + $"<web:startDate>{FeedHttp.Day(first)}</web:startDate><web:endDate>{FeedHttp.Day(last)}</web:endDate>"
                   + $"<web:currencyNames>{WebUtility.HtmlEncode(names)}</web:currencyNames>"
                   + "</web:GetExchangeRates></soap:Body></soap:Envelope>";
        var request = new HttpRequestMessage(HttpMethod.Post, ServiceUrl) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
        request.Headers.Add("SOAPAction", "\"http://www.mnb.hu/webservices/MNBArfolyamServiceSoap/GetExchangeRates\"");
        var xml = await FeedHttp.GetAsync(http, request, cancellationToken);
        return xml == null ? [] : Parse(xml);
    }

    /// <summary>Reads the bank's answer, which carries the rates as a document inside the reply, in forint per "unit" units with a decimal comma.</summary>
    public static IReadOnlyList<CentralBankPublication> Parse(string soap)
    {
        var inner = XDocument.Parse(soap).Descendants().FirstOrDefault(e => e.Name.LocalName == "GetExchangeRatesResult")?.Value;
        if (string.IsNullOrWhiteSpace(inner))
            return [];

        var result = new List<CentralBankPublication>();
        foreach (var day in XDocument.Parse(inner).Descendants("Day"))
        {
            var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var rate in day.Elements("Rate"))
            {
                var unit = FeedHttp.Number((string?)rate.Attribute("unit") ?? "1");
                if (string.IsNullOrWhiteSpace(rate.Value) || unit <= 0)
                    continue;
                if (FeedHttp.Number(rate.Value) is var value and > 0)
                    rates[((string?)rate.Attribute("curr") ?? string.Empty).ToUpperInvariant()] = value / unit;
            }

            var date = DateTime.ParseExact((string)day.Attribute("date")!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            result.Add(new CentralBankPublication(date, null, rates));
        }

        return result.OrderBy(p => p.Date).ToList();
    }
}

/// <summary>A central bank that holds its currency at a fixed rate to the US dollar and publishes that rate every day, such as the UAE's 3.6725 dirhams.</summary>
public sealed class PeggedFeed(string bank, string currency, decimal perUsDollar) : ICentralBankFeed
{
    public string Bank => bank;
    public string Currency => currency;
    public int LookBackDays => 0;

    public Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CentralBankPublication>>(
            [new CentralBankPublication(last.Date, null, new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["USD"] = perUsDollar })]);
}
