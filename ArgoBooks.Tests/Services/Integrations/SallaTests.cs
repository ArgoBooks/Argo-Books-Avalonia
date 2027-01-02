using System.Globalization;
using System.Net;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.EInvoicing.Gulf;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>What Nasaem Al Diriyah's store has waiting on the design's screens: fourteen orders and a refund, in halalas.</summary>
internal static class SallaTestData
{
    private static SallaOrder Order(string id, int day, int hour, string name, string method, string? scheme, long items, long shipping, params SallaLine[] lines)
    {
        var total = (items + shipping) * 100;
        return new SallaOrder(id, id, new DateTime(2027, 1, day, hour, 12, 0).ToString("s", CultureInfo.InvariantCulture), "SAR", name, "Riyadh", method, scheme,
            items * 100, shipping * 100, 0, total * 3 / 23, total, "SI-" + id, "uuid-" + id, lines);
    }

    private static SallaLine L(string name, int quantity, long price) => new(name, null, quantity, price * 100);

    public static IReadOnlyList<SallaOrder> Orders() =>
    [
        Order("218507", 20, 9, "Lama Al Ghamdi", "mada", null, 345, 23, L("Oud Al Diriyah 100 ml", 1, 345)),
        Order("218519", 20, 14, "Turki Al Subaie", "apple_pay", "mada", 184, 23, L("Musk Al Tahara 50 ml", 2, 92)),
        Order("218524", 21, 11, "Maha Al Zahrani", "credit_card", null, 552, 0, L("Ramadan gift box", 3, 184)),
        Order("218538", 21, 20, "Yousef Al Anazi", "tabby", null, 230, 23, L("Taif rose oil 12 ml", 1, 230)),
        Order("218546", 22, 10, "Reema Al Juhani", "stc_pay", null, 138, 23, L("Nasaem bakhoor", 2, 69)),
        Order("218553", 22, 17, "Saad Al Rashidi", "mada", null, 437, 0, L("Oud Al Diriyah 100 ml", 1, 345), L("Musk Al Tahara 50 ml", 1, 92)),
        Order("218561", 23, 12, "Amal Al Maliki", "apple_pay", "credit", 184, 23, L("Ramadan gift box", 1, 184)),
        Order("218570", 23, 21, "Nawaf Al Otaibi", "tamara", null, 690, 0, L("Oud Al Diriyah 100 ml", 2, 345)),
        Order("218584", 24, 9, "Ghada Al Harthi", "mada", null, 276, 23, L("Musk Al Tahara 50 ml", 3, 92)),
        Order("218592", 24, 16, "Majed Al Qahtani", "credit_card", null, 299, 23, L("Taif rose oil 12 ml", 1, 230), L("Nasaem bakhoor", 1, 69)),
        Order("218605", 25, 10, "Dalal Al Shamrani", "mada", null, 368, 0, L("Ramadan gift box", 2, 184)),
        Order("218611", 25, 19, "Bandar Al Mutlaq", "cod", null, 69, 23, L("Nasaem bakhoor", 1, 69)),
        Order("218624", 26, 8, "Wafa Al Enezi", "apple_pay", "mada", 345, 23, L("Oud Al Diriyah 100 ml", 1, 345)),
        Order("218630", 26, 9, "Rakan Al Sahli", "mada", null, 161, 23, L("Musk Al Tahara 50 ml", 1, 92), L("Nasaem bakhoor", 1, 69))
    ];

    public static IReadOnlyList<SallaRefund> Refunds() => [new SallaRefund("R-5521", "218561", "218561", "2027-01-25T13:40:00", 18400, 2400, "SC-218561")];

    public static SallaPendingPage Page() => new(Orders(), Refunds(), new SallaCounts(14, 1), false, null);

    public static CompanyData Shop()
    {
        var data = GulfTestKit.Riyadh(connected: false);
        data.Settings.Integrations.Salla = new SallaIntegrationSettings
        {
            Connected = true, StoreId = "1948207315", StoreName = "Nasaem Al Diriyah", ConnectionToken = "slc_test", ImportFrom = new DateTime(2027, 1, 1)
        };
        return data;
    }

