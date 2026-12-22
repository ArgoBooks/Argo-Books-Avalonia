using System.Globalization;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Whether a group is a game's store sales or its in-game purchases.</summary>
public enum SteamRevenueKind { GameSales, InGamePurchases }

/// <summary>One package or in-game item of a game's day.</summary>
public record SteamLine(string Name, int UnitsSold, decimal Sales);

/// <summary>One game's figures for one day, in US dollars.</summary>
public record SteamGameDay(
    SteamRevenueKind Kind,
    string GroupId,
    string GameName,
    IReadOnlyList<SteamLine> Lines,
    decimal Sales,
    decimal Refunds,
    decimal SteamTax,
    decimal Fee,
    int UnitsSold,
    int UnitsRefunded,
    string Reference);

/// <summary>Every game that sold or refunded on one day.</summary>
public record SteamDay(DateTime Date, IReadOnlyList<SteamGameDay> Games);

/// <summary>Turns one Steam day's sales rows into per-game figures.</summary>
public static class SteamDayBuilder
{
    private static readonly string[] DateFormats = ["yyyy/MM/dd", "yyyy-MM-dd", "yyyyMMdd"];

    public static SteamDay Build(SteamDaySales sales)
    {
        var date = ParseDate(sales.RawDate);
        var games = new List<SteamGameDay>();

        // Retail activations carry no money, so only Steam store sales and in-game purchases are grouped.
        var packageRows = sales.Rows.Where(r => r.LineItemType == "Package" && r.PackageSaleType == "Steam");
        foreach (var group in packageRows.GroupBy(r => r.PrimaryAppId > 0 ? r.PrimaryAppId.ToString(CultureInfo.InvariantCulture) : "p" + r.PackageId.ToString(CultureInfo.InvariantCulture)))
            AddGame(games, sales, date, SteamRevenueKind.GameSales, group.Key, group.ToList());

        foreach (var group in sales.Rows.Where(r => r.LineItemType == "MicroTxn").GroupBy(r => r.AppId))
            AddGame(games, sales, date, SteamRevenueKind.InGamePurchases, group.Key.ToString(CultureInfo.InvariantCulture), group.ToList());

        return new SteamDay(date, games.OrderBy(g => g.Reference, StringComparer.Ordinal).ToList());
    }

    public static decimal ShareRate(int tier) => tier switch
    {
        1 => 0.25m,
        2 => 0.20m,
        _ => 0.30m
    };

    public static DateTime ParseDate(string raw)
    {
        if (DateTime.TryParseExact(raw?.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.Date;
        throw new FormatException($"Steam date '{raw}' is not in a known format.");
    }

    public static string DayPrefix(DateTime date) => "STEAM-" + date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-";

    private static void AddGame(List<SteamGameDay> games, SteamDaySales sales, DateTime date, SteamRevenueKind kind, string groupId, List<SteamSalesRow> rows)
    {
        var inGame = kind == SteamRevenueKind.InGamePurchases;

        // Tax on a refund is handed back by Steam, so only the part without tax is a refund of the sale.
        decimal RowRefunds(SteamSalesRow r)
        {
            var gross = r.GrossSalesUsd + r.GrossReturnsUsd;
            var k = gross != 0 ? r.NetTaxUsd / gross : 0m;
            return Math.Abs(r.GrossReturnsUsd) * (1 - k);
        }

        var refunds = Round(rows.Sum(RowRefunds));
        var net = Round(rows.Sum(r => r.NetSalesUsd));
        var total = net + refunds;
        var tax = Round(rows.Sum(r => r.NetTaxUsd));
        var fee = Round(rows.Sum(r => r.NetSalesUsd * ShareRate(r.RevenueShareTier)));

        if (total == 0 && refunds == 0 && fee == 0)
            return;

        var lines = rows
            .GroupBy(r => inGame ? r.GameItemId : r.PackageId)
            .OrderBy(g => g.Key)
            .Select(g => new
            {
                Name = inGame ? ItemName(sales, rows[0].AppId, g.Key) : PackageName(sales, g.Key),
                Units = g.Sum(r => r.GrossUnitsSold),
                Sales = Round(g.Sum(r => r.NetSalesUsd + RowRefunds(r)))
            })
            .ToList();

        // The largest line takes the rounding difference so the lines add up to the group's sales.
        if (lines.Count > 0)
        {
            var difference = total - lines.Sum(l => l.Sales);
            var largest = lines.IndexOf(lines.OrderByDescending(l => Math.Abs(l.Sales)).First());
            lines[largest] = lines[largest] with { Sales = lines[largest].Sales + difference };
        }

        var kept = lines.Where(l => l.Sales != 0 || l.Units != 0).Select(l => new SteamLine(l.Name, l.Units, l.Sales)).ToList();

        games.Add(new SteamGameDay(
            kind, groupId, GameName(sales, rows, groupId, inGame), kept, total, refunds, tax, fee,
            rows.Sum(r => r.GrossUnitsSold), rows.Sum(r => Math.Abs(r.GrossUnitsReturned)),
            DayPrefix(date) + groupId + (inGame ? "-IAP" : "")));
    }

    private static string GameName(SteamDaySales sales, List<SteamSalesRow> rows, string groupId, bool inGame)
    {
        if (!inGame && groupId.StartsWith('p'))
            return PackageName(sales, rows[0].PackageId);

        var appId = long.Parse(groupId, CultureInfo.InvariantCulture);
        if (sales.Apps.TryGetValue(appId, out var app) && !string.IsNullOrWhiteSpace(app))
            return app;

        var packages = rows.Select(r => r.PackageId).Distinct().ToList();
        if (!inGame && packages.Count == 1 && sales.Packages.TryGetValue(packages[0], out var only) && !string.IsNullOrWhiteSpace(only))
            return only;

        return $"Steam app {groupId}";
    }

    private static string PackageName(SteamDaySales sales, long packageId) =>
        sales.Packages.TryGetValue(packageId, out var name) && !string.IsNullOrWhiteSpace(name) ? name : $"Steam package {packageId}";

    private static string ItemName(SteamDaySales sales, long appId, long itemId)
    {
        var item = sales.GameItems.FirstOrDefault(i => i.AppId == appId && i.GameItemId == itemId);
        return item != null && !string.IsNullOrWhiteSpace(item.Description) ? item.Description : $"In-game item {itemId}";
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
