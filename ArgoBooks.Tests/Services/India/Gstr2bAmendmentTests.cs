using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>A supplier's invoice that a later GSTR-2B amends, and an invoice number a supplier gives again, matched across two months' imports.</summary>
[Collection("ExchangeRateSingleton")]
public class Gstr2bAmendmentTests
{
    private const int Hardware = 2;

    private static CompanyData Books()
    {
        var data = GstReturnListTests.Shop();
        var (name, gstin) = Gstr2bSample.Suppliers[Hardware];
        data.Suppliers.Add(new Supplier { Id = $"SUP-{Hardware + 1}", Name = name, India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = gstin } });
        return data;
    }

    private static Gstr2bStatement Import(CompanyData data, string period, params Gstr2bDocument[] documents)
    {
        var statement = new Gstr2bStatement { Gstin = Gstr2bSample.Gstin, ReturnPeriod = period, FileName = period + ".json" };
        statement.Documents.AddRange(documents);
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, GstReturnListTests.Reg(data), statement, GstReturnListTests.Today);
        return data.Gstr2bStatements[^1];
    }

    private static Gstr2bDocument Invoice(string number, DateTime date, decimal taxable) => Gstr2bSample.Document(Hardware, number, date, taxable, 18m);

    private static Gstr2bDocument Amended(string number, string original, DateTime date, decimal taxable) =>
        Invoice(number, date, taxable) with { Section = "b2ba", OriginalNumber = original };

    [Fact(DisplayName = "GSTN GSTR-2B FAQ: an amended invoice gives only the difference from the original, so the purchase's credit is claimed once")]
    public void AnAmendedInvoice_ClaimsOnlyTheDifference()
    {
        var data = Books();
        Gstr2bSample.Purchase(data, Hardware, "SSH/1461", new DateTime(2026, 11, 20), 15_000m, 18m);
        var november = Import(data, "112026", Invoice("SSH/1461", new DateTime(2026, 11, 20), 14_000m));
        var december = Import(data, "122026", Amended("SSH/1461", "SSH/1461", new DateTime(2026, 11, 20), 15_000m));

        var claimed = Gstr2bSample.Match(data, november).ClaimTotal;
        var amendment = Assert.Single(Gstr2bSample.Match(data, december).Items);

        Assert.Equal(2_520m, claimed);
        Assert.NotNull(amendment.Purchase);
        Assert.Equal(180m, amendment.ClaimTotal);
    }

    [Fact(DisplayName = "GSTN GSTR-2B FAQ: the amendment tables show the difference from the original, so an amended invoice offers only its change")]
    public void AnAmendedInvoice_OffersOnlyTheDifference()
    {
        var data = Books();
        Gstr2bSample.Purchase(data, Hardware, "SSH/1461", new DateTime(2026, 11, 20), 15_000m, 18m);
        var november = Import(data, "112026", Invoice("SSH/1461", new DateTime(2026, 11, 20), 14_000m));
        var december = Import(data, "122026", Amended("SSH/1461", "SSH/1461", new DateTime(2026, 11, 20), 15_000m),
            Invoice("SSH/1530", new DateTime(2026, 12, 9), 10_000m));

        var match = Gstr2bSample.Match(data, december);

        Assert.Equal(2_520m, Gstr2bSample.Match(data, november).Offered);
        Assert.Equal((1_980m, 1_980m, 180m), (match.Offered, match.DocumentTax, match.MatchedTax));
    }

    [Fact]
    public void AnInvoiceALaterGstr2bAmends_IsSettledInItsOwnMonth()
    {
        var data = Books();
        Gstr2bSample.Purchase(data, Hardware, "SSH/1461", new DateTime(2026, 11, 20), 14_000m, 18m);
        var november = Import(data, "112026", Invoice("SSH/1461", new DateTime(2026, 11, 20), 14_000m));
        var december = Import(data, "122026", Amended("SSH/1461", "SSH/1461", new DateTime(2026, 11, 20), 15_000m));
        var amendment = Assert.Single(Gstr2bSample.Match(data, december).Items);
        Gstr2bMatching.UseFigures(data, GstReturnListTests.Reg(data), amendment.Purchase!, amendment.Document!);

        var original = Gstr2bSample.Match(data, november);
        var amended = Gstr2bSample.Match(data, december);

        var item = Assert.Single(original.Items);
        Assert.Equal((Gstr2bMatchKind.PartlyMatched, true, 0, 0), (item.Kind, item.Settled, original.ToCheck, amended.ToCheck));
        Assert.Equal(2_700m, original.ClaimTotal + amended.ClaimTotal);
    }

    [Fact]
    public void AnAmendmentThatRenumbersTheInvoice_PairsWithThePurchaseUnderItsOriginalNumber()
    {
        var data = Books();
        var expense = Gstr2bSample.Purchase(data, Hardware, "SSH/1461", new DateTime(2026, 11, 20), 15_000m, 18m);
        Import(data, "112026", Invoice("SSH/1461", new DateTime(2026, 11, 20), 15_000m));
        var december = Import(data, "122026", Amended("SSH/1461-A", "SSH/1461", new DateTime(2026, 11, 20), 15_000m));

        var amendment = Assert.Single(Gstr2bSample.Match(data, december).Items);

        Assert.Equal(expense.Id, amendment.Purchase?.Expense.Id);
        Assert.Equal(0m, amendment.ClaimTotal);
    }

    [Fact]
    public void AnInvoiceNumberGivenAgainALaterYear_DoesNotPairWithLastYearsPurchase()
    {
        var data = Books();
        Gstr2bSample.Purchase(data, Hardware, "45", new DateTime(2026, 11, 20), 10_000m, 18m);
        Import(data, "112026", Invoice("45", new DateTime(2026, 11, 20), 10_000m));
        var nextYear = Import(data, "112027", Invoice("45", new DateTime(2027, 11, 18), 10_000m));

        var item = Assert.Single(Gstr2bSample.Match(data, nextYear).Items);

        Assert.Equal((Gstr2bMatchKind.MissingInBooks, 0m), (item.Kind, item.ClaimTotal));
    }
}