    public static SalesTaxRulesService Rules() => SalesTaxTestRules.Service("SA");
}

public class SallaTests
{
    private readonly CompanyData _data = SallaTestData.Shop();
    private readonly SalesTaxRulesService _rules = SallaTestData.Rules();

    private SallaImportCreation Import(IReadOnlyList<SallaOrder>? orders = null, IReadOnlyList<SallaRefund>? refunds = null)
    {
        var creation = new SallaImportCreation { Pre = _data.IdCounters.Clone() };
        new SallaImporter(_rules).Import(_data, orders ?? SallaTestData.Orders(), refunds ?? SallaTestData.Refunds(), creation);
        creation.Post = _data.IdCounters.Clone();
        return creation;
    }

    [Theory]
    [InlineData("mada", null, "368.00", "4.68", "0.70")]
    [InlineData("apple_pay", "mada", "207.00", "3.07", "0.46")]
    [InlineData("credit_card", null, "552.00", "13.14", "1.97")]
    [InlineData("apple_pay", "credit", "207.00", "5.55", "0.83")]
    [InlineData("google_pay", "mada", "207.00", "3.07", "0.46")]
    [InlineData("google_pay", "credit", "207.00", "5.55", "0.83")]
    [InlineData("stc_pay", null, "161.00", "3.09", "0.46")]
    public void Fee_IsOneRiyalPlusTheMethodsRate_WithVatOnTop(string method, string? scheme, string total, string fee, string vat)
    {
        var worked = SallaFees.For(method, scheme, decimal.Parse(total, CultureInfo.InvariantCulture))!;

        Assert.Equal(decimal.Parse(fee, CultureInfo.InvariantCulture), worked.Fee);
        Assert.Equal(decimal.Parse(vat, CultureInfo.InvariantCulture), worked.Vat);
        Assert.True(SallaFees.PaidOutBySalla(method));
    }

    [Theory]
    [InlineData("tabby")]
    [InlineData("tamara")]
    [InlineData("cod")]
    [InlineData("bank")]
    public void Fee_NoneWhenTheMoneyDoesNotPassThroughSallaPayments(string method)
    {
        Assert.Null(SallaFees.For(method, null, 230m));
        Assert.False(SallaFees.PaidOutBySalla(method));
    }

    [Fact]
    public void Preview_MatchesTheBringInScreen()
    {
        var preview = SallaSyncPreview.From(SallaTestData.Orders(), SallaTestData.Refunds());

        Assert.Equal(14, preview.Orders.Count);
        Assert.Equal(4508.00m, preview.Sales);
        Assert.Equal(588.00m, preview.Vat);
        Assert.Equal(184.00m, preview.Refunded);
        Assert.Equal(59.17m, preview.Fees);
        Assert.Equal(8.87m, preview.FeesVat);
        Assert.Equal(11, preview.Orders.Count(o => SallaFees.PaidOutBySalla(o.PaymentMethod)));
        Assert.Equal(3404.96m, preview.ToBePaidOut);
        Assert.Equal(2, preview.PaidElsewhere);
        Assert.Equal(1, preview.PaidOnDelivery);
    }

    [Theory]
    [InlineData(34500, 2300, 0, 4800, 36800, true)]
    [InlineData(30000, 0, 0, 4500, 34500, false)]
    [InlineData(30000, 2000, 2000, 4500, 34500, false)]
    public void TaxIncluded_IsReadFromWhetherTheTotalAddsTheVat(long subtotal, long shipping, long discount, long tax, long total, bool included)
    {
        var order = SallaTestData.Orders()[0] with { SubTotal = subtotal, Shipping = shipping, Discount = discount, Tax = tax, Total = total };

        Assert.Equal(included, SallaImporter.TaxIncluded(order));
    }

