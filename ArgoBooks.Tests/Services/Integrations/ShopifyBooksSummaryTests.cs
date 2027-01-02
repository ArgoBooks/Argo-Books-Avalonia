using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class ShopifyBooksSummaryTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly DateTime MidQ1 = new(2027, 2, 15);

    internal static TaxRegistration Registration(string country, string agencyId) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly, IsHome = true };

    internal static CompanyData Company(string province, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    private static List<RecordedTaxPart> Parts(CompanyData data, string codeId, decimal amount, DateTime date) =>
        TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);

    internal static Revenue Sale(CompanyData data, string codeId, decimal amount, DateTime date, SupplyPlace? place = null)
    {
        List<RecordedTaxPart> parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        var sale = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = "CAD",
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts, SupplyPlace = place
        };
        data.Revenues.Add(sale);
        return sale;
    }

    private static void Purchase(CompanyData data, string codeId, decimal amount, DateTime date)
    {
        List<RecordedTaxPart> parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, OriginalCurrency = "CAD",
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts
        });
    }

    [Fact]
    public void OntarioQuarter()
    {
        CompanyData data = Company("ON", Registration("CA", "ca-cra"));
        Revenue sale = Sale(data, "CA:hst-on", 1000.00m, new DateTime(2027, 1, 15));
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 2, 10), OriginalCurrency = "CAD",
            Amount = -113.00m, AmountUSD = -113.00m, IsRefund = true, RefundTaxAmount = 13.00m
        });
        Purchase(data, "CA:hst-on", 200.00m, new DateTime(2027, 2, 1));
        Purchase(data, "CA:meals-hst-on", 100.00m, new DateTime(2027, 3, 1));

        ShopifySummaryPayload summary = ShopifyBooksSummary.Build(data, MidQ1, Rules);

        ShopifySummaryRegistration cra = Assert.Single(summary.Registrations);
        Assert.Equal("ca-cra", cra.AgencyId);
        Assert.False(string.IsNullOrWhiteSpace(cra.AgencyName));
        Assert.Equal("CAD", cra.Currency);
        Assert.Equal(new DateTime(2027, 1, 1), cra.PeriodStart);
        Assert.Equal(new DateTime(2027, 3, 31), cra.PeriodEnd);
        Assert.Equal(new DateTime(2027, 4, 30), cra.DueDate);
        Assert.Equal(11700, cra.Collected);
        Assert.Equal(3250, cra.ClaimBack);
        Assert.Equal("CAD", summary.Currency);
    }

    [Fact]
    public void BcTwoRegistrations()
    {
        CompanyData data = Company("BC", Registration("CA", "ca-cra"), Registration("CA", "ca-bc"));
        Sale(data, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15));
        Purchase(data, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 2, 1));

        ShopifySummaryPayload summary = ShopifyBooksSummary.Build(data, MidQ1, Rules);

        Assert.Equal(2, summary.Registrations.Count);
        ShopifySummaryRegistration cra = summary.Registrations.Single(r => r.AgencyId == "ca-cra");
        ShopifySummaryRegistration bc = summary.Registrations.Single(r => r.AgencyId == "ca-bc");
        Assert.Equal(500, cra.Collected);
        Assert.Equal(500, cra.ClaimBack);
        Assert.Equal(700, bc.Collected);
        Assert.Equal(0, bc.ClaimBack);
        Assert.NotEqual(cra.AgencyName, bc.AgencyName);
    }

    [Fact]
    public void UnregisteredPlacesCarried()
    {
        CompanyData data = Company("ON", Registration("CA", "ca-cra"));
        Sale(data, "CA:gst", 15000.00m, new DateTime(2027, 3, 1), new SupplyPlace { Country = "CA", Region = "QC" });

        ShopifySummaryPayload summary = ShopifyBooksSummary.Build(data, new DateTime(2027, 6, 15), Rules);

        ShopifySummaryPlace place = Assert.Single(summary.Unregistered);
        UnregisteredPlace expected = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules, new DateTime(2027, 6, 15)));
        Assert.Equal(expected.Name, place.Name);
        Assert.Equal(1500000, place.Total);
        Assert.Equal("CAD", place.Currency);
        Assert.Equal(3000000, place.Threshold);
        Assert.Equal(expected.ThresholdText, place.ThresholdText);
    }

    [Fact]
    public void UnregisteredPlaceBelowHalfItsThresholdIsLeftOut()
    {
        CompanyData data = Company("ON", Registration("CA", "ca-cra"));
        Sale(data, "CA:gst", 14999.99m, new DateTime(2027, 3, 1), new SupplyPlace { Country = "CA", Region = "QC" });

        Assert.Single(UnregisteredSales.ByPlace(data, 2027, Rules, new DateTime(2027, 6, 15)));
        Assert.Empty(ShopifyBooksSummary.Build(data, new DateTime(2027, 6, 15), Rules).Unregistered);
    }

    [Fact]
    public void LongTextIsCutWithoutSplittingACharacter()
    {
        string plain = new('a', 300);
        string emoji = new string('a', 253) + "\U0001F600" + new string('a', 50);

        Assert.Equal(new string('a', 254) + "\u2026", ShopifyBooksSummary.Text(plain));
        Assert.Equal(new string('a', 253) + "\u2026", ShopifyBooksSummary.Text(emoji));
        Assert.Equal("Short", ShopifyBooksSummary.Text("Short"));
        Assert.Null(ShopifyBooksSummary.Text("  "));
    }

    [Fact]
    public void MatchedPayoutIdsFromBankLines()
    {
        CompanyData data = Company("ON", Registration("CA", "ca-cra"));
        data.BankImportSessions.Add(new BankImportSession
        {
            Id = "BIS-1",
            Lines =
            [
                new BankStatementLine { Id = "L1", Amount = 120.00m, MatchStatus = BankLineMatchStatus.Ignored, ShopifyPayoutId = "gid://shopify/ShopifyPaymentsPayout/1" },
                new BankStatementLine { Id = "L2", Amount = 80.00m, MatchStatus = BankLineMatchStatus.Ignored, StripePayoutId = "po_1" },
                new BankStatementLine { Id = "L3", Amount = 40.00m, MatchStatus = BankLineMatchStatus.Unmatched, ShopifyPayoutId = "gid://shopify/ShopifyPaymentsPayout/3" }
            ]
        });
        data.BankImportSessions.Add(new BankImportSession
        {
            Id = "BIS-2",
            Lines =
            [
                new BankStatementLine { Id = "L4", Amount = 60.00m, MatchStatus = BankLineMatchStatus.Ignored, ShopifyPayoutId = "gid://shopify/ShopifyPaymentsPayout/2" },
                new BankStatementLine { Id = "L5", Amount = 120.00m, MatchStatus = BankLineMatchStatus.Ignored, ShopifyPayoutId = "gid://shopify/ShopifyPaymentsPayout/1" },
                new BankStatementLine { Id = "L6", Amount = 90.00m, MatchStatus = BankLineMatchStatus.Ignored, ShopifyPayoutId = new string('9', 101) }
            ]
        });

        ShopifySummaryPayload summary = ShopifyBooksSummary.Build(data, MidQ1, Rules);

        Assert.Equal(["gid://shopify/ShopifyPaymentsPayout/1", "gid://shopify/ShopifyPaymentsPayout/2"], summary.MatchedPayoutIds);
    }

    [Fact]
    public void SerializedAsTheWebsiteReadsIt()
    {
        CompanyData data = Company("ON", Registration("CA", "ca-cra"));
        Sale(data, "CA:hst-on", 1000.00m, new DateTime(2027, 1, 15));
        Sale(data, "CA:gst", 20000.00m, new DateTime(2027, 1, 20), new SupplyPlace { Country = "CA", Region = "QC" });

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(ShopifyBooksSummary.Build(data, MidQ1, Rules)));
        JsonElement root = doc.RootElement;

        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?Z$", root.GetProperty("generated_at").GetString());
        Assert.Equal("CAD", root.GetProperty("currency").GetString());
        JsonElement reg = root.GetProperty("registrations")[0];
        Assert.Equal("ca-cra", reg.GetProperty("agency_id").GetString());
        Assert.Equal(JsonValueKind.String, reg.GetProperty("agency_name").ValueKind);
        Assert.Equal("CAD", reg.GetProperty("currency").GetString());
        Assert.Equal("2027-01-01", reg.GetProperty("period_start").GetString());
        Assert.Equal("2027-03-31", reg.GetProperty("period_end").GetString());
        Assert.Equal("2027-04-30", reg.GetProperty("due_date").GetString());
        Assert.Equal(13000 + 100000, reg.GetProperty("collected").GetInt64());
        Assert.Equal(0, reg.GetProperty("claim_back").GetInt64());
        JsonElement place = root.GetProperty("unregistered")[0];
        Assert.Equal(2000000, place.GetProperty("total").GetInt64());
        Assert.Equal("CAD", place.GetProperty("currency").GetString());
        Assert.Equal(3000000, place.GetProperty("threshold").GetInt64());
        Assert.True(place.TryGetProperty("name", out _));
        Assert.True(place.TryGetProperty("threshold_text", out _));
        Assert.Equal(JsonValueKind.Array, root.GetProperty("matched_payout_ids").ValueKind);
    }
}
