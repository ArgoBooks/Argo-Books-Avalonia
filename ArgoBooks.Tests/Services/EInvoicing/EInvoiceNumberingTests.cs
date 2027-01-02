using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using Xunit;
using static ArgoBooks.Tests.Services.EInvoicing.EInvoicingKit;

namespace ArgoBooks.Tests.Services.EInvoicing;

/// <summary>E-invoicing countries' gapless series, kept apart from India's GST numbering.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class EInvoiceNumberingTests
{
    [Theory]
    [InlineData(EInvoiceCountry.Poland, "FV/2027/0001")]
    [InlineData(EInvoiceCountry.Hungary, "SZ/2027/0001")]
    [InlineData(EInvoiceCountry.Italy, "FT/2027/0001")]
    [InlineData(EInvoiceCountry.Greece, "INV/2027/0001")]
    [InlineData(EInvoiceCountry.Romania, "FCT/2027/0001")]
    [InlineData(EInvoiceCountry.Slovakia, "FA/2027/0001")]
    [InlineData(EInvoiceCountry.Germany, "RE-2027-0001")]
    public void EachCountry_StartsItsOwnSeries(EInvoiceCountry country, string first)
    {
        var data = Company(country.ToString(), country);

        Assert.Equal(first, new DocumentNumbering(data, country).Peek(DocumentKind.Invoice, IssueDay));
    }

    [Fact]
    public void ThePlaceholders_PrintTheMonthPremisesAndDevice()
    {
        var place = new SeriesPlace("POSL1", "2");

        Assert.Equal("7/POSL1/2", DocumentNumbering.Format("{0}/{PREMISES}/{DEVICE}", 2027, 7, IssueDay, place));
        Assert.Equal("FV/2027/03/0042", DocumentNumbering.Format("FV/{YYYY}/{MM}/{0000}", 2027, 42, IssueDay, null));
    }

    [Fact]
    public void EachDevice_CountsOnItsOwn()
    {
        var data = Company("Croatia", EInvoiceCountry.Croatia);
        var numbering = new DocumentNumbering(data, EInvoiceCountry.Croatia);
        var till = new SeriesPlace("POSL1", "1");
        var laptop = new SeriesPlace("POSL1", "2");

        var first = numbering.Claim(DocumentKind.Invoice, IssueDay, place: till);
        var second = numbering.Claim(DocumentKind.Invoice, IssueDay, place: till);
        var other = numbering.Claim(DocumentKind.Invoice, IssueDay, place: laptop);

        Assert.Equal(("1/POSL1/1", "2/POSL1/1", "1/POSL1/2"), (first.Number, second.Number, other.Number));
        Assert.Equal(("POSL1/1", "POSL1/2"), (first.Series.Scope, other.Series.Scope));

        numbering.Release(second.Series);

        Assert.Equal("2/POSL1/1", numbering.Peek(DocumentKind.Invoice, IssueDay, till));
        Assert.Equal("2/POSL1/2", numbering.Peek(DocumentKind.Invoice, IssueDay, laptop));
    }

    [Fact]
    public void CorrectiveDocuments_ShareTheInvoiceSeries_UnlessOneIsKept()
    {
        var data = Company("Poland", EInvoiceCountry.Poland);
        var numbering = new DocumentNumbering(data, EInvoiceCountry.Poland);

        Assert.Equal(DocumentKind.Invoice, numbering.StoredKind(DocumentKind.CreditNote));
        numbering.Claim(DocumentKind.Invoice, IssueDay);
        Assert.Equal("FV/2027/0002", numbering.Claim(DocumentKind.CreditNote, IssueDay).Number);

        numbering.KeepCorrectiveSeries();

        Assert.Equal(DocumentKind.CorrectiveInvoice, numbering.StoredKind(DocumentKind.DebitNote));
        Assert.Equal("KOR/2027/0001", numbering.Claim(DocumentKind.CreditNote, IssueDay).Number);
        Assert.Equal("FV/2027/0003", numbering.Claim(DocumentKind.Invoice, IssueDay).Number);
    }

    [Fact]
    public void ANumberClaimedInJanuary_IsInThatCalendarYear()
    {
        var numbering = new DocumentNumbering(Company("Italy", EInvoiceCountry.Italy), EInvoiceCountry.Italy);

        var claimed = numbering.Claim(DocumentKind.Invoice, new DateTime(2027, 1, 15));

        Assert.Equal(("FT/2027/0001", 2027), (claimed.Number, claimed.Series.Year));
        Assert.Equal(2027, numbering.YearOf(new DateTime(2027, 1, 15)));
    }

    [Fact]
    public void IndiasNumbering_IsUntouchedByEInvoicing()
    {
        var india = Plain("India");
        var poland = Company("Poland", EInvoiceCountry.Poland);

        Assert.NotNull(DocumentNumbering.For(india));
        Assert.Null(DocumentNumbering.For(poland));
        Assert.Null(DocumentNumbering.ForEInvoicing(india));
        Assert.Equal("INV/{FY}/{0000}", DocumentNumbering.DefaultPattern(DocumentKind.TaxInvoice));
        Assert.Equal(2026, new DocumentNumbering(india).YearOf(new DateTime(2027, 1, 15)));
        Assert.Equal(DocumentKind.TaxInvoice, new DocumentNumbering(india).StoredKind(DocumentKind.Invoice));
    }
}