    [Fact]
    public void Import_OrdersBecomePaidSalesCarryingSallasZatcaInvoice()
    {
        var creation = Import();

        Assert.Equal(14, _data.Revenues.Count);
        Assert.Equal(4508.00m, _data.Revenues.Sum(r => r.Total));
        Assert.Equal(588.00m, _data.Revenues.Sum(r => r.TaxAmount));
        var sale = SallaImporter.RevenueFor(_data, "218507")!;
        Assert.Equal(new DateTime(2027, 1, 20), sale.Date);
        Assert.Equal("Salla order #218507", sale.Description);
        Assert.Equal("#218507", sale.ReferenceNumber);
        Assert.Equal(345.00m, sale.Subtotal);
        Assert.Equal(23.00m, sale.ShippingCost);
        Assert.Equal(48.00m, sale.TaxAmount);
        Assert.Equal(368.00m, sale.Total);
        Assert.True(sale.PricesIncludeTax);
        Assert.Equal(15.00m, Math.Round(sale.TaxRate, 2));
        Assert.Equal("SI-218507", sale.SallaInvoiceNumber);
        Assert.Equal("uuid-218507", sale.SallaInvoiceUuid);
        Assert.Equal("Imported from Salla · ZATCA invoice SI-218507", sale.Notes);
        Assert.Equal(ImportTracking.Salla, sale.ImportSource);
        Assert.Equal(RevenuePaymentStatus.Paid, sale.PaymentStatus);
        Assert.Equal("SAR", sale.OriginalCurrency);
        Assert.Equal(48.00m, sale.TaxParts.Sum(p => p.Amount));
        Assert.Equal("Lama Al Ghamdi", _data.Customers.Single(c => c.Id == sale.CustomerId).Name);
        var line = Assert.Single(sale.LineItems);
        Assert.Equal("Oud Al Diriyah 100 ml", line.Description);
        Assert.Equal(345.00m, line.UnitPrice);
        Assert.Equal(SallaImporter.SalesCategoryName, _data.Categories.Single(c => c.Id == _data.Products.Single(p => p.Id == line.ProductId).CategoryId).Name);
        Assert.Equal(5, _data.Products.Count);
        Assert.Equal(14, creation.ClaimedOrderIds.Count);
        Assert.Equal(new[] { "R-5521" }, creation.ClaimedRefundIds);
    }

    [Fact]
    public void Import_SallaPaymentsFeesGoToExpensesWithTheirVat()
    {
        Import();

        Assert.Equal(11, _data.Expenses.Count);
        Assert.Equal(59.17m, _data.Expenses.Sum(e => e.Amount));
        Assert.Equal(8.87m, _data.Expenses.Sum(e => e.TaxAmount));
        var salla = Assert.Single(_data.Suppliers);
        Assert.Equal(SallaImporter.SupplierName, salla.Name);
        Assert.All(_data.Expenses, e => Assert.Equal(salla.Id, e.SupplierId));
        var fee = _data.Expenses.Single(e => e.ReferenceNumber == "#218524");
        Assert.Equal(SallaImporter.FeeDescription, fee.Description);
        Assert.Equal(13.14m, fee.Amount);
        Assert.Equal(1.97m, fee.TaxAmount);
        Assert.Equal(15.11m, fee.Total);
        Assert.DoesNotContain(_data.Expenses, e => e.ReferenceNumber is "#218538" or "#218570" or "#218611");
    }

    [Fact]
    public void Import_OrdersPaidOnlineLeaveWhatIsLeftAfterFeesInTheSallaBalance()
    {
        Import(refunds: []);

        var balance = _data.Settings.Integrations.Salla.Balance;
        Assert.Equal(11, balance.Count);
        Assert.Equal(340496, balance.Sum(e => e.Net));
        Assert.Equal(36262, balance.Single(e => e.OrderId == "218507").Net);
        Assert.All(balance, e => Assert.Null(e.PaidOutLineId));
    }

