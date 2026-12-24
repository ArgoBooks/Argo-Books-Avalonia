using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class SteamImporterTests
{
    private static readonly DateTime Dec1 = new(2026, 12, 1);

    private readonly CompanyData _data = ShopifyTestData.Ontario();
    private readonly SalesTaxRulesService _rules = ShopifyTestData.Rules();

    private static async Task<SteamDay> DayAsync(string rawDate, string? fixture = null)
    {
        var handler = SteamFixtures.Handler();
        if (fixture != null)
            handler.SetDay(rawDate, fixture);
        return SteamDayBuilder.Build(await SteamFixtures.DayAsync(rawDate, handler));
    }

    private SteamImportCreation Import(params SteamDay[] days)
    {
        var creation = new SteamImportCreation { Pre = _data.IdCounters.Clone() };
        new SteamImporter(_rules).Import(_data, days, creation);
        creation.Post = _data.IdCounters.Clone();
        return creation;
    }

    private Revenue StoreSale(DateTime date) =>
        _data.Revenues.Single(r => r.ReferenceNumber == "STEAM-" + date.ToString("yyyyMMdd") + "-1000" && SteamImporter.IsSteamRecord(r));

    private Expense Share(string reference) =>
        _data.Expenses.Single(e => e.ReferenceNumber == reference && e.Description.StartsWith(SteamImporter.FeeDescription, StringComparison.Ordinal));

    [Fact]
    public async Task Day_WritesRevenueReturnAndShare()
    {
        var creation = Import(await DayAsync("2026/12/01"));

        Assert.Equal(2, _data.Revenues.Count);
        var sales = _data.Revenues.Single(r => r.ReferenceNumber == "STEAM-20261201-1000");
        var inGame = _data.Revenues.Single(r => r.ReferenceNumber == "STEAM-20261201-1000-IAP");
        Assert.Equal(285.00m, sales.Total);
        Assert.Equal(7.20m, inGame.Total);
        Assert.Equal("Steam sales: Maple Quest", sales.Description);
        Assert.Equal("Steam in-game purchases: Maple Quest", inGame.Description);
        foreach (var revenue in new[] { sales, inGame })
        {
            Assert.Equal(Dec1, revenue.Date);
            Assert.Equal(0m, revenue.TaxAmount);
            Assert.Equal("CA:none", revenue.TaxCodeId);
            Assert.Empty(revenue.TaxParts);
            Assert.Null(revenue.SupplyPlace);
            Assert.Equal("USD", revenue.OriginalCurrency);
            Assert.Equal("Imported from Steam", revenue.Notes);
            Assert.Equal(ImportTracking.Steam, revenue.ImportSource);
            Assert.Equal(RevenuePaymentStatus.Paid, revenue.PaymentStatus);
            Assert.All(revenue.LineItems, l => Assert.Equal("CA:none", l.TaxCodeId));
            Assert.True(ImportTracking.IsFromSync(revenue));
        }

        var ret = Assert.Single(_data.Returns);
        Assert.Equal(sales.Id, ret.OriginalTransactionId);
        Assert.Equal(13.50m, ret.RefundAmount);
        Assert.Equal("Steam refunds 2026-12-01", ret.Notes);
        Assert.Equal(Dec1, ret.ReturnDate);

        var steam = Assert.Single(_data.Suppliers);
        Assert.Equal("Steam", steam.Name);
        var share = Share("STEAM-20261201-1000");
        var inGameShare = Share("STEAM-20261201-1000-IAP");
        Assert.Equal(81.45m, share.Total);
        Assert.Equal(81.45m, share.Amount);
        Assert.Equal(81.45m, share.UnitPrice);
        Assert.Equal(2.16m, inGameShare.Total);
        Assert.Equal("Steam revenue share: Maple Quest", share.Description);
        Assert.All(new[] { share, inGameShare }, e =>
        {
            Assert.Equal(steam.Id, e.SupplierId);
            Assert.Null(e.TaxCodeId);
            Assert.Equal("USD", e.OriginalCurrency);
            Assert.Equal("Imported from Steam", e.Notes);
            Assert.Equal(ImportTracking.Steam, e.ImportSource);
        });
        Assert.Equal(2, _data.Expenses.Count);

        var customer = Assert.Single(_data.Customers);
        Assert.Equal("Steam", customer.Name);
        Assert.Equal(customer.Id, sales.CustomerId);
        Assert.Equal(customer.Id, inGame.CustomerId);
        Assert.Single(creation.Entities.OfType<ArgoBooks.Core.Models.Entities.Customer>());
        Assert.Equal(2, creation.RevenuesCreated);
        Assert.Equal(2, creation.ExpensesCreated);
        Assert.Equal(0, creation.UpdatedDays);
    }

    [Fact]
    public async Task Lines_CarryUnitsInDescription()
    {
        Import(await DayAsync("2026/12/01"));

        var sales = StoreSale(Dec1);
        Assert.Equal(["Maple Quest (15 sold)", "Maple Quest Deluxe Edition (2 sold)"], sales.LineItems.Select(l => l.Description));
        var line = sales.LineItems[0];
        Assert.Equal(1m, line.Quantity);
        Assert.Equal(235.00m, line.UnitPrice);
        Assert.Equal(0m, line.TaxRate);

        var product = _data.Products.Single(p => p.Id == line.ProductId);
        Assert.Equal("Maple Quest", product.Name);
        Assert.False(product.TrackInventory);
        Assert.Equal("Steam sales", _data.Categories.Single(c => c.Id == product.CategoryId).Name);

        var item = _data.Revenues.Single(r => r.ReferenceNumber == "STEAM-20261201-1000-IAP").LineItems.Single();
        Assert.Equal("Golden Maple Leaf (4 sold)", item.Description);
        Assert.Equal("Steam in-game purchases", _data.Categories.Single(c => c.Id == _data.Products.Single(p => p.Id == item.ProductId).CategoryId).Name);
    }

    [Fact]
    public async Task RefundOnlyDay_RefundExpenseAndShareCredit()
    {
        Import(await DayAsync("2026/12/03"));

        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Returns);
        var refund = _data.Expenses.Single(e => e.Description == "Steam refunds: Maple Quest");
        Assert.Equal(27.27m, refund.Total);
        Assert.Equal("STEAM-20261203-1000", refund.ReferenceNumber);
        var share = Share("STEAM-20261203-1000");
        Assert.Equal(-8.18m, share.Total);
        Assert.Equal(-8.18m, share.Amount);
        Assert.Equal(-8.18m + 27.27m, _data.Expenses.Sum(e => e.Total));
    }

    [Fact]
    public async Task RefundsBelowTheDaysSales_LeaveTheSalePartlyReturned()
    {
        Import(await DayAsync("2026/12/01"));

        Assert.Equal((true, false), TransactionReturns.ReturnedState(_data, StoreSale(Dec1)));
        Assert.Empty(Assert.Single(_data.Returns).Items);
    }

    [Fact]
    public async Task RefundsAsLargeAsTheDaysSales_ReturnTheWholeSale()
    {
        var day = await DayAsync("2026/12/01");
        day = day with
        {
            Games = day.Games.Select(g => g.Reference == "STEAM-20261201-1000" ? g with { Refunds = g.Sales } : g).ToList()
        };

        Import(day);

        var sale = StoreSale(Dec1);
        Assert.Equal((true, true), TransactionReturns.ReturnedState(_data, sale));
        var ret = Assert.Single(_data.Returns);
        Assert.Equal(sale.Total, ret.RefundAmount);
        Assert.Equal(sale.LineItems.Count, ret.Items.Count);
        Assert.All(ret.Items, i => Assert.Equal(1m, i.Quantity));
    }

    [Fact]
    public async Task ChangedDay_ReplacesNotAdds()
    {
        Import(await DayAsync("2026/12/01"));
        var firstId = StoreSale(Dec1).Id;

        var creation = Import(await DayAsync("2026/12/01", "sales-2026-12-01-updated"));

        var sales = Assert.Single(_data.Revenues, r => r.ReferenceNumber == "STEAM-20261201-1000");
        Assert.Equal(firstId, sales.Id);
        Assert.Equal(285.00m, sales.Total);
        var ret = Assert.Single(_data.Returns);
        Assert.Equal(33.50m, ret.RefundAmount);
        Assert.Equal(sales.Id, ret.OriginalTransactionId);
        Assert.Equal(75.45m, Share("STEAM-20261201-1000").Total);
        Assert.Equal(2, _data.Revenues.Count);
        Assert.Equal(2, _data.Expenses.Count);
        Assert.Equal(1, creation.UpdatedDays);
        Assert.True(creation.AnyCreated);
    }

    [Fact]
    public async Task UndoAfterReplace_RestoresEarlierDay()
    {
        Import(await DayAsync("2026/12/01"));
        var firstSale = StoreSale(Dec1);
        var firstReturn = _data.Returns.Single();
        var firstShare = Share("STEAM-20261201-1000");
        var firstRefund = ReturnRefunds.Find(_data, firstReturn);
        Assert.NotNull(firstRefund);

        var creation = Import(await DayAsync("2026/12/01", "sales-2026-12-01-updated"));
        creation.Undo(_data);

        Assert.Same(firstSale, StoreSale(Dec1));
        Assert.Same(firstReturn, Assert.Single(_data.Returns));
        Assert.Equal(13.50m, firstReturn.RefundAmount);
        Assert.Same(firstShare, Share("STEAM-20261201-1000"));
        Assert.Equal(81.45m, firstShare.Total);
        Assert.Equal(2, _data.Revenues.Count);
        Assert.Equal(2, _data.Expenses.Count);
        var refund = ReturnRefunds.Find(_data, firstReturn);
        Assert.NotNull(refund);
        Assert.Same(firstRefund!.Payment, refund!.Payment);
        Assert.Single(_data.Payments);
    }

    [Fact]
    public async Task RedoAfterUndo_NoTwoRecordsShareAnId()
    {
        Import(await DayAsync("2026/12/01"));
        var creation = Import(await DayAsync("2026/12/01", "sales-2026-12-01-updated"));
        creation.Undo(_data);

        creation.Redo(_data);

        Assert.Equal(_data.Revenues.Count, _data.Revenues.Select(r => r.Id).Distinct().Count());
        Assert.Equal(2, _data.Revenues.Count);
        Assert.Equal(_data.Expenses.Count, _data.Expenses.Select(e => e.Id).Distinct().Count());
        Assert.Equal(2, _data.Expenses.Count);
        var ret = Assert.Single(_data.Returns);
        Assert.Equal(33.50m, ret.RefundAmount);
        Assert.Equal(75.45m, Share("STEAM-20261201-1000").Total);
        Assert.Single(_data.Payments);
        Assert.NotNull(ReturnRefunds.Find(_data, ret));
    }

    [Fact]
    public async Task OtherRecordsWithSteamWordsUntouched()
    {
        var handMade = new Revenue
        {
            Id = new IdGenerator(_data).NextRevenueId(Dec1),
            Date = Dec1,
            Description = "Steam Deck repair",
            ReferenceNumber = "STEAM-20261201-1000",
            Amount = 40m,
            Total = 40m,
            OriginalCurrency = "CAD"
        };
        _data.Revenues.Add(handMade);

        Import(await DayAsync("2026/12/01"));
        Import(await DayAsync("2026/12/01", "sales-2026-12-01-updated"));

        Assert.Contains(handMade, _data.Revenues);
        Assert.False(SteamImporter.IsSteamRecord(handMade));
        Assert.Equal(40m, handMade.Total);
        Assert.Equal(2, _data.Revenues.Count(r => r.ReferenceNumber == "STEAM-20261201-1000"));
        Assert.Equal(3, _data.Revenues.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public async Task NoHomeRules_MakesOneNoTaxCode()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Egypt";
        data.Settings.Localization.Currency = "EGP";
        var creation = new SteamImportCreation { Pre = data.IdCounters.Clone() };

        new SteamImporter(_rules).Import(data, [await DayAsync("2026/12/01"), await DayAsync("2026/12/02")], creation);
        creation.Post = data.IdCounters.Clone();

        var code = Assert.Single(data.TaxCodes);
        Assert.Equal(TaxCodeChooser.CustomNoTaxName, code.Name);
        Assert.Equal(TaxCodeChooser.CustomNoTaxId, code.Id);
        Assert.Same(code, Assert.Single(creation.TaxCodes));
        Assert.All(data.Revenues, r => Assert.Equal(code.Id, r.TaxCodeId));
        Assert.Equal(4, data.Revenues.Count);

        creation.Undo(data);

        Assert.Empty(data.TaxCodes);
        Assert.Empty(data.Revenues);
    }

    [Fact]
    public async Task Day_InACountryWhosePricesIncludeTax_StillRecordsNoTaxOnTheHomeNoTaxCode()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Company.SalesTaxRegistrations.Add(
            new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        var creation = new SteamImportCreation { Pre = data.IdCounters.Clone() };

        new SteamImporter(SalesTaxTestRules.Service()).Import(data, [await DayAsync("2026/12/01")], creation);

        Assert.NotEmpty(data.Revenues);
        Assert.All(data.Revenues, r =>
        {
            Assert.Equal("ZZ:none", r.TaxCodeId);
            Assert.Equal(0m, r.TaxAmount);
            Assert.Empty(r.TaxParts);
            Assert.False(r.PricesIncludeTax);
        });
    }
}