    [Fact]
    public void Import_ARefundBecomesAReturnOfItsSale_AndComesOutOfTheBalance()
    {
        var creation = Import();

        var ret = Assert.Single(_data.Returns);
        var sale = SallaImporter.RevenueFor(_data, "218561")!;
        Assert.Equal(sale.Id, ret.OriginalTransactionId);
        Assert.Equal(184.00m, ret.RefundAmount);
        Assert.Equal(24.00m, ret.RefundTax);
        Assert.Equal(new DateTime(2027, 1, 25), ret.ReturnDate);
        Assert.Equal("Salla refund R-5521 · ZATCA credit note SC-218561", ret.Notes);
        Assert.Contains(ret, creation.Returns);
        var balance = _data.Settings.Integrations.Salla.Balance;
        Assert.Equal(12, balance.Count);
        Assert.Equal(-18400, balance.Single(e => e.OrderId == "218561" && e.Net < 0).Net);
    }

    [Fact]
    public void Import_WhatIsAlreadyInTheBooksIsClaimedAgainButNotAddedTwice()
    {
        Import();

        var again = Import();

        Assert.Equal(14, _data.Revenues.Count);
        Assert.Equal(11, _data.Expenses.Count);
        Assert.Single(_data.Returns);
        Assert.Equal(12, _data.Settings.Integrations.Salla.Balance.Count);
        Assert.Equal(14, again.ClaimedOrderIds.Count);
        Assert.Single(again.ClaimedRefundIds);
        Assert.False(again.AnyCreated);
    }

    [Fact]
    public void Undo_TakesTheWholeImportOut_AndRedoPutsItBack()
    {
        var creation = Import();

        creation.Undo(_data);

        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_data.Returns);
        Assert.Empty(_data.Customers);
        Assert.Empty(_data.Settings.Integrations.Salla.Balance);

        creation.Redo(_data);

        Assert.Equal(14, _data.Revenues.Count);
        Assert.Equal(11, _data.Expenses.Count);
        Assert.Single(_data.Returns);
        Assert.Equal(12, _data.Settings.Integrations.Salla.Balance.Count);
    }

    private static BankStatementLine Deposit(string id, int day, decimal amount, string description = "SALLA PAYMENTS PAYOUT 88213") => new()
    {
        Id = id, Date = new DateTime(2027, 1, day), Amount = amount, Description = description
    };

    [Fact]
    public void Payout_IgnoresTheDepositThatCarriesTheOldestOrders()
    {
        Import(refunds: []);
        // 218507, 218519 and 218524 came in before 22 January: SAR 362.62, 203.47 and 536.89 after fees.
        var lines = new List<BankStatementLine>
        {
            Deposit("BNK-1", 22, 1102.97m),
            Deposit("BNK-2", 22, 900.00m),
            Deposit("BNK-3", 22, 1102.98m, "Transfer from Ahmed"),
            new() { Id = "BNK-4", Date = new DateTime(2027, 1, 22), Amount = -1102.98m, Description = "Salla subscription" }
        };

        SallaPayouts.AutoIgnore(lines, _data);

        Assert.Equal(BankLineMatchStatus.Ignored, lines[0].MatchStatus);
        Assert.Equal(SallaPayouts.IgnoreReason, lines[0].IgnoreReason);
        Assert.All(lines.Skip(1), l => Assert.Equal(BankLineMatchStatus.Unmatched, l.MatchStatus));
        var balance = _data.Settings.Integrations.Salla.Balance;
        Assert.Equal(new[] { "218507", "218519", "218524" }, balance.Where(e => e.PaidOutLineId == "BNK-1").Select(e => e.OrderId).OrderBy(i => i));
        Assert.Equal(8, balance.Count(e => e.PaidOutLineId == null));

        lines[0].MatchStatus = BankLineMatchStatus.Matched;
        SallaPayouts.AutoIgnore(lines, _data);

        Assert.All(balance, e => Assert.Null(e.PaidOutLineId));
    }

    [Theory]
    [InlineData(30000, 2)]
    [InlineData(30004, 2)]
    [InlineData(30005, null)]
    [InlineData(10001, 1)]
    [InlineData(60000, 3)]
    public void Payout_CarriesTheRunningTotalItIsClosestTo(long deposit, int? count)
    {
        var entries = new[] { 10000L, 20000, 30000 }.Select((net, i) => new SallaBalanceEntry { OrderId = $"O{i}", Date = new DateTime(2027, 1, 20 + i), Net = net }).ToList();

        Assert.Equal(count, SallaPayouts.Carried(entries, deposit));
    }

    [Theory]
    [InlineData("SALLA PAYMENTS PAYOUT", true)]
    [InlineData("تحويل من سلة", true)]
    [InlineData("Salary January", false)]
    [InlineData(null, false)]
    public void Payout_IsADepositNamingSalla(string? description, bool names) => Assert.Equal(names, SallaPayouts.NamesSalla(description));

    private static (SallaSyncService Service, GulfHttp Http) Service(SalesTaxRulesService rules)
    {
        var http = new GulfHttp();
        return (new SallaSyncService(new SallaApiClient(new HttpClient(http)), rules), http);
    }

    [Fact]
    public async Task Sync_ClaimsWhatItBroughtIn_AsOneBatch()
    {
        var (service, http) = Service(_rules);
        http.Answer(HttpStatusCode.OK, """{"batch_id":"slb_20270126"}""");

        var creation = await service.ImportAsync(_data, SallaTestData.Page());

        Assert.Equal("slb_20270126", creation.BatchId);
        Assert.Contains("slb_20270126", _data.Settings.Integrations.Salla.ImportedBatches);
        Assert.NotNull(_data.Settings.Integrations.Salla.LastSyncTime);
        var claim = Assert.Single(http.Calls);
        Assert.EndsWith("/api/salla/claim.php", claim.Url, StringComparison.Ordinal);
        Assert.Equal("Bearer slc_test", claim.Request.Headers.Authorization!.ToString());
        using var body = JsonDocument.Parse(claim.Body);
        Assert.Equal(14, body.RootElement.GetProperty("order_ids").GetArrayLength());
        Assert.Equal("R-5521", body.RootElement.GetProperty("refund_ids")[0].GetString());
    }

    [Fact]
    public async Task Sync_ARefusedClaimTakesTheImportBackOut()
    {
        var (service, http) = Service(_rules);
        http.Answer(HttpStatusCode.Conflict, """{"message":"This store was disconnected.","errorCode":"DISCONNECTED"}""");

        var error = await Assert.ThrowsAsync<SallaApiException>(() => service.ImportAsync(_data, SallaTestData.Page()));

        Assert.Equal("DISCONNECTED", error.Code);
        Assert.True(error.ConnectionEnded);
        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_data.Settings.Integrations.Salla.Balance);
        Assert.Empty(_data.Settings.Integrations.Salla.UnansweredClaims);
    }

    [Fact]
    public async Task Sync_AClaimWhoseAnswerIsLostIsHandedBackAtTheNextSync()
    {
        var (service, http) = Service(_rules);
        http.Throw();

        await Assert.ThrowsAsync<HttpRequestException>(() => service.ImportAsync(_data, SallaTestData.Page()));

        Assert.Empty(_data.Revenues);
        Assert.Equal(2, http.Calls.Count);
        var keys = http.Calls.Select(c => JsonDocument.Parse(c.Body).RootElement.GetProperty("idempotency_key").GetString()).Distinct().ToList();
        var key = Assert.Single(keys);
        Assert.Equal(new[] { key }, _data.Settings.Integrations.Salla.UnansweredClaims);

        http.Calls.Clear();
        http.Answer(HttpStatusCode.OK, """{"released":true}""");
        http.Answer(HttpStatusCode.OK, JsonSerializer.Serialize(new { orders = Array.Empty<object>(), refunds = Array.Empty<object>(), counts = new { orders = 0, refunds = 0 }, has_more = false }));

        var page = await service.PreviewAsync(_data);

        Assert.Empty(page.Orders);
        Assert.Empty(_data.Settings.Integrations.Salla.UnansweredClaims);
        Assert.EndsWith("/api/salla/release.php", http.Calls[0].Url, StringComparison.Ordinal);
        Assert.Equal(key, JsonDocument.Parse(http.Calls[0].Body).RootElement.GetProperty("idempotency_key").GetString());
        Assert.Contains("/api/salla/pending.php", http.Calls[1].Url, StringComparison.Ordinal);
    }
}
